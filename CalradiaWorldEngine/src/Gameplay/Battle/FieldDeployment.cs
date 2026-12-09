using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Party;
using CalradiaWorldEngine.Gameplay.Society;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// The hosts form up before a field fight (battle_settings battle_deployment; parity audit F2, "the stand-off can become the
    /// deployment window"). Native stops the game for a deployment phase on a battle map; the world has neither, so the time to deploy
    /// is before the fight exists: OpenWorldBattles asks <see cref="Holds"/> as it asks Parley, the encounter waits, and the men
    /// already walking in the world walk to their places. When it ends the fight starts as it always did, and takes them as they
    /// stand (OpenWorldBattles.AdoptPresent), so nothing here is inside the fight.
    /// <list type="bullet">
    /// <item><b>Which fights.</b> Field battles the player leads, on land, with battle_deployment_min_men walking with him (native's
    /// own order of battle starts at 20). Not an ambush: <see cref="Ambush.Ambushes.JustSprang"/> goes straight to the fight, so a
    /// column caught on the march fights strung out, as ARMY_MOVEMENT section 3 wants. Not a battle he joined, and not quest fights,
    /// which never ask.</item>
    /// <item><b>How long.</b> A lord's stand-off (Society/Parley, 90 s, with its talk and duels) is the window, and Parley decides its end.
    /// Without one, battle_deployment_s. Ended early by a Charge from the order bar, a blow, or riding at them.</item>
    /// <item><b>The lines.</b> battle_deployment_gap apart across the line between the hosts, each cut where a straight walk over the
    /// navmesh ends (local, no path search); turned 90 degrees if water or a wall takes too much of it. Hosts already that far apart
    /// form up where they stand.</item>
    /// <item><b>The player's men</b> get native's Move order to their class's place, in line, facing the enemy, through PartyOrders
    /// (formations he has given an order keep it). They form from wherever the column has them, so a long column takes its time. Orders
    /// he gives now last the fight; those he leaves stand on the line when it starts, until the enemy is on them (a Charge from him
    /// charges them all).</item>
    /// <item><b>The enemy and allied parties' men</b> are still walkers: PartyPresence.Held, each scripted to a slot in his class's block
    /// at a march-to-battle pace, a budget of men per update. No teams change, so nobody can fight yet. Men past the old 200 m adoption
    /// range are still adopted (<see cref="AdoptRange"/>); men with no agent yet come up behind their line (<see cref="TryLine"/>).</item>
    /// <item><b>Paths.</b> A man's slot is the end of a straight navmesh walk towards it, so the engine's path to it is local; the window also runs under the fight's A* cap.</item>
    /// </list>
    /// Not native's order-of-battle panel: its VM needs Mission.Mode Deployment, the radial order movie and a live MapEvent (read from the
    /// decompile), so classes are the party screen's and the order bar's Transfer, and captains are OpenWorldBattles.Captains'.
    /// Off: Holds returns false at its first line and nothing else here runs. Not run in game (2026-11-01).
    /// </summary>
    public sealed class FieldDeployment : MissionLogic
    {
        public enum Phase { None, Forming, Done }

        public static FieldDeployment Instance => Mission.Current?.GetMissionBehavior<FieldDeployment>();

        private const float RideAtMetres = 30f, WalkAwayMetres = 450f, BattleAdoptRange = 700f, FootPace = 3f, RiderPace = 5.5f;
        private const int SendPerUpdate = 120;

        private sealed class Walker
        {
            public Agent Agent;
            public Vec2 Slot;
            public bool Sent;
        }

        public Phase Now { get; private set; }
        public MobileParty Enemy { get; private set; }
        public string EndedBy { get; private set; } = "";
        public Vec2 MyLine { get; private set; }
        public Vec2 TheirLine { get; private set; }
        /// <summary>From the player's line towards the enemy's.</summary>
        public Vec2 Forward { get; private set; }
        public float Elapsed => _t - _since;

        // ---- tests and logs
        public int Windows { get; private set; }
        public int FormationsPlaced { get; private set; }
        public int MenSent { get; private set; }
        /// <summary>Why the last encounter had no window ("" = it had).</summary>
        public string Refused { get; private set; } = "";

        private readonly Dictionary<Agent, Walker> _walkers = new Dictionary<Agent, Walker>();
        private readonly Queue<Walker> _toSend = new Queue<Walker>();
        private readonly HashSet<MobileParty> _others = new HashSet<MobileParty>();
        private readonly HashSet<Formation> _placed = new HashSet<Formation>();
        private readonly Dictionary<(bool Mine, FormationClass Class), int> _blockCounts = new Dictionary<(bool, FormationClass), int>();
        private IDisposable _cap;
        private float _t, _since, _timer, _wing = 40f;
        private bool _underParley, _ran, _keepLine, _struck;

        /// <summary>A window ran before the present fight and the player left his men on the line: PartyOrders stands them there at its
        /// start, rather than charging.</summary>
        public static bool KeepsLine
        {
            get
            {
                FieldDeployment d = BattleSettings.BattleDeployment ? Instance : null;
                return d != null && d._ran && d._keepLine;
            }
        }

        /// <summary>The window is on: an order given now counts as one for the fight (PartyOrders).</summary>
        public static bool Forming
        {
            get
            {
                FieldDeployment d = BattleSettings.BattleDeployment ? Instance : null;
                return d != null && d.Now == Phase.Forming;
            }
        }

        /// <summary>OpenWorldBattles.AdoptPresent: men a window sent off are too far from the player for the usual 200 m; and the tail of a column that
        /// was not given one comes up from where it is, rather than fading (ARMY_MOVEMENT section 3's gap).</summary>
        public static float AdoptRange(float usual) => BattleSettings.BattleDeployment ? Math.Max(usual, BattleAdoptRange) : usual;

        /// <summary>PartyPresence: this party's men wait in the world for the fight, whatever the MapEvent says.</summary>
        public static bool HoldsMenOf(MobileParty p)
        {
            FieldDeployment d = BattleSettings.BattleDeployment ? Instance : null;
            return d != null && d.Now == Phase.Forming && d._others.Contains(p);
        }

        // ------------------------------------------------------------------ OpenWorldBattles' question

        /// <summary>Before the player's fight starts (ev may be null: the battle not started yet), after Parley's answer. True while the
        /// hosts form up: the fight waits.</summary>
        public static bool Holds(MapEvent ev, PartyBase other, bool parleyHolds)
        {
            if (!BattleSettings.BattleDeployment) return false;
            FieldDeployment d = Instance;
            if (d == null) return false;
            try { return d.HoldsBody(ev, other, parleyHolds); }
            catch (Exception e)
            {
                Log.Info($"deployment: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                d.Begin("deployment failed");
                return false;
            }
        }

        private bool HoldsBody(MapEvent ev, PartyBase other, bool parleyHolds)
        {
            MobileParty enemy = (other ?? (ev != null ? ev.GetMapEventSide(ev.PlayerSide.GetOppositeSide()).LeaderParty : null))?.MobileParty;
            if (Now == Phase.Done)
            {
                if (Enemy == enemy) return false;
                Clear();
            }
            if (Now == Phase.None)
            {
                Refused = WhyNot(ev, enemy);
                if (Refused.Length > 0)
                {
                    Log.Info($"deployment: no window with {enemy?.Name} -- {Refused}");
                    Now = Phase.Done;
                    Enemy = enemy;
                    return false;
                }
                Open(ev, enemy, parleyHolds);
                return true;
            }
            if (Enemy != enemy)
            {
                Begin("another enemy");
                return false;
            }
            if (parleyHolds) return true;
            if (_underParley)
            {
                Begin("the stand-off is over");
                return false;
            }
            return Now == Phase.Forming;
        }

        private static string WhyNot(MapEvent ev, MobileParty enemy)
        {
            Agent me = Mission.Current.MainAgent;
            if (me == null || !me.IsActive()) return "no player";
            if (enemy == null) return "no enemy party";
            if (ev != null && (!ev.IsFieldBattle || ev.IsNavalMapEvent)) return $"a {ev.EventType}";
            if (enemy.IsCurrentlyAtSea || MobileParty.MainParty.IsCurrentlyAtSea) return "at sea";
            if (ev != null && ev.GetMapEventSide(ev.PlayerSide).LeaderParty != PartyBase.MainParty) return "a battle the player joined";
            if (Ambush.Ambushes.Instance?.JustSprang(enemy) == true) return "an ambush: they fight as they stand";
            PartyPresence pp = PartyPresence.Instance;
            int men = pp?.PlayerShown ?? 0;
            if (men < BattleSettings.BattleDeploymentMinMen) return $"{men} men walking with the player, under {BattleSettings.BattleDeploymentMinMen}";
            return "";
        }

        // ------------------------------------------------------------------ the window

        private void Open(MapEvent ev, MobileParty enemy, bool parleyHolds)
        {
            Now = Phase.Forming;
            Enemy = enemy;
            EndedBy = "";
            Windows++;
            _ran = true;
            _keepLine = true;
            _struck = false;
            _underParley = parleyHolds;
            _since = _t;
            _timer = 0f;
            Agent me = Mission.MainAgent;
            PartyPresence pp = PartyPresence.Instance;
            _others.Clear();
            _others.Add(enemy);
            foreach (MobileParty p in PartiesOf(ev, enemy)) _others.Add(p);
            Lay(me, pp, enemy);
            if (AStarCapPatch.Installed && BattleSettings.EnemyFormationsPathCap > 0) _cap = AStarCapPatch.Scope(BattleSettings.EnemyFormationsPathCap);
            string said = parleyHolds ? "Your men form up while the hosts stand." :
                $"Both hosts form up. Give your orders; order a charge or ride at them to begin. The fight opens in {BattleSettings.BattleDeploymentSeconds:F0} s.";
            InformationManager.DisplayMessage(new InformationMessage(said, Color.FromUint(0xFFE0D080)));
            Log.Info($"deployment: window with {enemy.Name}{(parleyHolds ? ", inside its stand-off" : "")}: line ({MyLine.x:F0},{MyLine.y:F0}), theirs ({TheirLine.x:F0},{TheirLine.y:F0}), " +
                     $"{(MyLine - TheirLine).Length:F0} m apart; {pp?.PlayerShown ?? 0} of the player's men, {_others.Sum(p => pp?.ShownOf(p) ?? 0)} of theirs and their friends' in the world");
        }

        /// <summary>The other parties that stand with one side or the other: the MapEvent's, or the armies' when it has not started.</summary>
        private static IEnumerable<MobileParty> PartiesOf(MapEvent ev, MobileParty enemy)
        {
            if (ev != null)
            {
                foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
                {
                    foreach (MapEventParty mp in ev.GetMapEventSide(side).Parties)
                    {
                        if (mp.Party.MobileParty != null && mp.Party.MobileParty != MobileParty.MainParty) yield return mp.Party.MobileParty;
                    }
                }
                yield break;
            }
            foreach (MobileParty leader in new[] { enemy, MobileParty.MainParty })
            {
                if (leader.Army == null) continue;
                foreach (MobileParty p in leader.Army.Parties)
                {
                    if (p != MobileParty.MainParty) yield return p;
                }
            }
        }

        private void Lay(Agent me, PartyPresence pp, MobileParty enemy)
        {
            Vec2 mineAt = Mean(pp?.PlayerMen, me.Position.AsVec2);
            Vec2 theirsAt = Mean(pp?.MenOf(enemy), LivingWorld.MapToScene(enemy.Position.ToVec2()));
            Vec2 way = theirsAt - mineAt;
            float apart = way.Length;
            Vec2 fwd = apart > 2f ? way * (1f / apart) : enemy.Bearing.LengthSquared > 0.01f ? -enemy.Bearing.Normalized() : me.LookDirection.AsVec2.Normalized();
            float gap = BattleSettings.BattleDeploymentGap;
            int infantry = Mission.PlayerTeam?.GetFormation(FormationClass.Infantry)?.CountOfUnits ?? 0;
            _wing = MBMath.ClampFloat(15f + (float)Math.Sqrt(Math.Max(infantry, pp?.ShownOf(enemy) ?? 0)) * 3f, 25f, 110f);
            if (apart >= gap)
            {
                Forward = fwd;
                MyLine = mineAt;
                TheirLine = theirsAt;
                return;
            }
            Vec2 mid = (mineAt + theirsAt) * 0.5f;
            WorldPosition centre = new WorldPosition(Mission.Scene, new Vec3(mid.x, mid.y, Mission.Scene.GetTerrainHeight(mid, true) + 0.3f));
            if (centre.GetNavMesh() == UIntPtr.Zero) { centre = me.GetWorldPosition(); mid = me.Position.AsVec2; }
            float best = -1f;
            Vec2 f = fwd;
            for (int turn = 0; turn < 4; turn++)
            {
                Vec2 a = Reach(centre, mid - f * (gap * 0.5f)), b = Reach(centre, mid + f * (gap * 0.5f));
                float got = (a - b).Length;
                if (got > best)
                {
                    best = got;
                    Forward = f;
                    MyLine = a;
                    TheirLine = b;
                }
                if (got >= gap * 0.7f) break;
                f = new Vec2(-f.y, f.x);
            }
        }

        private static Vec2 Mean(IEnumerable<Agent> men, Vec2 none)
        {
            if (men == null) return none;
            Vec2 sum = Vec2.Zero;
            int n = 0;
            foreach (Agent a in men)
            {
                sum += a.Position.AsVec2;
                n++;
            }
            return n > 0 ? sum * (1f / n) : none;
        }

        private Vec2 Reach(WorldPosition from, Vec2 to)
        {
            Vec3 end = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, to);
            return end.IsValid ? end.AsVec2 : from.AsVec2;
        }

        /// <summary>A class's place on its line: x to the right looking at the enemy, y forward. Foot in the middle with the archers behind and
        /// skirmishers before them, horse on the wings, as native's plan has them.</summary>
        private Vec2 Place(FormationClass c)
        {
            switch (c)
            {
                case FormationClass.Ranged: return new Vec2(0f, -18f);
                case FormationClass.Skirmisher: return new Vec2(0f, 12f);
                case FormationClass.HeavyInfantry: return new Vec2(_wing * 0.5f, -6f);
                case FormationClass.Cavalry: return new Vec2(-_wing, -8f);
                case FormationClass.HeavyCavalry: return new Vec2(-_wing * 1.35f, -16f);
                case FormationClass.HorseArcher: return new Vec2(_wing, -8f);
                case FormationClass.LightCavalry: return new Vec2(_wing * 1.35f, -16f);
                default: return Vec2.Zero;
            }
        }

        /// <summary>The player's formations to their places, as the column has them: each once, once it is on our orders (one that came up
        /// late gets the march first, PartyOrders.Watch).</summary>
        private void PlaceMine()
        {
            PartyOrders orders = PartyOrders.Instance;
            Team team = Mission.PlayerTeam;
            if (orders == null || team == null) return;
            WorldPosition from = new WorldPosition(Mission.Scene, new Vec3(MyLine.x, MyLine.y, Mission.Scene.GetTerrainHeight(MyLine, true) + 0.3f));
            Vec2 right = new Vec2(Forward.y, -Forward.x);
            foreach (Formation f in team.FormationsIncludingEmpty)
            {
                if (f.CountOfUnits == 0 || _placed.Contains(f) || !orders.OnOurOrders(f)) continue;
                _placed.Add(f);
                Vec2 place = Place(f.FormationIndex);
                Vec2 at = MyLine + right * place.x + Forward * place.y;
                WorldPosition start = from;
                Vec3 end = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref start, at);
                if (!end.IsValid) continue;
                orders.Deploy(f, new WorldPosition(Mission.Scene, end), Forward);
                FormationsPlaced++;
            }
        }

        /// <summary>Walkers of the other parties to their slots: new ones given a slot, a budget of them sent.</summary>
        private void SendMen()
        {
            PartyPresence pp = PartyPresence.Instance;
            if (pp == null) return;
            Agent leader = Parley.Instance?.LeaderAgent;   // (the stand-off's: he rides out to the middle)
            foreach (MobileParty p in _others)
            {
                bool mine = p != Enemy && p.MapFaction != null && Enemy.MapFaction != null && p.MapFaction.IsAtWarWith(Enemy.MapFaction);
                foreach (Agent a in pp.MenOf(p))
                {
                    if (a == leader || _walkers.ContainsKey(a)) continue;
                    var w = new Walker { Agent = a, Slot = SlotFor(a, mine) };
                    _walkers[a] = w;
                    _toSend.Enqueue(w);
                }
            }
            for (int n = 0; n < SendPerUpdate && _toSend.Count > 0; n++)
            {
                Walker w = _toSend.Dequeue();
                Agent a = w.Agent;
                if (!a.IsActive()) continue;
                PartyPresence.Held.Add(a);
                WorldPosition from = a.GetWorldPosition();
                Vec3 end = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, w.Slot);
                if (!end.IsValid) continue;
                Vec2 towards = (a.Team == Mission.PlayerTeam || w.Slot.DistanceSquared(MyLine) < w.Slot.DistanceSquared(TheirLine)) ? Forward : -Forward;
                WorldPosition to = new WorldPosition(Mission.Scene, end);
                a.SetMaximumSpeedLimit(a.HasMount ? RiderPace : FootPace, false);
                a.SetWatchState(Agent.WatchState.Alarmed);
                a.SetScriptedPositionAndDirection(ref to, MathF.Atan2(-towards.x, towards.y), false, Agent.AIScriptedFrameFlags.NoAttack);
                w.Sent = true;
                MenSent++;
            }
        }

        /// <summary>His rank and file in his class's block on his side's line.</summary>
        private Vec2 SlotFor(Agent a, bool mine)
        {
            FormationClass c = ((a.Character as CharacterObject)?.GetFormationClass()) ?? FormationClass.Infantry;
            if (c >= FormationClass.NumberOfRegularFormations) c = FormationClass.Infantry;
            _blockCounts.TryGetValue((mine, c), out int i);
            _blockCounts[(mine, c)] = i + 1;
            Vec2 fwd = mine ? Forward : -Forward;
            Vec2 right = new Vec2(fwd.y, -fwd.x);
            Vec2 place = Place(c);
            bool rider = a.HasMount;
            const int Cols = 24;
            float file = rider ? 2.6f : 1.7f, rank = rider ? 3.6f : 2.2f;
            Vec2 line = (mine ? MyLine - fwd * 30f : TheirLine) + right * place.x + fwd * place.y;   // (allies behind the player's own)
            return line - fwd * ((i / Cols) * rank) + right * (((i % Cols) - (Cols - 1) * 0.5f) * file);
        }

        // ------------------------------------------------------------------ its ends

        /// <summary>The window is over: the fight starts at OpenWorldBattles' next look (its men kept Held until it takes them).</summary>
        public void Begin(string why)
        {
            if (Now != Phase.Forming) return;
            Now = Phase.Done;
            EndedBy = why;
            CloseCap();
            Log.Info($"deployment: over after {Elapsed:F0} s -- {why}; {MenSent} of the other parties' men sent to their lines, {FormationsPlaced} of the player's formations placed");
            if (_underParley) Parley.Instance?.BeginBattle(why);
        }

        /// <summary>The player ordered a charge (PartyOrders): his men do not hold the line, and if the window is on it ends.</summary>
        public void ChargeOrdered()
        {
            _keepLine = false;
            Begin("the player ordered a charge");
        }

        /// <summary>The fight has taken the men (OpenWorldBattles.StartPlayerFight). Those it did not take go back to their party.</summary>
        public void FightStarted()
        {
            if (Now == Phase.Forming) Begin("the fight started");
            foreach (Walker w in _walkers.Values) PartyPresence.Held.Remove(w.Agent);
            _walkers.Clear();
            _toSend.Clear();
        }

        /// <summary>No fight follows (a parley's end, the encounter gone, troops sent): everybody back on the march.</summary>
        public void StandDown(string why)
        {
            if (Now == Phase.None) return;
            Log.Info($"deployment: stood down after {Elapsed:F0} s -- {why}");
            foreach (Walker w in _walkers.Values)
            {
                PartyPresence.Held.Remove(w.Agent);
                Agent a = w.Agent;
                if (!a.IsActive()) continue;
                a.DisableScriptedMovement();
                a.SetMaximumSpeedLimit(-1f, false);
                a.SetWatchState(Agent.WatchState.Patrolling);
            }
            if (_ran) PartyOrders.Instance?.DeploymentOver();
            Clear();
        }

        /// <summary>The encounter goes to native without a fight here (troops sent, a surrender either way): the men go back on the march and
        /// no second window opens for it.</summary>
        public void Handover(string why)
        {
            MobileParty enemy = Enemy;
            bool had = Now != Phase.None;
            StandDown(why);
            if (!had) return;
            Now = Phase.Done;
            Enemy = enemy;
            EndedBy = why;
        }

        private void Clear()
        {
            CloseCap();
            _walkers.Clear();
            _toSend.Clear();
            _others.Clear();
            _placed.Clear();
            _blockCounts.Clear();
            Now = Phase.None;
            Enemy = null;
            _ran = false;
            _keepLine = false;
            _underParley = false;
        }

        private void CloseCap()
        {
            _cap?.Dispose();
            _cap = null;
        }

        public override void OnRemoveBehavior()
        {
            CloseCap();
            base.OnRemoveBehavior();
        }

        // ------------------------------------------------------------------ the tick

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (Now == Phase.None || !BattleSettings.BattleDeployment) return;
            if (Now == Phase.Done)
            {
                if (PlayerEncounter.Current == null && !OpenWorldCampaignContext.InPlayerFight) Clear();
                return;
            }
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            try { Tick(); }
            catch (Exception e)
            {
                Log.Info($"deployment: tick failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                Begin("deployment failed");
            }
        }

        private void Tick()
        {
            if (OpenWorldCampaignContext.InPlayerFight) { Begin("a fight is on"); return; }
            if (PlayerEncounter.Current == null || Enemy == null || !Enemy.IsActive)
            {
                StandDown("the encounter is gone");
                return;
            }
            PlaceMine();
            SendMen();
            if (_struck) { Begin("the player struck first"); return; }
            if (_underParley) return;   // (Parley's rules end it)
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) { Begin("the player is down"); return; }
            Vec2 at = me.Position.AsVec2;
            if (Elapsed > BattleSettings.BattleDeploymentSeconds) { Begin("the time ran out"); return; }
            if ((at - MyLine).Length > WalkAwayMetres) { Begin("the player walked away"); return; }
            if ((at - TheirLine).Length < RideAtMetres) { _keepLine = false; Begin("the player rode at them"); }
        }

        /// <summary>The player struck one of theirs (may arrive on a worker: a flag, as Parley's).</summary>
        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (Now != Phase.Forming || affectorAgent == null || affectedAgent == null) return;
            if (affectorAgent == Mission.MainAgent && _walkers.ContainsKey(affectedAgent)) _struck = true;
        }

        // ------------------------------------------------------------------ what the fight reads

        /// <summary>OpenWorldBattles.SpawnPoint: men with no agent yet come up in ranks behind their own line, not between the lines.</summary>
        public bool TryLine(bool mine, int i, int cols, float back, out Vec2 at)
        {
            at = Vec2.Zero;
            if (!_ran) return false;
            i %= cols * 40;   // (reinforcements fill the back ranks again)
            Vec2 rear = mine ? -Forward : Forward;
            Vec2 right = new Vec2(-rear.y, rear.x);
            at = (mine ? MyLine : TheirLine) + rear * (28f + back + (i / cols) * 2.2f) + right * (((i % cols) - (cols - 1) * 0.5f) * 1.7f);
            return true;
        }

        // ------------------------------------------------------------------ tests

        /// <summary>Mean metres from each sent man to his slot, and how many are within 12 m of it.</summary>
        public float MeanToSlot(out int near, out int sent)
        {
            float sum = 0f;
            near = sent = 0;
            foreach (Walker w in _walkers.Values)
            {
                if (!w.Sent || !w.Agent.IsActive()) continue;
                float d = (w.Agent.Position.AsVec2 - w.Slot).Length;
                sum += d;
                sent++;
                if (d < 12f) near++;
            }
            return sent > 0 ? sum / sent : -1f;
        }
    }
}
