using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// AI hunters (WISHLIST_WORLD 4 "AI hunters", battle_settings alive_hunters) and joining a hunt (WISHLIST_SOCIETY_WAR
    /// D.3 "Ask to join a hunt", ask_hunt; the patrol half is <see cref="RideAlongBehavior"/>):
    /// <list type="bullet">
    /// <item><b>Who:</b> by day (7-18), now and then, one party near the player: in a lord's forest (Reserves) the
    /// lord's hunt (a master of the hunt, the seat culture's noble recruit, and two huntsmen, its militia archers, with
    /// two or three hounds); in other forest and open country near a village, two of its men with bows and a dog. They
    /// come in out of view 220-280 m off.</item>
    /// <item><b>What:</b> they work the land towards the player's side looking for game (WildlifeLogic's deer, boar
    /// and hares within 300 m); found, the hounds run at it and the hunters close at a run; a hunter within 35 m with a
    /// clear line takes his shot a moment later and the beast falls; they gather at the carcass and break it up, then
    /// go on. Two kills, 25 minutes, nightfall or the player far off, and they go home.</item>
    /// <item><b>Joining</b> (ask_hunt): "[F] Ask to join the hunt" at one of them. Village hunters always let you; the
    /// lord's master of the hunt does if the lord thinks well enough of you (relation -5 or better, and a clan of tier
    /// 2, or relation 10). Joined, every beast the party takes gives you a share (2 meat), what you kill within 200 m of
    /// the master in his lord's forest is no poaching, and when the hunt goes home the lord's opinion of you rises
    /// (+1) and you learn from it (Scouting).</item>
    /// </list>
    /// They are of the player's side like a village's people: no fights; they witness poaching like anyone.
    /// </summary>
    public partial class WildlifeLogic
    {
        public enum HuntState { Seek, Drive, Gather, Leave }

        public sealed class HuntParty
        {
            public bool Lords, Joined;
            public Reserves.Reserve Reserve;
            public Settlement Home;
            public string Name;
            public Agent Leader;
            public readonly List<Agent> Hunters = new List<Agent>();
            public readonly List<Dogs.Dog> Hounds = new List<Dogs.Dog>();
            public HuntState State;
            public Group Quarry;
            public Agent Target, Shooter;
            public Vec3 Carcass;
            public float Born, NextThink, NextWander, AimSince = -1f, StateSince;
            public int Kills;
            // alive_hunters_stalk: the man who goes in alone, when game may next be picked after a drive came to nothing, and
            // an arrow in the air (level 2).
            public Agent Stalker, ArrowAt;
            public Vec3 ArrowAim;
            public float NextQuarry, ArrowLands = -1f;
            public int Drives, Flushed;
            public bool Told;
            // hunt_talk: when game was last in reach (a joined hunt that finds none for HuntJoinRules.GiveUpSeconds goes home, and says so).
            public float LastGame;
        }

        /// <summary>alive_hunters_stalk: within this of the hunt's leader the player is told who they are and that they may be joined.</summary>
        public const float HuntTellMetres = 110f;
        public int HuntsTold { get; private set; }

        /// <summary>alive_hunters_stalk: how far from the game the party waits with its hounds beyond the game's own sight and
        /// hearing, the longest shot, and how long a stalk may take.</summary>
        public const float StalkHoldBeyond = 15f, StalkShotMax = 46f, StalkSeconds = 240f;

        private HuntParty _hunt;
        private float _nextHuntCheck = 60f;
        private static ActionIndexCache? _actHunterStoop;
        private static ActionIndexCache ActHunterStoop => LateAct(ref _actHunterStoop, "act_pickup_down_begin");

        public HuntParty Hunt => _hunt;
        public int HuntsSpawned { get; private set; }
        public int HuntKills { get; private set; }
        public int HuntsJoined { get; private set; }
        public string LastHunt { get; private set; } = "";

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            InteractionHub.RegisterFirst(new JoinHuntHandler());
        }

        /// <summary>Each second (with the cells): a hunt may come out.</summary>
        private void TickHunters(Agent me)
        {
            if (_hunt != null) return;
            if (!BattleSettings.AliveHunters || _t < _nextHuntCheck) return;
            _nextHuntCheck = _t + 90f;
            float hour = Hour;
            if (hour < 7f || hour > 18f || MobileParty.MainParty.CurrentSettlement != null || MobileParty.MainParty.IsCurrentlyAtSea || Context.OpenWorldCampaignContext.InPlayerFight) return;
            if (_rng.NextDouble() > 0.4) return;
            Vec2 p = me.Position.AsVec2;
            Reserves.Reserve r = Reserves.At(p);
            if (r != null) { SpawnHunt(me, true, r, r.Seat, false); return; }
            TerrainType t = TerrainAt(p);
            Reserves.Place village = Reserves.Nearest(Reserves.Villages, p, out float dv);
            if (village == null || dv > 3000f || dv < 400f) return;
            if (t == TerrainType.Forest || t == TerrainType.Plain || t == TerrainType.Steppe || t == TerrainType.RuralArea) SpawnHunt(me, false, null, village.Settlement, false);
        }

        /// <summary>A hunting party out of view near the player (tests: at a spot in view, any hour).</summary>
        public HuntParty SpawnHunt(Agent me, bool lords, Reserves.Reserve reserve, Settlement home, bool test)
        {
            CultureObject culture = home?.Culture;
            if (culture == null || me == null) return null;
            Vec3 spot = Vec3.Invalid;
            for (int tries = 0; tries < 12 && !spot.IsValid; tries++)
            {
                float a = (float)(_rng.NextDouble() * Math.PI * 2), dist = test ? 60f : 220f + 60f * (float)_rng.NextDouble();
                Vec2 c = me.Position.AsVec2 + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * dist;
                if (!test && !Hidden(c, me, null)) continue;
                spot = OnNavmesh(c);
            }
            if (!spot.IsValid) return null;
            var h = new HuntParty
            {
                Lords = lords, Reserve = reserve, Home = home, Born = _t, State = HuntState.Seek, LastGame = _t,
                Name = lords ? $"{reserve?.Owner?.Leader?.Name?.ToString() ?? home.Name.ToString()}'s hunt" : $"hunters from {home.Name}",
            };
            CharacterObject master = lords ? culture.EliteBasicTroop ?? culture.BasicTroop : culture.RangedMilitiaTroop ?? culture.BasicTroop;
            CharacterObject huntsman = culture.RangedMilitiaTroop ?? culture.BasicTroop;
            int men = lords ? 3 : 2;
            for (int i = 0; i < men; i++)
            {
                Vec3 at = OnNavmesh(spot.AsVec2 + new Vec2(i * 2.5f, (i % 2) * 2f));
                if (!at.IsValid) at = spot;
                Agent a = SpawnHuman(i == 0 ? master : huntsman, at, (me.Position.AsVec2 - at.AsVec2).Normalized());
                if (a != null) h.Hunters.Add(a);
            }
            if (h.Hunters.Count == 0) return null;
            h.Leader = h.Hunters[0];
            int hounds = lords ? 2 + _rng.Next(2) : 1;
            for (int i = 0; i < hounds; i++)
            {
                Dogs.Dog d = Dogs.Instance?.SpawnPackDog(h.Leader, OnNavmesh(spot.AsVec2 + new Vec2(-2f - i, 1.5f)), "hunt_" + HuntsSpawned);
                if (d != null) h.Hounds.Add(d);
            }
            _hunt = h;
            HuntsSpawned++;
            LastHunt = $"{h.Name}: {h.Hunters.Count} men, {h.Hounds.Count} hounds at ({spot.x:F0},{spot.y:F0})";
            Log.Info("wildlife: " + LastHunt);
            return h;
        }

        private Agent SpawnHuman(CharacterObject troop, Vec3 at, Vec2 dir)
        {
            if (troop == null) return null;
            try
            {
                if (!dir.IsNonZero()) dir = new Vec2(0f, 1f);
                Monster monster = TaleWorlds.Core.FaceGen.GetBaseMonsterFromRace(troop.Race);
                var data = new AgentBuildData(troop).Team(global::CalradiaWorldEngine.Gameplay.Battle.CiviliansTeam.Or(Mission.PlayerTeam)).TroopOrigin(new SideOrigin(troop)).Equipment(troop.FirstBattleEquipment.Clone())
                    .Monster(monster).InitialPosition(in at).InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true);
                Agent a = Mission.SpawnAgent(data);
                if (a == null) return null;
                if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
                a.SetWatchState(Agent.WatchState.Patrolling);
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"wildlife: a hunter could not be spawned: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        /// <summary>Every frame: the hunt's turn twice a second.</summary>
        private void ThinkHunt(Agent me)
        {
            HuntParty h = _hunt;
            if (h == null || _t < h.NextThink) return;
            h.NextThink = _t + 0.5f;
            h.Hunters.RemoveAll(a => a == null || !a.IsActive());
            if (h.Hunters.Count == 0) { EndHunt(false); return; }
            if (h.Leader == null || !h.Leader.IsActive()) h.Leader = h.Hunters[0];
            Vec2 lp = h.Leader.Position.AsVec2, mp = me.Position.AsVec2;
            float toMe = (lp - mp).Length;
            if (!BattleSettings.AliveHunters || !BattleSettings.Wildlife) { EndHunt(true); return; }
            bool empty = BattleSettings.HuntTalk && h.State == HuntState.Seek && Party.HuntJoinRules.GiveUp(h.Joined, _t - h.LastGame);
            if (h.State != HuntState.Leave && (empty || h.Kills >= 2 || _t - h.Born > 1500f || Hour > 19f || Hour < 6f || toMe > 650f))
            {
                if (empty) Say(h.Lords ? "The master of the hunt: \"The wood's empty today. We'll try the far side another time.\"" : "The hunters: \"Nothing moving today. We're for home.\"");
                h.State = HuntState.Leave;
                h.StateSince = _t;
                Rise(h);
                foreach (Dogs.Dog d in h.Hounds) Dogs.Chase(d, null);
                if (h.Joined) Farewell(h);
                Log.Info($"wildlife: {h.Name} go home ({h.Kills} beasts)");
            }
            // A hunt that has come near says who it is: before, two men and a dog in the trees gave a rider no sign they could be joined.
            if (!h.Told && h.State != HuntState.Leave && toMe < HuntTellMetres && BattleSettings.AliveHuntersStalk > 0 && BattleSettings.AskHunt)
            {
                h.Told = true;
                HuntsTold++;
                Say(h.Lords ? $"{h.Name} is out in these woods. Its master may let you hunt with them: ask him, on foot."
                            : $"Hunters from {h.Home?.Name} are working these woods. Ask one of them, on foot, and they may take you along.");
                Log.Info($"wildlife: the player told of {h.Name} at {toMe:F0} m");
            }
            switch (h.State)
            {
                case HuntState.Leave:
                    {
                        if (toMe > 300f && Hidden(lp, me, null)) { EndHunt(true); return; }
                        Vec2 away = lp - mp;
                        away = away.LengthSquared > 1f ? away.Normalized() : new Vec2(1f, 0f);
                        Walk(h, lp + away * 40f, 1.6f);
                        if (_t - h.StateSince > 240f) EndHunt(true);
                        return;
                    }
                case HuntState.Gather:
                    {
                        float d = (lp - h.Carcass.AsVec2).Length;
                        if (d > 3f) { Walk(h, h.Carcass.AsVec2, 2.5f); return; }
                        if (_t - h.StateSince < 4f) return;
                        if (_t - h.StateSince < 8f) { foreach (Agent a in h.Hunters) Stoop(a); return; }
                        h.State = HuntState.Seek;
                        h.StateSince = _t;
                        if (h.Joined) Share(h);
                        return;
                    }
                case HuntState.Drive:
                    {
                        // (Stalking, game is picked at up to 300 m and given up beyond 340: with 160 here a herd seen between
                        // 160 and 300 m was picked and dropped twice a second, the men standing: 14,522 "drive" lines for 466
                        // hunts in the retained runs of 11-07 to 11-12.)
                        bool stalk = BattleSettings.AliveHuntersStalk > 0;
                        if (stalk && h.ArrowLands >= 0f && h.ArrowAt != null && !h.ArrowAt.IsActive())
                        {
                            Taken(h, h.ArrowAim);   // (the arrow itself brought it down)
                            return;
                        }
                        if (h.Target == null || !h.Target.IsActive() || (h.Target.Position.AsVec2 - lp).Length > (stalk ? 340f : 160f) || _t - h.StateSince > (stalk ? StalkSeconds : 120f))
                        {
                            DriveOver(h, stalk ? 20f : 0f);
                            return;
                        }
                        Vec2 tp = h.Target.Position.AsVec2;
                        if (stalk) { StalkTick(h, lp, tp); return; }
                        foreach (Dogs.Dog dg in h.Hounds) Dogs.Chase(dg, h.Target);
                        // The nearest hunter with a clear line within 35 m takes the shot after a moment's aim.
                        Agent shooter = null;
                        float best = 35f;
                        foreach (Agent a in h.Hunters)
                        {
                            float d = (a.Position.AsVec2 - tp).Length;
                            if (d < best && Clear(a, h.Target)) { best = d; shooter = a; }
                        }
                        if (shooter == null)
                        {
                            h.AimSince = -1f;
                            foreach (Agent a in h.Hunters) Script(a, tp, 4.5f);
                            return;
                        }
                        if (h.AimSince < 0f || h.Shooter != shooter) { h.AimSince = _t; h.Shooter = shooter; }
                        var wp = new WorldPosition(Mission.Scene, shooter.Position);
                        shooter.SetScriptedPositionAndDirection(ref wp, (tp - shooter.Position.AsVec2).RotationInRadians, false, Agent.AIScriptedFrameFlags.NoAttack);
                        if (_t - h.AimSince < 1.6f) return;
                        Shot(h, shooter, h.Target);
                        return;
                    }
                default:
                    {
                        Group quarry = _t >= h.NextQuarry ? Quarry(lp) : null;
                        if (quarry != null)
                        {
                            h.Quarry = quarry;
                            h.Target = quarry.Members.OrderBy(a => (a.Position.AsVec2 - lp).LengthSquared).FirstOrDefault();
                            h.State = HuntState.Drive;
                            h.StateSince = _t;
                            h.Stalker = null;
                            h.Drives++;
                            h.LastGame = _t;
                            Log.Info($"wildlife: {h.Name} {(BattleSettings.AliveHuntersStalk > 0 ? "stalk" : "drive")} {quarry.Members.Count} {quarry.Kind.Name}");
                            return;
                        }
                        if (_t < h.NextWander) return;
                        h.NextWander = _t + 20f;
                        if (BattleSettings.HuntTalk && h.Joined)
                        {
                            // hunt_talk: a joined hunt leads the player towards the nearest game in reach (it is picked once within the drive's own range).
                            Group far = Quarry(lp, Party.HuntJoinRules.SearchRadius(true, false, false));
                            h.NextWander = _t + 10f;
                            if (far != null)
                            {
                                h.LastGame = _t;
                                Vec2 to = far.Centre - lp;
                                float len = to.Length;
                                Walk(h, len > 1f ? lp + to * (Math.Max(0f, Math.Min(len - 120f, 90f)) / len) : lp, 1.6f);
                                return;
                            }
                        }
                        // Through the woods, drifting towards the player's side so the hunt is met.
                        Vec2 toward = mp - lp;
                        toward = toward.LengthSquared > 1f ? toward.Normalized() : new Vec2(0f, 1f);
                        float a2 = (float)((_rng.NextDouble() - 0.5) * 2.2);
                        Vec2 dir = toward.TransformToParentUnitF(new Vec2(MathF.Sin(a2), MathF.Cos(a2)));
                        Walk(h, lp + dir * (80f + 60f * (float)_rng.NextDouble()), 1.5f);
                        return;
                    }
            }
        }

        /// <summary>The nearest wild game within 300 m of the hunt (not a village's beasts, not wolves).</summary>
        private Group Quarry(Vec2 at, float within = -1f)
        {
            Group best = null;
            // alive_hunters_range (without the stalk): game is picked only inside the drive's own 160 m. In 0.1 a herd 160-300 m off
            // was picked and dropped every half second, the men standing still, a log line each time (the user's playtest of 11-12:
            // Derthert's hunt "drive 2 deer" 220 times in 3 min 54 s). The stalk keeps 300 (it lets go beyond 340).
            float bd = within > 0f ? within : BattleSettings.AliveHuntersStalk <= 0 && BattleSettings.AliveHuntersRange ? 150f : 300f;
            foreach (Group g in _groups)
            {
                if (g.Kind.Domestic || g.Kind.Predator || g.Members.Count == 0) continue;
                if (g.Kind.Id != "deer" && g.Kind.Id != "boar" && g.Kind.Id != "hare") continue;
                float d = (g.Centre - at).Length;
                if (d < bd) { bd = d; best = g; }
            }
            return best;
        }

        /// <summary>A drive or stalk that came to nothing: back to looking, the stalker up again; no new game picked for
        /// <paramref name="rest"/> seconds (a herd that ran is not walked after at once).</summary>
        private void DriveOver(HuntParty h, float rest)
        {
            Rise(h);
            h.Target = null;
            h.Quarry = null;
            h.AimSince = -1f;
            h.ArrowLands = -1f;
            h.ArrowAt = null;
            h.State = HuntState.Seek;
            h.StateSince = _t;
            h.NextQuarry = _t + rest;
            foreach (Dogs.Dog dg in h.Hounds) Dogs.Chase(dg, null);
        }

        private static void Rise(HuntParty h)
        {
            Agent st = h.Stalker;
            h.Stalker = null;
            try { if (st != null && st.IsActive() && st.CrouchMode) st.SetCrouchMode(false); } catch (Exception) { }
        }

        /// <summary>alive_hunters_stalk: the hunt goes in quietly, twice a second. The party walks to a line beyond the game's
        /// sight and hearing (a deer: 95 m) and waits there with the hounds at heel; one man goes on alone, low (game sees a
        /// crouching man at half its sight and hears him at a quarter of its hearing: WildlifeLogic.Detect), to a shot just
        /// outside that (a deer: 46 m) with a clear line; there he stands still, aims and shoots. Game that runs first is let
        /// go. Before, all ran at the game with the hounds ahead: a deer hears a running man at 65 m and runs at 10 m/s from
        /// men doing 4.5 (466 hunts in the retained runs of 11-07 to 11-12 took 15 beasts).</summary>
        private void StalkTick(HuntParty h, Vec2 lp, Vec2 tp)
        {
            Species k = h.Quarry?.Kind;
            float low = k != null ? Math.Max(k.Sight * 0.5f, k.Hearing * 0.25f) : 40f;
            float shot = Math.Min(StalkShotMax, low + 6f);
            float hold = (k != null ? Math.Max(k.Sight, k.Hearing * 1.2f) : 80f) + StalkHoldBeyond;
            // An arrow in the air (level 2): the beast falls as it lands.
            if (h.ArrowLands >= 0f)
            {
                if (_t < h.ArrowLands) return;
                h.ArrowLands = -1f;
                Agent hit = h.ArrowAt;
                h.ArrowAt = null;
                if (hit != null && hit.IsActive() && h.Shooter != null && h.Shooter.IsActive()) Shot(h, h.Shooter, hit);
                else DriveOver(h, 20f);
                return;
            }
            // The game is up and running: let it go.
            if (h.Quarry != null && h.Quarry.State == State.Flee && (h.Stalker == null || (h.Stalker.Position.AsVec2 - tp).Length > shot))
            {
                h.Flushed++;
                Log.Info($"wildlife: {h.Name}: the {k?.Name ?? "game"} ran before the shot ({(lp - tp).Length:F0} m off)");
                DriveOver(h, 30f);
                return;
            }
            if (h.Stalker == null || !h.Stalker.IsActive() || !h.Hunters.Contains(h.Stalker))
                h.Stalker = h.Hunters.Where(a => a != h.Leader).OrderBy(a => (a.Position.AsVec2 - tp).LengthSquared).FirstOrDefault() ?? h.Leader;
            Agent st = h.Stalker;
            Vec2 back = lp - tp;
            back = back.LengthSquared > 1f ? back.Normalized() : new Vec2(1f, 0f);
            Vec2 line = tp + back * hold;
            // The others come up to the line at a walk and wait there, the hounds with the leader.
            int i = 0;
            foreach (Agent a in h.Hunters)
            {
                if (a == st && h.Hunters.Count > 1) continue;
                if (a == st) break;   // (a man alone is his own stalker)
                Vec2 off = i == 0 ? Vec2.Zero : back.LeftVec() * (3f * i);
                i++;
                if ((a.Position.AsVec2 - tp).Length > hold + 4f) Script(a, line + off, 1.5f);
                else Script(a, a.Position.AsVec2, 1.5f);
            }
            float sd = (st.Position.AsVec2 - tp).Length;
            if (sd > hold + 8f)
            {
                Script(st, line + back.LeftVec() * -3f, 1.5f);
                h.AimSince = -1f;
                return;
            }
            bool clear = Clear(st, h.Target);
            if (sd > shot || !clear)
            {
                Vec2 mine = st.Position.AsVec2 - tp;
                mine = mine.LengthSquared > 1f ? mine.Normalized() : back;
                float to = sd > shot ? shot - 2f : Math.Max(6f, sd - 6f);   // (no line from here: nearer, still low)
                Vec3 at = OnNavmesh(tp + mine * to);
                if (!at.IsValid) at = OnNavmesh(tp);
                if (at.IsValid)
                {
                    try { if (!st.CrouchMode) st.SetCrouchMode(true); } catch (Exception) { }
                    st.SetMaximumSpeedLimit(1.3f, false);
                    var go = new WorldPosition(Mission.Scene, at);
                    st.SetScriptedPosition(ref go, false, Agent.AIScriptedFrameFlags.NoAttack | Agent.AIScriptedFrameFlags.Crouch);
                }
                h.AimSince = -1f;
                return;
            }
            // In range with a clear line: still, aimed, loosed.
            if (h.AimSince < 0f || h.Shooter != st) { h.AimSince = _t; h.Shooter = st; }
            var here = new WorldPosition(Mission.Scene, st.Position);
            st.SetScriptedPositionAndDirection(ref here, (tp - st.Position.AsVec2).RotationInRadians, false, Agent.AIScriptedFrameFlags.NoAttack | Agent.AIScriptedFrameFlags.Crouch);
            if (_t - h.AimSince < 1.6f) return;
            Rise(h);
            h.Stalker = st;   // (he is still the hunt's shooter until the beast is down)
            if (BattleSettings.AliveHuntersStalk >= 2 && Loose(st, h.Target, out float flight))
            {
                h.ArrowAt = h.Target;
                h.ArrowAim = h.Target.Position;
                h.ArrowLands = _t + flight;
                return;
            }
            Shot(h, st, h.Target);
        }

        /// <summary>alive_hunters_stalk=2: the shot is seen. A native arrow flies from the hunter at the beast (AddCustomMissile:
        /// an arrow's own few points, no bow's); the beast falls when it lands (<see cref="Shot"/>), hit or not.</summary>
        private bool Loose(Agent shooter, Agent beast, out float flight)
        {
            flight = 0f;
            try
            {
                ItemObject arrows = MBObjectManager.Instance.GetObject<ItemObject>("default_arrows");
                if (arrows == null) return false;
                var arrow = new MissionWeapon(arrows, null, null);
                arrow.Amount = 1;
                Vec3 from = shooter.GetEyeGlobalPosition();
                Vec3 aim = beast.Position + new Vec3(0f, 0f, 0.7f);
                float dist = (aim - from).Length;
                const float speed = 60f;
                flight = dist / speed;
                aim.z += 0.5f * 9.8f * flight * flight;   // the drop over the flight
                Vec3 dir = (aim - from).NormalizedCopy();
                from += dir * 0.8f;
                Mat3 orient = Mat3.CreateMat3WithForward(dir);
                Mission.AddCustomMissile(shooter, arrow, from, dir, orient, speed, speed, false, null);
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"wildlife: the hunters' arrow could not be loosed: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        private bool Clear(Agent hunter, Agent beast)
        {
            try { return Mission.Scene.CheckPointCanSeePoint(hunter.Position + new Vec3(0f, 0f, 1.5f), beast.Position + new Vec3(0f, 0f, 0.6f), null); }
            catch (Exception) { return true; }
        }

        /// <summary>The hunter's shot: the beast falls (a blow from him: the game's own death; no arrow flies).</summary>
        private void Shot(HuntParty h, Agent shooter, Agent beast)
        {
            try
            {
                var blow = new Blow(shooter.Index);
                blow.DamageType = DamageTypes.Pierce;
                blow.BoneIndex = beast.Monster.HeadLookDirectionBoneIndex;
                blow.GlobalPosition = beast.Position + new Vec3(0f, 0f, 0.6f);
                blow.BaseMagnitude = beast.Health + 50f;
                blow.WeaponRecord.FillAsMeleeBlow(null, null, -1, -1);
                Vec3 dir = (beast.Position - shooter.Position).NormalizedCopy();
                blow.SwingDirection = dir;
                blow.Direction = dir;
                blow.InflictedDamage = (int)(beast.Health + 50f);
                blow.DamageCalculated = true;
                Vec3 fell = beast.Position;
                beast.Die(blow);
                Taken(h, fell);
            }
            catch (Exception e)
            {
                Log.Info($"wildlife: the hunters' shot failed: {e.GetType().Name}: {e.Message}");
                h.State = HuntState.Seek;
            }
        }

        /// <summary>A beast is down to the hunt at <paramref name="fell"/>: counted, the men go to it.</summary>
        private void Taken(HuntParty h, Vec3 fell)
        {
            Rise(h);
            h.Carcass = fell;
            h.Kills++;
            HuntKills++;
            h.State = HuntState.Gather;
            h.StateSince = _t;
            h.Target = null;
            h.AimSince = -1f;
            h.ArrowLands = -1f;
            h.ArrowAt = null;
            foreach (Dogs.Dog dg in h.Hounds) Dogs.Chase(dg, null);
            LastHunt = $"{h.Name} take a {h.Quarry?.Kind.Name ?? "beast"}";
            Log.Info("wildlife: " + LastHunt);
        }

        private void Walk(HuntParty h, Vec2 to, float speed)
        {
            int i = 0;
            foreach (Agent a in h.Hunters)
            {
                Vec2 off = i == 0 ? Vec2.Zero : new Vec2((i % 2 == 0 ? 1 : -1) * 3f * ((i + 1) / 2), -2.5f * ((i + 1) / 2));
                i++;
                Vec3 at = OnNavmesh(to + off);
                if (!at.IsValid) continue;
                a.SetMaximumSpeedLimit(speed, false);
                var wp = new WorldPosition(Mission.Scene, at);
                a.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NoAttack);
            }
        }

        private static void Stoop(Agent a)
        {
            try { a.SetActionChannel(1, ActHunterStoop, true); } catch (Exception) { }
        }

        private void EndHunt(bool fade)
        {
            HuntParty h = _hunt;
            _hunt = null;
            if (h == null) return;
            if (!fade) return;
            foreach (Agent a in h.Hunters.Where(a => a.IsActive()).ToList())
            {
                try { a.FadeOut(true, true); } catch (Exception) { }
            }
            foreach (Dogs.Dog d in h.Hounds)
            {
                try { if (d.Agent.IsActive()) d.Agent.FadeOut(true, true); } catch (Exception) { }
            }
        }

        // ---------------------------------------------------------------- joining

        /// <summary>The player hunts with this party (the master's word, or the village hunters').</summary>
        public bool AskToJoin(HuntParty h, out string answer)
        {
            answer = "";
            if (h == null) return false;
            if (h.Joined) { answer = "You're with us already."; return true; }
            bool ok = true;
            if (h.Lords)
            {
                Hero lord = h.Reserve?.Owner?.Leader;
                float rel = lord != null ? lord.GetRelationWithPlayer() : 0f;
                ok = lord == null || lord == Hero.MainHero || rel >= 10f || rel >= -5f && Clan.PlayerClan.Tier >= 2;
                answer = ok ? $"Ride with us, then. {lord?.Name?.ToString() ?? "My lord"}'s game is yours today, under my eye."
                            : $"This is {lord?.Name?.ToString() ?? "my lord"}'s chase, not a common wood. Hunt here and you'll answer for it.";
            }
            else answer = "Come along, if you can keep quiet. There's meat enough for one more.";
            if (!ok) return false;
            h.Joined = true;
            HuntsJoined++;
            Log.Info($"wildlife: the player joins {h.Name}");
            return true;
        }

        /// <summary>hunt_talk: the hunter's answer, without joining (the talk joins on the player's word).</summary>
        public Party.HuntJoinRules.Line Answer(HuntParty h, out string text)
        {
            bool permitted = true;
            string lordName = null;
            if (h.Lords)
            {
                Hero lord = h.Reserve?.Owner?.Leader;
                float rel = lord != null ? lord.GetRelationWithPlayer() : 0f;
                permitted = lord == null || lord == Hero.MainHero || rel >= 10f || rel >= -5f && Clan.PlayerClan.Tier >= 2;
                lordName = lord?.Name?.ToString() ?? "my lord";
            }
            Party.HuntJoinRules.Line line = Party.HuntJoinRules.Answer(h.Joined, permitted, h.Kills);
            switch (line)
            {
                case Party.HuntJoinRules.Line.Already: text = "You're with us already. Keep up."; break;
                case Party.HuntJoinRules.Line.Refused: text = $"This is {lordName}'s chase, not a common wood. Hunt here and you'll answer for it."; break;
                case Party.HuntJoinRules.Line.Late:
                    text = (h.Lords ? $"{lordName}'s game is yours today, under my eye. " : "") + "You're late, but there's a beast down. Help carry it and you'll have your share.";
                    break;
                default:
                    text = h.Lords ? $"Ride with us, then. {lordName}'s game is yours today, under my eye." : "Come along, if you can keep quiet. There's meat enough for one more.";
                    break;
            }
            return line;
        }

        /// <summary>hunt_talk: the player rides with the hunt (late: the share of the beast already down, for the carrying).</summary>
        public void Join(HuntParty h, bool late)
        {
            if (h == null || h.Joined) return;
            h.Joined = true;
            h.LastGame = _t;
            HuntsJoined++;
            Log.Info($"wildlife: the player joins {h.Name} by talk ({(late ? $"late, {h.Kills} down: a share" : "before a kill")})");
            if (late) Share(h);
        }

        /// <summary>The kill is under a joined hunt's leave: in its lord's forest within 200 m of its master.</summary>
        private bool Permitted(Vec3 at, Reserves.Reserve r)
        {
            HuntParty h = _hunt;
            return h != null && h.Joined && h.Lords && h.Reserve != null && r != null && h.Reserve.Seat == r.Seat && h.Leader != null && h.Leader.IsActive() && (h.Leader.Position - at).Length < 200f;
        }

        private void Share(HuntParty h)
        {
            MobileParty.MainParty.ItemRoster.AddToCounts(DefaultItems.Meat, 2);
            Say($"The {(h.Lords ? "huntsmen" : "hunters")} give you your share: 2 meat.");
        }

        private void Farewell(HuntParty h)
        {
            Hero lord = h.Lords ? h.Reserve?.Owner?.Leader : null;
            if (lord != null && lord != Hero.MainHero && lord.IsAlive) ChangeRelationAction.ApplyPlayerRelation(lord, 1, false, true);
            Hero.MainHero.AddSkillXp(DefaultSkills.Scouting, 40f);
            Say(lord != null ? $"The hunt goes home. {lord.Name} will hear you rode well." : "The hunters go home, and you know these woods better for it.");
        }

        /// <summary>"[F] Ask to join the hunt" at one of the hunters.</summary>
        private sealed class JoinHuntHandler : IInteractionHandler
        {
            public string Id => "join_hunt";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=!}Ask to join the hunt");
                WildlifeLogic w = Instance;
                HuntParty h = w?._hunt;
                return BattleSettings.AskHunt && h != null && !h.Joined && h.State != HuntState.Leave && target is Agent a && h.Hunters.Contains(a) && a.IsActive();
            }

            public bool Interact(Agent player, IFocusable target)
            {
                WildlifeLogic w = Instance;
                HuntParty h = w?._hunt;
                if (h == null) return false;
                if (BattleSettings.HuntTalk && target is Agent hunter && Conversation.OpenWorldConversations.Instance != null)
                    return Conversation.OpenWorldConversations.Instance.StartTalk(hunter);   // (hunt_talk: his answer is the talk's first line)
                bool ok = w.AskToJoin(h, out string answer);
                InformationManager.ShowInquiry(new InquiryData(h.Lords ? "The master of the hunt" : "The hunters", answer, true, false, ok ? "Join the hunt" : "Leave", "", null, null));
                return true;
            }
        }
    }
}
