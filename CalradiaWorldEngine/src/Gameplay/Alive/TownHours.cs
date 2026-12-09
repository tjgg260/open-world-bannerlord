using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Baggage;
using CalradiaWorldEngine.Gameplay.Compat;
using CalradiaWorldEngine.Gameplay.Routines;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The town's day by the hour (tools/handoff/towns-people.md): small scenes a visited settlement plays at its hours, each its own switch.
    /// This is their scaffold: a half-second tick, the cast (spawned from homes out of the player's sight, faded the same way), and the
    /// shared checks. The scenes: <see cref="BreadQueue"/>, <see cref="WellWashDay"/>, <see cref="Lamplighter"/>, <see cref="MarketCarts"/>; the evening
    /// service is HolyDayLife's, the packed-up stalls MarketLook's.
    /// </summary>
    public abstract class HourScene : MissionLogic
    {
        protected float T;
        private float _timer;
        protected readonly List<Agent> Cast = new List<Agent>();

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        protected virtual float Period => 0.5f;

        protected abstract void Update();

        protected virtual void Ended() { }

        public override void OnMissionTick(float dt)
        {
            T += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = Period;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: {GetType().Name} {e.GetType().Name}: {e.Message}"); _timer = 10f; }
        }

        protected override void OnEndMission()
        {
            foreach (Agent a in Cast) { try { if (a.IsActive()) a.FadeOut(true, true); } catch (Exception) { } }
            Cast.Clear();
            try { Ended(); } catch (Exception) { }
            base.OnEndMission();
        }

        protected Agent Add(Agent a)
        {
            if (a != null) Cast.Add(a);
            return a;
        }

        /// <summary>Whether the player is within metres of the settlement's spots (its extent).</summary>
        internal static bool Near(Agent me, Settlement s, List<Spot> spots, float metres)
        {
            var (centre, reach) = AliveSpots.Of(s.StringId, spots);
            return (centre - me.Position.AsVec2).Length - reach <= metres;
        }

        internal static Vec2 Centre(Settlement s, List<Spot> spots) => AliveSpots.Of(s.StringId, spots).Centre;

        /// <summary>A spot out of the player's sight, 15-170 m from a place (the i-th nearest, so a cast does not spawn on one spot).</summary>
        internal static Spot Home(List<Spot> spots, Vec3 near, int i) =>
            spots.Where(x => AlivePeople.Hidden(x.At) && (x.At - near).Length > 15f && (x.At - near).Length < 170f).OrderBy(x => (x.At - near).LengthSquared).Skip(i).FirstOrDefault();

        /// <summary>Walks a person off to a place out of sight, to fade there (<see cref="Fade"/>).</summary>
        internal void Leave(Agent a, List<Spot> spots)
        {
            a.SetActionChannel(0, ActionIndexCache.act_none, true);
            Vec3 to = TownLife.HiddenSpot(spots, a.Position);
            if (to.IsValid) TownLife.GoTo(Mission, a, to, 1.3f);
            else a.FadeOut(true, true);
        }

        /// <summary>Fades those of the list who have reached a hidden place; drops the inactive. True while any is left.</summary>
        protected static bool Fade(List<Agent> leavers)
        {
            foreach (Agent a in leavers.ToList())
            {
                if (!a.IsActive()) { leavers.Remove(a); continue; }
                if (AlivePeople.Hidden(a.Position)) { a.FadeOut(false, true); leavers.Remove(a); }
            }
            return leavers.Count > 0;
        }

        protected static int Stable(string id)
        {
            int h = 17;
            foreach (char c in id) h = h * 31 + c;
            return h & 0x7fffffff;
        }
    }

    /// <summary>
    /// The bread queue at dawn (battle_settings bread_queue): from half past five to half past seven a queue forms at the visited town's baker's
    /// stall -- up to five townsfolk standing in a line out from it, facing it -- and every quarter minute the one at the front is served and
    /// walks off, the rest shuffle up and another joins the end. Gone by half past seven. Once a day.
    /// With Bannerlord Living Economy loaded (compat_living_economy) a town whose food stocks it counts short (severity from a third of the
    /// target missing) has the queue all day, half past five to half past five: five to ten long as the shelves empty, the baker slower to
    /// serve, and at the last loaf the front is turned away. The line is made of the same extras as the dawn queue's, so each one takes a place
    /// from the town's strollers (SettlementPeople's crowd budget): a dearth does not add people to the square, it puts them in the line.
    /// </summary>
    public class BreadQueue : HourScene
    {
        public static BreadQueue Instance => Mission.Current?.GetMissionBehavior<BreadQueue>();
        public static bool Enabled => BattleSettings.BreadQueue;
        public static bool TestNow;
        public const int Length = 5;

        private Settlement _s;
        private Vec3 _front;
        private Vec2 _dir;
        private List<Spot> _spots;
        private readonly List<Agent> _line = new List<Agent>(), _leavers = new List<Agent>();
        private float _shift, _join;
        private int _lastDay = -1;
        private string _lastTown = "";
        private bool _dearth, _outCalled;     // compat_living_economy: the food dearth is on; the baker's last call is made
        private float _severity, _dearthAt;   // the town's worst food shortfall (0..1), read again every five seconds

        /// <summary>The line's length now: the dawn queue's five, up to ten in a dearth.</summary>
        public int LineLength => LivingEconomyRules.QueueLength(_severity, _dearth);
        public bool Dearth => _dearth;

        /// <summary>compat_living_economy: whether the town's food dearth is on (hysteresis: starts at a third, ends under a quarter).</summary>
        private bool DearthOf(Settlement town)
        {
            if (!LivingEconomyBridge.Active || !LivingEconomyBridge.TryFoodSeverity(town, out float sev)) { _severity = 0f; return false; }
            _severity = sev;
            return LivingEconomyRules.Dearth(sev, _dearth);
        }

        public int Served { get; private set; }
        public int Queued => _line.Count(a => a.IsActive());
        public string State => _s == null ? "none" : "queueing";

        protected override void Update()
        {
            Agent me = Mission.MainAgent;
            Settlement s = TownLife.Inside;
            if (_s != null) { Run(me, s); return; }
            if (!Enabled || me == null || s == null || !s.IsTown || Context.OpenWorldCampaignContext.InPlayerFight || s.IsUnderSiege || TownLife.CrowdFull) return;
            float h = WorkCalendar.Hour;
            bool dearth = DearthOf(s);
            if (!TestNow && !(h >= 5.5f && h < 7.5f) && !(dearth && h >= 5.5f && h < LivingEconomyRules.DearthCloseHour)) return;
            int day = (int)CampaignTime.Now.ToDays;
            if (_lastDay == day && _lastTown == s.StringId && !TestNow) return;
            List<Spot> spots = TownLife.SpotsOf(Mission, s);
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (spots == null || loader == null || !loader.StreamComplete(s.StringId) || !Near(me, s, spots, 250f)) return;
            _lastDay = day;
            _lastTown = s.StringId;
            Vec2 c = Centre(s, spots);
            List<Vec3> bakers = loader.PropPositions(s.StringId, n => n.Contains("merchantbakery"));
            if (bakers == null || bakers.Count == 0) return;
            _front = bakers.OrderBy(p => (p.AsVec2 - c).LengthSquared).First();
            // The line runs out from the stall towards the nearest street spot.
            Spot street = spots.Where(x => (x.At - _front).Length > 6f && (x.At - _front).Length < 30f).OrderBy(x => (x.At - _front).LengthSquared).FirstOrDefault();
            _dir = street != null ? (street.At - _front).AsVec2.Normalized() : new Vec2(1f, 0f);
            _s = s;
            _spots = spots;
            _shift = T + 15f;
            _join = T;
            _dearth = dearth;
            _outCalled = false;
            _dearthAt = T;
            Log.Info($"alive: the bread queue forms at {s.Name}'s baker, {(_front - me.Position).Length:F0} m from the player" +
                     (dearth ? $" (a dearth: food short by {_severity:P0}, {LineLength} in the line)" : ""));
        }

        private Vec3 Slot(int i) => _front + (_dir * (1.7f + 1.1f * i)).ToVec3();

        private void Run(Agent me, Settlement s)
        {
            _line.RemoveAll(a => !a.IsActive());
            Fade(_leavers);
            if (T >= _dearthAt + 5f) { _dearthAt = T; _dearth = DearthOf(_s); }   // (the dearth can begin or end while the line stands)
            bool closing = !TestNow && WorkCalendar.Hour >= LivingEconomyRules.CloseHour(_dearth) || s != _s || me == null || Context.OpenWorldCampaignContext.InPlayerFight;
            if (closing)
            {
                foreach (Agent a in _line.ToList()) { Leave(a, _spots); _leavers.Add(a); _line.Remove(a); }
                if (_leavers.Count == 0) { _s = null; _dearth = false; Cast.Clear(); }
                return;
            }
            if (_line.Count < LineLength && T >= _join)
            {
                Spot home = Home(_spots, _front, _line.Count);
                Agent a = home == null ? null : Add(AlivePeople.Spawn(Mission, _s, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, home.At), (_front - home.At).AsVec2));
                if (a != null) { _line.Add(a); TownLife.GoTo(Mission, a, Slot(_line.Count - 1), 1.3f); }
                _join = T + 9f;
            }
            for (int i = 0; i < _line.Count; i++)
                if ((_line[i].Position.AsVec2 - Slot(i).AsVec2).Length < 1.0f) { _line[i].DisableScriptedMovement(); TownLife.Face(_line[i], i == 0 ? _front : _line[i - 1].Position); }
            if (_line.Count > 0 && T >= _shift && (_line[0].Position.AsVec2 - Slot(0).AsVec2).Length < 1.5f)
            {
                Agent served = _line[0];
                _line.RemoveAt(0);
                Leave(served, _spots);
                _leavers.Add(served);
                bool out_ = _dearth && LivingEconomyRules.BakerOut(_severity);
                if (out_)
                {
                    // the last loaf is gone: the front is turned away, and the baker says so once a queue
                    if (!_outCalled)
                    {
                        _outCalled = true;
                        InformationManager.DisplayMessage(new InformationMessage($"The baker calls: \"No more bread today, friends. Go home.\""));
                    }
                }
                else Served++;
                for (int i = 0; i < _line.Count; i++) TownLife.GoTo(Mission, _line[i], Slot(i), 1.0f);
                _shift = T + LivingEconomyRules.ServiceGap(_severity, _dearth, TownLife.Rng.Next(10) / 10f);
            }
        }
    }

    /// <summary>
    /// Wash day at the well (battle_settings well_wash_day): one morning in seven (a day of the week of the settlement's own, from eight
    /// to eleven, dry) four of the settlement's women and men come to its well from their homes, stand round it, talking, for a minute and
    /// a half, and go home. The well is a well or fountain prop of the settlement's scene.
    /// </summary>
    public class WellWashDay : HourScene
    {
        public static WellWashDay Instance => Mission.Current?.GetMissionBehavior<WellWashDay>();
        public static bool Enabled => BattleSettings.WellWashDay;
        public static bool TestNow;

        private Settlement _s;
        private Vec3 _well;
        private List<Spot> _spots;
        private readonly List<Agent> _folk = new List<Agent>(), _leavers = new List<Agent>();
        private float _since, _turn;
        private string _state = "gathering";
        private int _lastDay = -1;
        private string _lastTown = "";

        public int Held { get; private set; }
        public string State => _s == null ? "none" : _state;
        public int Here => _folk.Count(a => a.IsActive());

        public static bool WashDay(Settlement s) => s != null && Stable(s.StringId) % 7 == (CampaignTime.Now.GetDayOfWeek + 3) % 7;

        protected override void Update()
        {
            Agent me = Mission.MainAgent;
            Settlement s = TownLife.Inside;
            if (_s != null) { Run(me, s); return; }
            if (!Enabled || me == null || s == null || !(s.IsTown || s.IsVillage) || Context.OpenWorldCampaignContext.InPlayerFight || s.IsUnderSiege || TownLife.CrowdFull) return;
            float h = WorkCalendar.Hour;
            if (!TestNow && (!(h >= 8f && h < 11f) || !WashDay(s) || TownLife.Raining(s))) return;
            int day = (int)CampaignTime.Now.ToDays;
            if (_lastDay == day && _lastTown == s.StringId && !TestNow) return;
            List<Spot> spots = TownLife.SpotsOf(Mission, s);
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (spots == null || loader == null || !loader.StreamComplete(s.StringId) || !Near(me, s, spots, 250f)) return;
            _lastDay = day;
            _lastTown = s.StringId;
            Vec2 c = Centre(s, spots);
            List<Vec3> wells = loader.PropPositions(s.StringId, n => (n.Contains("waterwell") || n.EndsWith("_well") || n.Contains("quad_well")) && !n.Contains("inkwell"));
            if (wells == null || wells.Count == 0) return;
            _well = wells.OrderBy(p => (p.AsVec2 - c).LengthSquared).First();
            _spots = spots;
            for (int i = 0; i < 4; i++)
            {
                Spot home = Home(spots, _well, i);
                if (home == null) continue;
                Agent a = Add(AlivePeople.Spawn(Mission, s, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, home.At), (_well - home.At).AsVec2));
                if (a == null) continue;
                _folk.Add(a);
                TownLife.GoTo(Mission, a, _well + (Vec2.FromRotation(i * 1.57f + 0.4f) * 2.0f).ToVec3(), 1.3f);
            }
            if (_folk.Count < 2) { foreach (Agent a in _folk) a.FadeOut(true, true); _folk.Clear(); return; }
            _s = s;
            _state = "gathering";
            _since = T;
            Log.Info($"alive: wash day at {s.Name}'s well: {_folk.Count} gathering, {(_well - me.Position).Length:F0} m from the player");
        }

        private void Run(Agent me, Settlement s)
        {
            _folk.RemoveAll(a => !a.IsActive());
            Fade(_leavers);
            if (_state != "leaving" && (s != _s || me == null || Context.OpenWorldCampaignContext.InPlayerFight || _folk.Count == 0 || !TestNow && TownLife.Raining(_s) || _state == "talking" && T - _since > 90f || T - _since > 160f))
            {
                _state = "leaving";
                foreach (Agent a in _folk.ToList()) { Leave(a, _spots); _leavers.Add(a); _folk.Remove(a); }
            }
            switch (_state)
            {
                case "gathering":
                    if (_folk.Count(a => (a.Position.AsVec2 - _well.AsVec2).Length < 3.2f) >= Math.Max(2, _folk.Count - 1) || T - _since > 45f)
                    {
                        _state = "talking";
                        _since = T;
                        _turn = T;
                        Held++;
                        foreach (Agent a in _folk) a.DisableScriptedMovement();
                    }
                    break;
                case "talking":
                    // They turn to one another in pairs, now and then to the well.
                    if (T - _turn > 8f)
                    {
                        _turn = T;
                        for (int i = 0; i < _folk.Count; i++) TownLife.Face(_folk[i], i % 2 == 0 && i + 1 < _folk.Count ? _folk[i + 1].Position : i % 2 == 1 ? _folk[i - 1].Position : _well);
                    }
                    break;
                case "leaving":
                    if (_leavers.Count == 0) { _s = null; _folk.Clear(); Cast.Clear(); Log.Info("alive: wash day at the well is over"); }
                    break;
            }
        }
    }

    /// <summary>
    /// The lamplighter (battle_settings lamplighter): when dusk comes to the visited town (the clock's dark, as the guards' torches) one man
    /// with a lit torch walks a round of its streets -- six stops, a few seconds at each -- and goes home; when dawn comes he goes the round
    /// again with his torch out, putting the lamps out. The town's torches themselves follow the sun (TownLights).
    /// </summary>
    public class Lamplighter : HourScene
    {
        public static Lamplighter Instance => Mission.Current?.GetMissionBehavior<Lamplighter>();
        public static bool Enabled => BattleSettings.Lamplighter;
        /// <summary>Tests: a round begins at once (true: lighting; false: putting out).</summary>
        public static bool? TestNow;

        private Settlement _s;
        private Agent _man;
        private List<Spot> _spots;
        private readonly List<Vec3> _route = new List<Vec3>();
        private int _leg;
        private float _since, _pause;
        private bool _lighting, _wasDark, _darkKnown, _done;
        private string _town = "";

        public int Rounds { get; private set; }
        public string State => _s == null ? "none" : _lighting ? "lighting" : "putting out";

        protected override void Update()
        {
            Agent me = Mission.MainAgent;
            Settlement s = TownLife.Inside;
            if (_s != null) { Run(me, s); return; }
            if (!Enabled || me == null || s == null || !s.IsTown || !RoutineClock.Known || Context.OpenWorldCampaignContext.InPlayerFight || s.IsUnderSiege || TownLife.CrowdFull) return;
            bool dark = RoutineClock.Dark;
            if (_town != s.StringId || !_darkKnown) { _town = s.StringId; _wasDark = dark; _darkKnown = true; }
            bool? start = TestNow ?? (dark != _wasDark ? dark : (bool?)null);
            _wasDark = dark;
            if (start == null) return;
            TestNow = null;
            List<Spot> spots = TownLife.SpotsOf(Mission, s);
            if (spots == null || !Near(me, s, spots, 200f)) return;
            Vec2 c = Centre(s, spots);
            Spot first = spots.Where(x => (x.At.AsVec2 - c).Length < 120f).OrderBy(_ => TownLife.Rng.Next()).FirstOrDefault();
            if (first == null) return;
            _route.Clear();
            _route.Add(first.At);
            for (int i = 0; i < 5; i++)
            {
                Vec3 from = _route[_route.Count - 1];
                Spot next = spots.Where(x => (x.At.AsVec2 - c).Length < 130f && (x.At - from).Length > 12f && (x.At - from).Length < 45f && _route.All(r => (r - x.At).Length > 10f))
                    .OrderBy(_ => TownLife.Rng.Next()).FirstOrDefault();
                if (next == null) break;
                _route.Add(next.At);
            }
            Spot home = Home(spots, _route[0], 0);
            if (home == null) return;
            _man = Add(AlivePeople.Spawn(Mission, s, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, home.At), (_route[0] - home.At).AsVec2, true));
            if (_man == null) return;
            _lighting = start.Value;
            if (_lighting) try { Night.Torches.Instance?.Light(_man); } catch (Exception) { }
            _s = s;
            _spots = spots;
            _leg = 0;
            _done = false;
            _since = T;
            _pause = 0f;
            TownLife.GoTo(Mission, _man, _route[0], 1.3f);
            Rounds++;
            Log.Info($"alive: the lamplighter of {s.Name} begins his round ({(_lighting ? "lighting" : "putting out")}, {_route.Count} stops)");
        }

        private void Run(Agent me, Settlement s)
        {
            if (_man == null || !_man.IsActive()) { _s = null; Cast.Clear(); return; }
            if (_done)
            {
                if (AlivePeople.Hidden(_man.Position) || T - _since > 90f) { try { Night.Torches.Instance?.Douse(_man); } catch (Exception) { } _man.FadeOut(false, true); _s = null; Cast.Clear(); }
                return;
            }
            if (s != _s || me == null) { Finish(); return; }
            Vec3 at = _route[_leg];
            bool there = (_man.Position.AsVec2 - at.AsVec2).Length < 2.5f;
            if (there && _pause <= 0f) { _pause = T + 5f; _man.DisableScriptedMovement(); }
            else if (_pause > 0f && T >= _pause)
            {
                _pause = 0f;
                if (++_leg >= _route.Count) { Finish(); return; }
                _since = T;
                TownLife.GoTo(Mission, _man, _route[_leg], 1.3f);
            }
            else if (!there && T - _since > 45f)
            {
                if (++_leg >= _route.Count) { Finish(); return; }
                _since = T;
                TownLife.GoTo(Mission, _man, _route[_leg], 1.3f);
            }
        }

        private void Finish()
        {
            _done = true;
            _since = T;
            Leave(_man, _spots);
        }
    }

    /// <summary>
    /// A market day draws villagers with carts (battle_settings market_carts): on the visited town's market day, from six to ten, two men
    /// come in from outside the town hauling hand-carts (CartRig, as the baggage train's wagons), stand at its stalls for a minute and a half
    /// "selling", and haul them back out. Once a market day. (The villagers' parties that come to the gates on the map are MarketSteer's.)
    /// </summary>
    public class MarketCarts : HourScene
    {
        public static MarketCarts Instance => Mission.Current?.GetMissionBehavior<MarketCarts>();
        public static bool Enabled => BattleSettings.MarketCarts;
        public static bool TestNow;

        private sealed class Haul
        {
            public Agent Man;
            public CartRig Cart;
            public Vec3 Stall;
            public string State = "in";   // in, selling, out
            public float Since;
            public float Due = 80f;         // market_carts_steady: the walk in's time-out, from the distance
            public Vec2 Heading, Last;      // market_carts_steady: the cart's smoothed heading, the man's last place
        }

        /// <summary>market_carts_steady (the NPC audit's item 45): the cart placed every frame, trailing on a smoothed heading through
        /// turns (it was placed five times a second, 3 m behind the man along his look, and swung 6 m round him when he turned).</summary>
        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);
            if (!BattleSettings.MarketCartsSteady || _hauls.Count == 0) return;
            try
            {
                foreach (Haul h in _hauls)
                {
                    if (h.Man == null || !h.Man.IsActive() || h.Cart == null) continue;
                    Vec2 at = h.Man.Position.AsVec2, d = at - h.Last;
                    if (!h.Heading.IsNonZero()) { Vec3 look = h.Man.LookDirection; h.Heading = new Vec2(look.x, look.y); if (h.Heading.IsNonZero()) h.Heading = h.Heading.Normalized(); }
                    if (d.Length > 0.01f && d.Length < 2f)
                    {
                        Vec2 blend = h.Heading + (d.Normalized() - h.Heading) * Math.Min(1f, dt * 2.5f);
                        if (blend.IsNonZero()) h.Heading = blend.Normalized();
                    }
                    h.Last = at;
                    if (h.Heading.IsNonZero()) h.Cart.Place(Mission.Scene, at, h.Heading);
                }
            }
            catch (Exception e) { Log.Info($"alive: market carts' frame: {e.Message}"); }
        }

        private Settlement _s;
        private List<Spot> _spots;
        private readonly List<Haul> _hauls = new List<Haul>();
        private int _lastDay = -1;
        private string _lastTown = "";

        public int Held { get; private set; }
        public int Carts => _hauls.Count(h => h.Man != null && h.Man.IsActive());
        /// <summary>Tests and logs (the NPC audit's item 45): carts that began selling, and those that did so more than 5 m short of
        /// their stall (in mid-street, at the time-out).</summary>
        public int Selling { get; private set; }
        public int SellingShort { get; private set; }

        protected override float Period => 0.2f;

        protected override void Ended()
        {
            foreach (Haul h in _hauls) h.Cart?.Remove();
            _hauls.Clear();
        }

        protected override void Update()
        {
            Agent me = Mission.MainAgent;
            Settlement s = TownLife.Inside;
            if (_s != null) { Run(me, s); return; }
            if (!Enabled || me == null || s == null || !s.IsTown || Context.OpenWorldCampaignContext.InPlayerFight || s.IsUnderSiege || TownLife.CrowdFull) return;
            float h = WorkCalendar.Hour;
            if (!TestNow && (!(h >= 6f && h < 10f) || !Gameplay.Festivals.Festivals.IsMarketDay(s))) return;
            int day = (int)CampaignTime.Now.ToDays;
            if (_lastDay == day && _lastTown == s.StringId && !TestNow) return;
            List<Spot> spots = TownLife.SpotsOf(Mission, s);
            if (spots == null || !Near(me, s, spots, 250f)) return;
            _lastDay = day;
            _lastTown = s.StringId;
            List<Spot> stalls = spots.Where(x => x.Set == "sp_npc_examine_stall").ToList();
            if (stalls.Count == 0) return;
            Vec2 c = Centre(s, spots);
            stalls = stalls.OrderBy(x => (x.At.AsVec2 - c).LengthSquared).ToList();
            for (int i = 0; i < 2; i++)
            {
                Spot stall = stalls[Math.Min(stalls.Count - 1, i * 2)];
                // From the farthest of the hidden spots: the way in from outside.
                Spot origin = spots.Where(x => AlivePeople.Hidden(x.At) && (x.At - stall.At).Length > 40f && (x.At - stall.At).Length < 220f)
                    .OrderByDescending(x => (x.At - stall.At).LengthSquared).Skip(i * 2).FirstOrDefault();
                // market_carts_steady: from a hidden spot within 110 m when there is one (from 220 m he was stopped in mid-street at 80 s)
                if (BattleSettings.MarketCartsSteady)
                    origin = spots.Where(x => AlivePeople.Hidden(x.At) && (x.At - stall.At).Length > 40f && (x.At - stall.At).Length < 110f)
                        .OrderByDescending(x => (x.At - stall.At).LengthSquared).Skip(i).FirstOrDefault() ?? origin;
                if (origin == null) continue;
                Agent man = Add(AlivePeople.Spawn(Mission, s, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, origin.At), (stall.At - origin.At).AsVec2, true));
                if (man == null) continue;
                CartRig cart = CartRig.Create(Mission.Scene, origin.At.AsVec2);
                if (!cart.Valid) { man.FadeOut(true, true); continue; }
                man.SetMaximumSpeedLimit(1.0f, false);
                TownLife.GoTo(Mission, man, stall.At + (stall.Facing * -3.5f).ToVec3(), 1.0f);
                float walk = (stall.At - origin.At).AsVec2.Length;
                _hauls.Add(new Haul { Man = man, Cart = cart, Stall = stall.At + (stall.Facing * -3.5f).ToVec3(), Since = T, Last = origin.At.AsVec2,
                                      Due = BattleSettings.MarketCartsSteady ? Math.Max(80f, walk * 1.7f + 20f) : 80f });
            }
            if (_hauls.Count == 0) return;
            _s = s;
            _spots = spots;
            Held++;
            Log.Info($"alive: market day at {s.Name}: {_hauls.Count} carts coming in");
        }

        private void Run(Agent me, Settlement s)
        {
            bool leaving = s != _s || me == null || Context.OpenWorldCampaignContext.InPlayerFight;
            foreach (Haul h in _hauls.ToList())
            {
                if (h.Man == null || !h.Man.IsActive()) { h.Cart?.Remove(); _hauls.Remove(h); continue; }
                // The cart follows the man, behind him along his heading (market_carts_steady: every frame, OnMissionTick).
                if (!BattleSettings.MarketCartsSteady)
                {
                    Vec3 look = h.Man.LookDirection;
                    h.Cart.Place(Mission.Scene, h.Man.Position.AsVec2, new Vec2(look.x, look.y));
                }
                bool there = (h.Man.Position.AsVec2 - h.Stall.AsVec2).Length < 2.5f;
                if (h.State == "in" && (there || T - h.Since > h.Due))
                {
                    h.State = "selling";
                    h.Since = T;
                    h.Man.DisableScriptedMovement();
                    Selling++;
                    if ((h.Man.Position.AsVec2 - h.Stall.AsVec2).Length > 5f) SellingShort++;
                }
                else if (h.State == "selling" && (T - h.Since > 90f || leaving)) { h.State = "out"; h.Since = T; Leave(h.Man, _spots); }
                else if (h.State == "out" && (AlivePeople.Hidden(h.Man.Position) || T - h.Since > 120f))
                {
                    h.Man.FadeOut(false, true);
                    h.Cart.Remove();
                    _hauls.Remove(h);
                }
                else if (leaving && h.State == "in") { h.State = "out"; h.Since = T; Leave(h.Man, _spots); }
            }
            if (_hauls.Count == 0) { _s = null; Cast.Clear(); }
        }
    }
}
