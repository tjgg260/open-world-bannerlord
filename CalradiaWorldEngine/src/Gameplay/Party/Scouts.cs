using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// Scouts (Y): up to battle_settings.txt scouts (4) of your riders -- cavalry and horse archers first -- leave their
    /// formation and ride out ahead of you, spread across your path. A scout who sights a party (one not already reported
    /// in the last 2 minutes) gallops back and reports it: who, how many, which way from you and how far, and whether it
    /// is coming your way. Then he rides out again. Y again recalls them to their formations. In a fight they fight
    /// with the rest; they are gone with the column when you are taken or go indoors.
    /// </summary>
    public class Scouts : MissionLogic
    {
        public const InputKey Key = InputKey.Y;
        private const float Ahead = 600f;
        private const float Spread = 120f;
        private const float SightRange = 450f;
        private const float ReportDistance = 14f;
        private const float ReportAgain = 120f;

        private enum State { Out, Back, Recalled }

        private sealed class Scout
        {
            public Agent Agent;
            public CharacterObject Troop;
            public int Lane;
            public State State;
            public MobileParty Sighted;
            public float Retarget;
            public float HeadingHome;   // seconds riding back (Back or Recalled)
            public Agent Horse;         // his horse (left loose if he falls)
        }

        private static readonly HashSet<Agent> Riding = new HashSet<Agent>();
        internal static readonly bool WorldStateRiding = WorldStatics.Register("Scouts.Riding", Riding);
        public static bool IsScout(Agent a) => Riding.Contains(a);

        /// <summary>Metres from a point to the nearest scout out (PartyPresence shows parties near scouts with real men) -- or to the free camera
        /// while it carries the streaming (free_camera_streaming): what it looks at is shown as a scout's sight is.</summary>
        public static float NearestScout(Vec2 at)
        {
            float best = float.MaxValue;
            Vec2 eye = Cameras.WorldCameraView.Eye;
            if (eye.IsValid) best = (eye - at).Length;
            foreach (Agent a in Riding)
            {
                if (a.IsActive()) best = Math.Min(best, (a.Position.AsVec2 - at).Length);
            }
            return best;
        }

        // ---- Scouts in danger. Men of a hostile party who come within EngageRange of a scout turn on him (riders first)
        // and chase; he rides for home with what he saw. Nothing decides the outcome: he may outrun them, fight clear, or
        // fall -- then he is a man lost to the party, and his horse, riderless, makes its own way back to the column.
        private const float EngageRange = 60f;
        private const int ChasersPerScout = 6;

        private sealed class Chaser
        {
            public MobileParty Party;
            public CharacterObject Troop;
            public float LastNearScout;
        }

        private static readonly Dictionary<Agent, Chaser> Chasing = new Dictionary<Agent, Chaser>();
        internal static readonly bool WorldStateChasing = WorldStatics.Register("Scouts.Chasing", Chasing);
        public static bool IsChasing(Agent a) => Chasing.ContainsKey(a);

        private sealed class LooseHorse
        {
            public Agent Horse;
            public float Since, Best = float.MaxValue, BestAt;
        }
        private readonly List<LooseHorse> _looseHorses = new List<LooseHorse>();
        public int Ambushes { get; private set; }
        public int ScoutsLost { get; private set; }
        public int ChasersLost { get; private set; }
        public int HorsesHome { get; private set; }
        public static Scouts Instance => Mission.Current?.GetMissionBehavior<Scouts>();

        private readonly List<Scout> _scouts = new List<Scout>();
        private readonly Dictionary<MobileParty, float> _reported = new Dictionary<MobileParty, float>();
        private float _t, _timer;

        public int Out => _scouts.Count(s => s.Agent.IsActive());
        /// <summary>The scouts riding (tests).</summary>
        public IEnumerable<Agent> Riders => _scouts.Where(s => s.Agent.IsActive()).Select(s => s.Agent);
        /// <summary>Hostile men chasing a scout now / loose horses on their way back (tests).</summary>
        public static int ChasingNow => Chasing.Keys.Count(a => a.IsActive());
        public int LooseHorsesNow => _looseHorses.Count;
        public IEnumerable<Agent> LooseHorseAgents => _looseHorses.Select(h => h.Horse).Where(h => h.IsActive());
        /// <summary>Tests: scouts sight nothing (they ride on into whatever is ahead; meetings come only from closeness).</summary>
        public static bool TestBlind;
        public int Reports { get; private set; }
        /// <summary>R-92: places moved to a crest (line_of_sight_crest).</summary>
        public int Crests { get; private set; }
        private const float CrestReach = 150f;
        public string LastReport { get; private set; }
        public readonly List<string> ReportLog = new List<string>();

        public override void OnMissionTick(float dt)
        {
            SnapshotLoose();
            if (!_routHooked && OpenWorldCampaignContext.Current != null)
            {
                _routHooked = true;
                Mission.CanAgentRout_AdditionalCondition += CanRout;
            }
            // The horse the player rides (or last rode): it never leaves the world on its own (playtest 2026-10-16: off
            // the horse, turned round, and it was gone -- nothing to get back on).
            Agent rider = Mission.MainAgent;
            if (rider != null && rider.IsActive() && rider.MountAgent != null) _playerHorse = rider.MountAgent;
            if (_routHooked)
            {
                if (BattleSettings.RoutMountsOnMain) SweepLooseMounts(dt);
                SayRouts(dt);
            }
            if (!PartyPresence.Enabled || Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            _t += dt;
            Agent me = Mission.MainAgent;
            if (WorldMap.CweMapKeys.Pressed(WorldMap.CweMapKeys.Scouts) && me != null && me.IsActive() && Campaign.Current.CurrentMenuContext == null &&
                !Campaign.Current.ConversationManager.IsConversationInProgress)
            {
                if (_scouts.Any(s => s.State != State.Recalled)) Recall();
                else Send();
            }
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            Update(me);
        }

        /// <summary>Sends riders ahead (tests call it too); returns how many went.</summary>
        public int Send()
        {
            Agent me = Mission.MainAgent;
            PartyPresence pp = PartyPresence.Instance;
            if (me == null || pp == null) return 0;
            int want = Math.Max(1, BattleSettings.Scouts);
            var riders = pp.PlayerMen.Where(a => a.HasMount && !Riding.Contains(a) && !(a.Character?.IsHero ?? false))
                .OrderByDescending(a => a.Formation?.RepresentativeClass == FormationClass.HorseArcher || a.Formation?.RepresentativeClass == FormationClass.Cavalry)
                .ThenBy(a => (a.Position - me.Position).LengthSquared)
                .Take(want).ToList();
            if (riders.Count == 0)
            {
                InformationManager.DisplayMessage(new InformationMessage("You have no riders to send scouting."));
                return 0;
            }
            for (int i = 0; i < riders.Count; i++)
            {
                Agent a = riders[i];
                a.Formation = null;   // out of the formation, on his own errand
                a.SetMaximumSpeedLimit(-1f, false);
                Riding.Add(a);
                _scouts.Add(new Scout { Agent = a, Troop = a.Character as CharacterObject, Lane = i - riders.Count / 2, State = State.Out });
            }
            InformationManager.DisplayMessage(new InformationMessage($"{riders.Count} scouts ride out ahead. ({WorldMap.CweMapKeys.Describe(WorldMap.CweMapKeys.Scouts)} to recall them)"));
            Log.Info($"scouts: {riders.Count} sent ahead");
            return riders.Count;
        }

        public void Recall()
        {
            foreach (Scout s in _scouts) { s.State = State.Recalled; s.HeadingHome = 0f; }
            InformationManager.DisplayMessage(new InformationMessage("Your scouts are called back."));
            Log.Info($"scouts: recalled ({_scouts.Count})");
        }

        private void Update(Agent me)
        {
            _scouts.RemoveAll(s =>
            {
                if (s.Agent.IsActive() && s.Agent.Team == Mission.PlayerTeam && !OpenWorldCampaignContext.InPlayerFight) return false;
                Riding.Remove(s.Agent);   // fell, taken into a fight (he fights with his formation), or faded with the column
                return true;
            });
            if (me == null || !me.IsActive()) return;
            Vec2 here = me.Position.AsVec2;
            Vec2 heading = me.Velocity.AsVec2.LengthSquared > 0.5f ? me.Velocity.AsVec2.Normalized() :
                me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            // Chases and loose horses go on with no scout left (the last one fell: his chasers stayed hostile for good,
            // and his horse never came back, when this returned early on no scouts).
            if (_scouts.Count > 0) Skirmish(here);
            EndChases(here);
            LooseHorses(here, heading);
            foreach (Scout s in _scouts.ToList())
            {
                Agent a = s.Agent;
                if (a.MountAgent != null) s.Horse = a.MountAgent;
                float toMe = (a.Position.AsVec2 - here).Length;
                switch (s.State)
                {
                    case State.Out:
                        MobileParty seen = Sight(a);
                        if (seen != null)
                        {
                            s.Sighted = seen;
                            _reported[seen] = _t;
                            s.State = State.Back;
                            Log.Info($"scouts: {seen.Name} sighted {(LivingWorld.MapToScene(seen.Position.ToVec2()) - a.Position.AsVec2).Length:F0} m from a scout -- riding back");
                            Go(a, here);
                            break;
                        }
                        if ((s.Retarget -= 0.5f) <= 0f)
                        {
                            s.Retarget = 5f;
                            Vec2 point = here + heading * Ahead + heading.RightVec() * (s.Lane * Spread);
                            Gameplay.Sight.SightRaster map = Gameplay.Sight.SightLogic.Map;
                            if (BattleSettings.LineOfSight && BattleSettings.LineOfSightCrest && map != null)
                            {
                                // R-92 D8: the best crest near his place, to look from (the highest open ground within 150 m).
                                Gameplay.Sight.SightRules.BestCrest(map, point.x, point.y, CrestReach, out float cx, out float cy);
                                if (cx != point.x || cy != point.y) Crests++;
                                point = new Vec2(cx, cy);
                            }
                            Go(a, point);
                        }
                        break;
                    case State.Back:
                        s.HeadingHome += 0.5f;
                        if (s.HeadingHome > 40f && toMe > 60f) CatchUp(a, here, heading);
                        if (toMe < ReportDistance)
                        {
                            Report(s, me);
                            s.HeadingHome = 0f;
                            s.Sighted = null;
                            s.State = State.Out;
                            s.Retarget = 0f;
                        }
                        else Go(a, here);
                        break;
                    case State.Recalled:
                        s.HeadingHome += 0.5f;
                        if (s.HeadingHome > 20f && toMe > 60f) CatchUp(a, here, heading);
                        if (toMe < ReportDistance * 1.5f)
                        {
                            Riding.Remove(a);
                            _scouts.Remove(s);
                            a.DisableScriptedMovement();
                            PartyOrders.Assign(a, s.Troop);
                        }
                        else Go(a, here);
                        break;
                }
            }
        }

        private void Skirmish(Vec2 here)
        {
            PartyPresence pp = PartyPresence.Instance;
            Team enemy = Mission.GetMissionBehavior<OpenWorldBattles>()?.EnemyTeam;
            if (pp == null || enemy == null) return;
            foreach (Scout s in _scouts.Where(x => x.Agent.IsActive() && x.State != State.Recalled).ToList())
            {
                Agent scout = s.Agent;
                var near = pp.HostileMenNear(scout.Position.AsVec2, EngageRange);
                if (near.Count == 0) continue;
                int already = Chasing.Count(kv => kv.Key.IsActive() && (kv.Key.Position.AsVec2 - scout.Position.AsVec2).Length < EngageRange * 2f);
                foreach (var (man, party) in near.OrderByDescending(x => x.Agent.HasMount).Take(Math.Max(0, ChasersPerScout - already)))
                {
                    if (Chasing.ContainsKey(man)) continue;
                    man.DisableScriptedMovement();
                    man.SetMaximumSpeedLimit(-1f, false);
                    man.SetTeam(enemy, true);
                    if (man.MountAgent != null) man.MountAgent.SetTeam(enemy, true);
                    man.SetWatchState(Agent.WatchState.Alarmed);
                    man.SetAutomaticTargetSelection(true);
                    Chasing[man] = new Chaser { Party = party, Troop = man.Character as CharacterObject, LastNearScout = _t };
                }
                if (s.State == State.Out)
                {
                    // Seen and set upon: he rides for home with what he saw.
                    s.Sighted = near[0].Party;
                    _reported[s.Sighted] = _t;
                    s.State = State.Back;
                    s.HeadingHome = 0f;
                    Ambushes++;
                    Log.Info($"scouts: a scout ran into {near[0].Party.Name} -- {near.Count} of its men within {EngageRange:F0} m turn on him; he rides for home");
                }
            }
        }

        private void EndChases(Vec2 here)
        {
            // A chase ends when no scout is within 150 m of the chaser for 15 s, or he comes within 120 m of the player's
            // army: he goes back to his party's march.
            PartyPresence pp = PartyPresence.Instance;
            OpenWorldBattles battles = Mission.GetMissionBehavior<OpenWorldBattles>();
            foreach (var kv in Chasing.ToList())
            {
                Agent man = kv.Key;
                if (!man.IsActive()) { Chasing.Remove(man); continue; }
                // A battle's man now (the scouts' fight grew into one): the battle owns his team. Standing him down here
                // gave a fighter no team -- nobody could strike him, nor he anyone, and the fight stalled with foes 1.5 m
                // apart (fieldmorale run 20261105_170831: four Forest Bandits, team "" after their army broke).
                if (battles != null && battles.IsFighter(man)) { Chasing.Remove(man); continue; }
                // No longer one of his party's walkers: handed to a battle by TakeMen (which gave him his battle team) --
                // no longer ours to send back, nor to count as a loss when he falls (the battle reports that); or walking
                // off out of sight with his party no longer shown here -- he stands down first.
                if (pp != null && pp.PartyOf(man) == null)
                {
                    if (pp.IsLeaving(man)) StandDown(man);
                    Chasing.Remove(man);
                    continue;
                }
                bool scoutNear = Riding.Any(r => r.IsActive() && (r.Position.AsVec2 - man.Position.AsVec2).Length < 150f);
                if (scoutNear) kv.Value.LastNearScout = _t;
                if (_t - kv.Value.LastNearScout > 15f || (man.Position.AsVec2 - here).Length < 120f)
                {
                    StandDown(man);
                    Chasing.Remove(man);
                }
            }
        }

        /// <summary>A chaser goes back to walking terms: no team, no targets.</summary>
        private static void StandDown(Agent man)
        {
            man.SetAutomaticTargetSelection(false);
            man.SetWatchState(Agent.WatchState.Patrolling);
            man.SetTeam(null, true);
            if (man.MountAgent != null) man.MountAgent.SetTeam(null, true);
        }

        /// <summary>A fallen scout's horse makes its way back to the column (towards the player's rear, as a horse heads for
        /// the herd); it stops there, loose, for anyone to take.</summary>
        private void LooseHorses(Vec2 here, Vec2 heading)
        {
            foreach (var h in _looseHorses.ToList())
            {
                Agent horse = h.Horse;
                if (!horse.IsActive() || horse.RiderAgent != null || _t - h.Since > 300f)
                {
                    Log.Info($"scouts: a loose horse is no longer coming back -- {(!horse.IsActive() ? $"gone ({horse.State})" : horse.RiderAgent != null ? $"ridden by {horse.RiderAgent.Name} (team {horse.RiderAgent.Team?.Side})" : "out 300 s")}, " +
                             $"{(horse.Position.AsVec2 - here).Length:F0} m from the player");
                    _looseHorses.Remove(h);
                    continue;
                }
                if ((horse.Position.AsVec2 - here).Length < 25f)
                {
                    horse.DisableScriptedMovement();
                    _looseHorses.Remove(h);
                    HorsesHome++;
                    InformationManager.DisplayMessage(new InformationMessage("A riderless horse trots back to the column."));
                    Log.Info("scouts: a fallen scout's horse came back to the column");
                    continue;
                }
                float d = (horse.Position.AsVec2 - here).Length;
                if (d < h.Best - 5f) { h.Best = d; h.BestAt = _t; }
                else if (_t - h.BestAt > 20f)
                {
                    // No nearer for 20 s (a river, a wall, a cliff between): it finds its way out of sight.
                    CatchUp(horse, here, heading);
                    h.Best = (horse.Position.AsVec2 - here).Length;
                    h.BestAt = _t;
                }
                if (((int)(_t * 2f)) % 6 == 0) Home(horse, here, heading);
            }
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (_looseHorses.Any(h => h.Horse == affected))
            {
                Log.Info($"scouts: a loose horse removed: {state}, by {affector?.Name.ToString() ?? "nobody"}, blow {blow.DamageType} {blow.InflictedDamage}");
            }
            if (Chasing.TryGetValue(affected, out Chaser c))
            {
                // A hostile party's man cut down by a scout: the party's loss, as in a battle.
                Chasing.Remove(affected);
                ChasersLost++;
                try
                {
                    if (c.Party.IsActive && c.Troop != null && !c.Troop.IsHero)
                    {
                        if (state == AgentState.Killed) c.Party.MemberRoster.AddToCounts(c.Troop, -1);
                        else if (state == AgentState.Unconscious) c.Party.MemberRoster.AddToCounts(c.Troop, 0, woundedCount: 1);
                        // (else faded with his column, or fled: no loss -- as the scouts' own branch below and OpenWorldBattles)
                    }
                }
                catch (Exception e) { Log.Info($"scouts: recording {c.Party.Name}'s loss failed: {e.Message}"); }
                Log.Info($"scouts: one of {c.Party.Name}'s men {(state == AgentState.Killed ? "killed" : "knocked down")} by a scout");
                return;
            }
            if (!Riding.Contains(affected)) return;
            Scout s = _scouts.FirstOrDefault(x => x.Agent == affected);
            Riding.Remove(affected);
            if (s == null) return;
            _scouts.Remove(s);
            // Faded with the column (he left the party, the party went away): not a fallen scout.
            if (state != AgentState.Killed && state != AgentState.Unconscious) return;
            ScoutsLost++;
            string by = affector != null && Chasing.TryGetValue(affector, out Chaser k) ? $" by {k.Party.Name}" : "";
            try
            {
                if (s.Troop != null && !s.Troop.IsHero)
                {
                    if (state == AgentState.Killed) MobileParty.MainParty.MemberRoster.AddToCounts(s.Troop, -1);
                    else MobileParty.MainParty.MemberRoster.AddToCounts(s.Troop, 0, woundedCount: 1);
                }
            }
            catch (Exception e) { Log.Info($"scouts: recording the loss failed: {e.Message}"); }
            string what = state == AgentState.Killed ? "was killed" : "was cut down and left for dead";
            InformationManager.DisplayMessage(new InformationMessage($"One of your scouts ({s.Troop?.Name}) {what}{by}.", new Color(1f, 0.35f, 0.3f)));
            Log.Info($"scouts: a scout {what}{by}");
            Agent horse = s.Horse;
            if (horse != null && horse.IsActive() && horse.RiderAgent == null)
            {
                _looseHorses.Add(new LooseHorse { Horse = horse, Since = _t, BestAt = _t });
                Agent me = Mission.MainAgent;
                if (me != null && me.IsActive()) Home(horse, me.Position.AsVec2, me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f));   // heading home at once
            }
        }

        /// <summary>A scout with no way back (the straight line home blocked): brought to the rear of the player where
        /// nobody sees it happen.</summary>
        private static void CatchUp(Agent a, Vec2 here, Vec2 heading)
        {
            PartyPresence pp = PartyPresence.Instance;
            if (pp == null || !pp.Hidden(a.Position)) return;
            Scene scene = Mission.Current.Scene;
            Vec2 rear = here - heading * 25f;
            var from = new WorldPosition(scene, new Vec3(here.x, here.y, scene.GetTerrainHeight(here, true)));
            Vec3 spot = scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, rear);
            if (!pp.Hidden(spot)) return;
            a.TeleportToPosition(spot);
            Log.Info($"scouts: a scout with no way back caught up out of sight");
        }

        /// <summary>A loose horse's way home: to the column's rear by a path (the engine plans it), not a straight line.</summary>
        private static void Home(Agent horse, Vec2 here, Vec2 heading)
        {
            Scene scene = Mission.Current.Scene;
            var from = new WorldPosition(scene, new Vec3(here.x, here.y, scene.GetTerrainHeight(here, true)));
            Vec3 rear = scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, here - heading * 15f);
            var wp = new WorldPosition(scene, rear);
            horse.SetScriptedPosition(ref wp, false);
        }

        private static void Go(Agent a, Vec2 point)
        {
            Scene scene = Mission.Current.Scene;
            var from = new WorldPosition(scene, a.Position);
            Vec3 reach = scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, point);
            var wp = new WorldPosition(scene, reach);
            a.SetScriptedPosition(ref wp, false);
        }

        /// <summary>The nearest party within sight of a scout that has not been reported lately (the player's own excepted).
        /// Without line_of_sight: a fixed 450 m all round. With it (R-92): what the scout can really see from his saddle over the
        /// sight map, as far as the party's sight reaches (LINE_OF_SIGHT.md 1, 4).</summary>
        private MobileParty Sight(Agent scout)
        {
            if (TestBlind) return null;
            Vec2 at = scout.Position.AsVec2;
            bool real = BattleSettings.LineOfSight && Gameplay.Sight.SightLogic.Ready;
            float dayRange = real ? Gameplay.Sight.SightLogic.DayRangeMetres(MobileParty.MainParty) : 0f;
            float reach = real ? dayRange * (1f + Gameplay.Sight.SightRules.VantageMax) : SightRange;
            MobileParty best = null;
            float bestD = reach;
            foreach (MobileParty p in MobileParty.All)
            {
                if (p == MobileParty.MainParty || !p.IsActive || p.CurrentSettlement != null || p.IsCurrentlyAtSea || p.MemberRoster.TotalManCount == 0) continue;
                if (p.Army != null && p.Army.LeaderParty != p) continue;   // an army: reported by its leader
                if (_reported.TryGetValue(p, out float when) && _t - when < ReportAgain) continue;
                float d = (LivingWorld.MapToScene(p.Position.ToVec2()) - at).Length;
                if (d >= bestD) continue;
                if (real && !Gameplay.Sight.SightLogic.SeesParty(at.x, at.y, Gameplay.Sight.SightRules.EyeMounted, dayRange, p)) continue;
                bestD = d;
                best = p;
            }
            return best;
        }

        /// <summary>The scouts riding now, into a list (no allocation; the sight logic's watchers).</summary>
        public void CopyRiders(List<Agent> into)
        {
            into.Clear();
            foreach (Scout s in _scouts)
            {
                if (s.Agent != null && s.Agent.IsActive() && s.State != State.Recalled) into.Add(s.Agent);
            }
        }

        private void Report(Scout s, Agent me)
        {
            MobileParty p = s.Sighted;
            if (p == null || !p.IsActive) return;
            Vec2 where = LivingWorld.MapToScene(p.Position.ToVec2());
            Vec2 off = where - me.Position.AsVec2;
            int men = p.Army != null ? p.Army.TotalManCount : p.MemberRoster.TotalManCount;
            string who = Society.HeraldryLogic.DescribeParty(p) ?? (p.Army != null ? $"the army of {p.Army.LeaderParty.LeaderHero?.Name ?? p.Name}" : p.Name.ToString());
            string side = p.MapFaction == null ? "" : $" ({p.MapFaction.Name})";
            bool hostile = p.MapFaction != null && p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction);
            Vec2 toMe = -off;
            bool coming = p.IsMoving && p.Bearing.LengthSquared > 0.01f && toMe.LengthSquared > 1f && Vec2.DotProduct(p.Bearing.Normalized(), toMe.Normalized()) > 0.6f;
            string count = $"{men} men";
            if (BattleSettings.LineOfSight)
            {
                // R-92: counted by eye, as well as his Scouting allows.
                float skill = s.Troop != null ? s.Troop.GetSkillValue(DefaultSkills.Scouting) / 300f : 0f;
                count = Gameplay.Sight.SightRules.RoughCount(men, Math.Max(skill, 0.34f));
            }
            string text = $"Scout: {who}{side}, {count}, {off.Length:F0} m to the {Compass(off)}{(coming ? ", coming your way" : p.IsMoving ? "" : ", not moving")}{(hostile ? " -- hostile!" : "")}";
            InformationManager.DisplayMessage(new InformationMessage(text, hostile ? new Color(1f, 0.35f, 0.3f) : new Color(0.85f, 0.85f, 0.7f)));
            Reports++;
            LastReport = text;
            ReportLog.Add(text);
            Log.Info("scouts: " + text);
        }

        /// <summary>Eight-point compass from a scene offset (+y north, +x east, as the campaign map).</summary>
        private static string Compass(Vec2 v)
        {
            string[] names = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
            double deg = Math.Atan2(v.x, v.y) * 180.0 / Math.PI;
            int i = (int)Math.Round(((deg % 360) + 360) % 360 / 45.0) % 8;
            return names[i];
        }

        private bool _routHooked;

        /// <summary>Native fades a riderless horse out as soon as it wanders (CommonAIComponent: a routing agent outside the
        /// mission's boundaries -- the open world has none -- leaves the field). The player's own horse never does (they
        /// get back on it); a fallen scout's horse stays to come home; any other loose horse leaves only out of sight (no
        /// horse vanishing in view).</summary>
        private Agent _playerHorse;

        /// <summary>R-153 horse_call: a horse brought or made for the player is their horse (never routed or faded as a loose mount).</summary>
        public void AdoptPlayerHorse(Agent a) { if (a != null) _playerHorse = a; }

        /// <summary>Mission.CanAgentRout, which native calls from the parallel agent tick (CommonAIComponent.OnTickParallel,
        /// on worker threads: the worker tripwire, 2026-10-25). So no allocation and no walk over the loose-horse list
        /// here: the main tick leaves a by-index snapshot of it (SnapshotLoose), read here.</summary>
        private bool CanRout(Agent a)
        {
            if (!a.IsMount || a.RiderAgent != null) return !(OpenWorldBattles.HoldRouters && a.IsHuman);   // (battle_morale, battle_orders: a running man leaves by OpenWorldBattles.LeaveField, not where he stands)
            // R-125 crash (run 20261124_163320; rout_mounts_on_main): native fades what we allow here from inside its parallel agent tick, which walks
            // Mission.AllAgents by index; an unseen agent goes at once. At 1 it is told no, and SweepLooseMounts fades the same mounts on the main tick.
            if (BattleSettings.RoutMountsOnMain) { System.Threading.Interlocked.Increment(ref _routRefused); return false; }
            if (a == _playerHorse) return false;   // the player's own horse waits where they left it
            byte[] loose = _looseMark;
            int i = a.Index;
            if (i >= 0 && i < loose.Length && loose[i] != 0) return false;
            bool hidden = PartyPresence.Instance?.Hidden(a.Position) ?? true;
            if (hidden) System.Threading.Interlocked.Increment(ref _routAllowed);
            return hidden;
        }

        // (Counted on the workers, said on the main tick: how often native was let fade a riderless mount from its parallel tick, and refused.)
        private static long _routAllowed, _routRefused, _routSaidAllowed, _routSaidRefused;
        private float _routSayIn = 30f, _sweepIn;
        private readonly List<Agent> _leaving = new List<Agent>();
        /// <summary>Riderless mounts faded by <see cref="SweepLooseMounts"/> (tests and the log).</summary>
        public static int MountsFadedOnMain { get; private set; }
        public static long RoutAllowed => System.Threading.Interlocked.Read(ref _routAllowed);

        /// <summary>rout_mounts_on_main: what native's CommonAIComponent.OnTickParallel does to a riderless mount that may rout, done here on the main
        /// tick (Logic/LooseMountRule, its own tests): a mount with no rider, AI-driven, running away, retreating or a wanderer wandering, not the
        /// player's horse nor a scout's coming home, out of sight, at its retreat point or outside the boundaries or near one, starts fading out.</summary>
        private void SweepLooseMounts(float dt)
        {
            if ((_sweepIn -= dt) > 0f) return;
            _sweepIn = Logic.LooseMountRule.Period;
            MBReadOnlyList<Agent> agents = Mission.Agents;
            byte[] loose = _looseMark;
            PartyPresence presence = PartyPresence.Instance;
            _leaving.Clear();
            for (int k = 0; k < agents.Count; k++)
            {
                Agent a = agents[k];
                if (a == null || !a.IsMount || a.RiderAgent != null || !a.IsActive() || !a.IsAIControlled || a.IsFadingOut()) continue;
                bool retreating = a.CommonAIComponent != null && a.CommonAIComponent.IsRetreating;
                bool canWander = a.GetAgentFlags().HasAnyFlag(AgentFlag.CanWander);
                bool wandering = canWander && a.IsWandering();
                if (!a.IsRunningAway && !retreating && !wandering) continue;   // (the cheap reads first: Hidden may cast a ray)
                int i = a.Index;
                bool scouts = i >= 0 && i < loose.Length && loose[i] != 0;
                if (!Logic.LooseMountRule.MayLeave(a.IsRunningAway, retreating, canWander, wandering, a == _playerHorse, scouts, presence?.Hidden(a.Position) ?? true)) continue;
                Vec3 pos = a.Position;
                WorldPosition back = a.GetRetreatPos();
                float reach = Logic.LooseMountRule.ReachSquared(Logic.LooseMountRule.Period, a.Velocity.AsVec2.LengthSquared, a.Monster.BodyCapsuleRadius);
                bool backValid = back.AsVec2.IsValid;
                if (!Logic.LooseMountRule.AtEdge(backValid, backValid ? back.AsVec2.DistanceSquared(pos.AsVec2) : 0f, backValid ? back.GetGroundVec3().DistanceSquared(pos) : 0f,
                        Mission.IsPositionInsideBoundaries(pos.AsVec2), pos.DistanceSquared(Mission.GetClosestBoundaryPosition(pos.AsVec2).ToVec3()), reach)) continue;
                _leaving.Add(a);
            }
            foreach (Agent a in _leaving)
            {
                try
                {
                    string what = MountsFadedOnMain < 12 ? $"{a.Name} at {(Mission.MainAgent != null ? (a.Position - Mission.MainAgent.Position).Length : -1f):F0} m" : null;
                    a.StartFadingOut();
                    MountsFadedOnMain++;
                    if (what != null) Log.Info($"scouts: a loose mount leaves the world on the main tick (rout_mounts_on_main): {what}");
                }
                catch (Exception e) { Log.Info($"scouts: a loose mount could not leave: {e.GetType().Name}: {e.Message}"); }
            }
            _leaving.Clear();
        }

        /// <summary>Every 30 s, when it changed: how often native was let fade a riderless mount inside its parallel tick, or refused (both arms of the pair).</summary>
        private void SayRouts(float dt)
        {
            if ((_routSayIn -= dt) > 0f) return;
            _routSayIn = 30f;
            long allowed = System.Threading.Interlocked.Read(ref _routAllowed), refused = System.Threading.Interlocked.Read(ref _routRefused);
            if (allowed == _routSaidAllowed && refused == _routSaidRefused) return;
            _routSaidAllowed = allowed;
            _routSaidRefused = refused;
            Log.Info($"scouts: native asked whether a riderless mount may rout: {allowed} yes out of sight (native fades it inside its parallel agent tick), " +
                     $"{refused} no (rout_mounts_on_main); {MountsFadedOnMain} faded on the main tick");
        }

        // The loose horses by agent index (1 = a fallen scout's horse, staying to come home), for CanRout on the workers.
        // Rebuilt on the main tick, before the parallel agent tick starts (it doesn't run during our OnMissionTick).
        private volatile byte[] _looseMark = new byte[0];
        private readonly List<int> _looseMarked = new List<int>();

        private void SnapshotLoose()
        {
            byte[] mark = _looseMark;
            foreach (int i in _looseMarked) if (i < mark.Length) mark[i] = 0;
            _looseMarked.Clear();
            foreach (LooseHorse h in _looseHorses)
            {
                int i = h.Horse?.Index ?? -1;
                if (i < 0) continue;
                if (i >= mark.Length)
                {
                    var grown = new byte[Math.Max(i + 1, mark.Length * 2 + 64)];
                    Array.Copy(mark, grown, mark.Length);
                    _looseMark = mark = grown;
                }
                mark[i] = 1;
                _looseMarked.Add(i);
            }
        }

        public override void OnRemoveBehavior()
        {
            if (_routHooked) Mission.CanAgentRout_AdditionalCondition -= CanRout;
            _routHooked = false;
            Riding.Clear();
            Chasing.Clear();
            base.OnRemoveBehavior();
        }
    }
}
