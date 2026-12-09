using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// The campaign side of the march (R-89 and R-30; tools/design/ARMY_MOVEMENT_TERRAIN.md 4.1, 4.4, 4.5, 4.10 and the campaign
    /// part of 4.12). Six switches, all 0 and none run in a game yet (built 2026-11-14 on the user's "build everything we can
    /// that doesn't need a test in game"):
    /// <list type="bullet">
    /// <item><c>march_going</c>: the ground, the slope along a party's way and lying snow slow it, by its kind (MarchGoing),
    /// from the builder's going raster (GoingRaster; going_&lt;scene&gt;.bin beside the road files).</item>
    /// <item><c>march_day</c>: parties halt at night, by the real sun (option B). Not while chasing or fleeing; bandits keep
    /// moving (D2); an Aserai caravan on desert ground in summer goes by night and rests through midday (D5); a lord's host
    /// stops an hour before dark.</item>
    /// <item><c>march_midday</c>: a host of 100 or more halts an hour at noon, three in summer heat, none in winter.</item>
    /// <item><c>march_rest_days</c>: a host rests a day in four marching days at home, in two in enemy land or on a hard
    /// stretch; morale +2 on a rest day.</item>
    /// <item><c>march_forced</c>: a party chasing, fleeing, relieving a siege or late for a muster marches on up to three
    /// hours past dark, and pays the next day: -15 % and 1 % of its mounts and foot (two nights running: double).</item>
    /// <item><c>march_gait</c>: native's size term is replaced by the kind's gait (foot 1.3 m/s, riders 1.7).</item>
    /// </list>
    /// The rules are MarchGoing and MarchDay (no game types; xUnit). Here: two postfixes on native's speed model, which run on
    /// the campaign's worker threads and so read only <see cref="_now"/>, a snapshot the main thread swaps whole
    /// (<see cref="MainTick"/>); and a campaign behaviour for the evening's and the dawn's decisions, saved.
    /// <para>The player's own party is never halted or slowed here: he moves in the world. Not built: what a rest day buys
    /// beyond morale (healing, buying food, foraging), fords, ships at night (War Sails' sea model is its own), the camp and
    /// column friction hours of march_gait, and B's balance patches (they wait for the soak's measured pace).</para>
    /// </summary>
    public static class MarchCampaign
    {
        /// <summary>What the worker threads may read: never changed once published.</summary>
        private sealed class Snapshot
        {
            public bool Any, Going, Day, Midday, Forced, Gait, Route, Sim;
            public float MetresPerUnit = 50f;
            public bool Dark;
            public float HoursToDark, HoursPastDark, SolarHour, UnitsPerMetre = 2.8f, BaseSpeed = 4.6f;
            public MarchGoing.Season Season;
            public GoingRaster Raster;
            /// <summary>Parties in camp for a rest day (true) or slowed by last night's forced march (their share).</summary>
            public Dictionary<MobileParty, float> Rest = new Dictionary<MobileParty, float>(), Tired = new Dictionary<MobileParty, float>();
            /// <summary>Parties halted on the far side of a bridge while their tail closes up (march_crossings).</summary>
            public Dictionary<MobileParty, float> Cross = new Dictionary<MobileParty, float>();
            /// <summary>Parties astride a bridge now (on it, or closing up beyond it), with the share of the host across
            /// (march_crossings_sim).</summary>
            public Dictionary<MobileParty, float> Astride = new Dictionary<MobileParty, float>();
        }

        internal sealed class State
        {
            public int Marched, ForcedNights, ForcedDaysAgo = 99;
            public bool Resting, ForcedTonight, WasDark;
        }

        private static volatile Snapshot _now = new Snapshot();
        internal static readonly Dictionary<MobileParty, State> States = new Dictionary<MobileParty, State>();
        private static Dictionary<string, string> _loaded;
        private static bool _dirty = true;
        private static int _frames;
        private static volatile GoingRaster _raster;
        private static volatile string _rasterScene;
        private static string _rasterTried;

        private static readonly TextObject GoingText = new TextObject("{=cwe_march_going}The going");
        private static readonly TextObject NightText = new TextObject("{=cwe_march_night}Halted for the night");
        private static readonly TextObject MiddayText = new TextObject("{=cwe_march_midday}Midday halt");
        private static readonly TextObject RestText = new TextObject("{=cwe_march_rest}Rest day");
        private static readonly TextObject ForcedText = new TextObject("{=cwe_march_forced}Forced march last night");
        private static readonly TextObject GaitText = new TextObject("{=cwe_march_gait}March pace");
        private static readonly TextObject CrossText = new TextObject("{=cwe_march_cross}Closing up after the crossing");
        private static readonly TextObject AstrideText = new TextObject("{=cwe_march_astride}Caught astride a crossing");

        // ---- tests and logs
        private static int _goingFactors, _halts;
        public static int GoingFactors => _goingFactors;
        public static int Halts => _halts;
        public static int RestDays { get; private set; }
        public static int ForcedMornings { get; private set; }

        /// <summary>R-111 step 1: a host in camp for a rest day today (march_rest_days decided it last evening).</summary>
        public static bool RestingToday(MobileParty p) => p != null && States.TryGetValue(p, out State s) && s.Resting;

        /// <summary>Main thread: hours of daylight left at the player's longitude, by the sun (0 when dark).</summary>
        public static float HoursToDarkNow(out bool dark)
        {
            World.WorldClock.Sky sky = Weather.Darkness.Sky;
            dark = sky.Dark;
            if (dark) return 0f;
            float sunset = 12f + MarchDay.DayHours(World.WorldClock.Latitude, sky.Declination) / 2f;
            return Math.Max(0f, sunset - sky.Hour);
        }
        public static bool RasterLoaded => _now.Raster != null;

        public static bool AnyOn => BattleSettings.MarchGoing || BattleSettings.MarchDay || BattleSettings.MarchMidday || BattleSettings.MarchRestDays ||
                                    BattleSettings.MarchForced || BattleSettings.MarchGait || BattleSettings.MarchRouteGoing || BattleSettings.MarchCrossings;   // (march_crossings_sim needs march_crossings)

        public static void Apply(Harmony h)
        {
            try
            {
                // (Before march_paces' postfix, which counts the going and the night in a pace's burden.)
                h.Patch(AccessTools.Method(typeof(DefaultPartySpeedCalculatingModel), nameof(DefaultPartySpeedCalculatingModel.CalculateFinalSpeed)),
                    postfix: new HarmonyMethod(typeof(MarchCampaign), nameof(SpeedPostfix)) { priority = Priority.LowerThanNormal });
                h.Patch(AccessTools.Method(typeof(DefaultPartySpeedCalculatingModel), nameof(DefaultPartySpeedCalculatingModel.CalculateBaseSpeed)),
                    postfix: new HarmonyMethod(typeof(MarchCampaign), nameof(BasePostfix)));
                GameplayHost.Patched.Add("DefaultPartySpeedCalculatingModel.CalculateFinalSpeed, CalculateBaseSpeed (postfixes, march_going / march_day / march_gait)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("DefaultPartySpeedCalculatingModel (march_going / march_day / march_gait)");
                Log.Info($"march: FAILED to patch the party speed model: {e.GetType().Name}: {e.Message}");
            }
            try
            {
                // The troop-on-troop overload (the other is ships and siege engines).
                System.Reflection.MethodInfo hit = null;
                foreach (System.Reflection.MethodInfo m in AccessTools.GetDeclaredMethods(typeof(DefaultCombatSimulationModel)))
                    if (m.Name == "SimulateHit" && m.GetParameters().Length > 0 && m.GetParameters()[0].ParameterType == typeof(CharacterObject)) hit = m;
                if (hit == null) throw new MissingMethodException("DefaultCombatSimulationModel.SimulateHit(CharacterObject, ...)");
                h.Patch(hit, postfix: new HarmonyMethod(typeof(MarchCampaign), nameof(SimPostfix)));
                GameplayHost.Patched.Add("DefaultCombatSimulationModel.SimulateHit (postfix, march_crossings_sim)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("DefaultCombatSimulationModel.SimulateHit (march_crossings_sim)");
                Log.Info($"march: FAILED to patch the battle simulation: {e.GetType().Name}: {e.Message}");
            }
        }

        private static int _astrideHits;
        public static int AstrideHits => _astrideHits;

        /// <summary>march_crossings_sim (4.3): in a battle the campaign resolves by itself, a defender caught astride a bridge by an
        /// attacker it did not spot in time strikes with only the share of its host that is across (a third to two thirds). Whether
        /// it spotted him: native's own visibility curve on its spotting range, one roll a battle. Reads only the snapshot.</summary>
        private static void SimPostfix(PartyBase strikerParty, MapEvent battle, ref ExplainedNumber __result)
        {
            Snapshot n = _now;
            if (!n.Sim || n.Astride.Count == 0 || strikerParty == null || battle == null) return;
            try
            {
                MobileParty p = strikerParty.MobileParty;
                if (p == null || strikerParty.Side != BattleSideEnum.Defender) return;
                if (!n.Astride.TryGetValue(p.AttachedTo ?? p, out float across)) return;
                double roll = (unchecked((uint)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(battle) * 2654435761u) >> 8) / 16777216.0;
                if (!MarchOrder.HasInitiative(p.SeeingRange * n.MetresPerUnit, roll)) return;
                float result = __result.ResultNumber, start = __result.BaseNumber;
                if (result <= 0f || start <= 0f) return;
                __result.AddFactor((MarchCrossings.DefenderScale(true, true, across) - 1f) * (result / start), AstrideText);
                System.Threading.Interlocked.Increment(ref _astrideHits);
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ the main thread

        /// <summary>The main thread, once a frame before the campaign's tick (LivingWorld, beside RoadRouting.MainTick): every 15th
        /// frame the snapshot the speed postfixes read is made anew. Off, one test of six switches.</summary>
        public static void MainTick()
        {
            if (_frames++ % 15 != 0) return;
            bool any = AnyOn;
            Snapshot was = _now;
            if (!any)
            {
                if (was.Any) _now = new Snapshot();
                return;
            }
            if (Campaign.Current == null) return;
            Resolve();
            double hoursNow = CampaignTime.Now.ToHours;
            if (BattleSettings.MarchCrossings) CrossingScan(hoursNow);
            else if (_cross.Count > 0)
            {
                _cross.Clear();
                _dirty = true;
            }
            World.WorldClock.Sky sky = Weather.Darkness.Sky;
            float day = MarchDay.DayHours(World.WorldClock.Latitude, sky.Declination);
            float sunset = 12f + day / 2f;
            float past = sky.Hour >= 12f ? sky.Hour - sunset : sky.Hour + 24f - sunset;
            var s = new Snapshot
            {
                Any = true,
                Going = BattleSettings.MarchGoing,
                Day = BattleSettings.MarchDay,
                Midday = BattleSettings.MarchMidday,
                Forced = BattleSettings.MarchForced,
                Gait = BattleSettings.MarchGait,
                Route = BattleSettings.MarchRouteGoing,
                Sim = BattleSettings.MarchCrossingsSim,
                MetresPerUnit = LivingWorld.Scale,
                Astride = was.Astride,
                Dark = sky.Dark,
                HoursToDark = sky.Dark ? 0f : Math.Max(0f, sunset - sky.Hour),
                HoursPastDark = sky.Dark ? Math.Max(0f, past) : -1f,
                SolarHour = sky.Hour,
                Season = (MarchGoing.Season)(sky.Season & 3),
                UnitsPerMetre = Pacing.RealTimePacing.ReferenceSpeed / BattleSettings.PacingWalkSpeed,
                BaseSpeed = Campaign.Current.Models?.PartySpeedCalculatingModel?.BaseSpeed ?? 4.6f,
                Raster = BattleSettings.MarchGoing || BattleSettings.MarchRouteGoing ? Raster() : null,
                Rest = was.Rest,
                Tired = was.Tired,
                Cross = was.Cross,
            };
            if (_dirty)
            {
                _dirty = false;
                s.Rest = new Dictionary<MobileParty, float>();
                s.Tired = new Dictionary<MobileParty, float>();
                s.Cross = new Dictionary<MobileParty, float>();
                s.Astride = new Dictionary<MobileParty, float>();
                foreach (KeyValuePair<MobileParty, Crossing> kv in _cross)
                {
                    if (kv.Value.Until > hoursNow)
                    {
                        s.Cross[kv.Key] = MarchDay.NightShare;
                        s.Astride[kv.Key] = MarchCrossings.AcrossShare(0.5f, 1f, false);   // (closing up: half across, taken at the halt's middle)
                    }
                    else if (kv.Value.At.Segment >= 0) s.Astride[kv.Key] = MarchCrossings.AcrossShare(0f, 1f, false);   // (on the bridge: a third across)
                }
                foreach (KeyValuePair<MobileParty, State> kv in States)
                {
                    if (kv.Value.Resting) s.Rest[kv.Key] = MarchDay.NightShare;
                    if (kv.Value.ForcedNights > 0)
                    {
                        MarchDay.ForcedCost(kv.Value.ForcedNights, out float share, out _);
                        s.Tired[kv.Key] = share;
                    }
                }
            }
            _now = s;
        }

        /// <summary>The going raster of the world's scene, once it is read: null until then, and in a world that has none. The read is a
        /// background task (no file call on the main thread), as R-92's sight map: the running module first, then the world data
        /// folder (beside road_tier_&lt;scene&gt;.png). Until it is in, march_going does nothing.</summary>
        private static GoingRaster Raster()
        {
            string scene = LivingWorld.Scene;
            if (scene == null) return null;
            if (_rasterScene == scene) return _raster;
            if (_rasterTried == scene) return null;
            _rasterTried = scene;
            string own = ModulePaths.Own, data = WorldData.Root;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    string name = $"going_{scene}.bin", path = Path.Combine(own, name);
                    if (!File.Exists(path)) path = Path.Combine(data, name);
                    if (!File.Exists(path))
                    {
                        Log.Info($"march: no going raster for {scene} ({name} in {own} or {data}): march_going does nothing in this world");
                        return;
                    }
                    GoingRaster read = GoingRaster.Read(File.ReadAllBytes(path));
                    _raster = read;
                    _rasterScene = scene;   // (after the raster: the main thread takes both or neither)
                    Log.Info($"march: going raster of {scene}: {read.Width} x {read.Height} cells of {read.Cell:F0} m, from {path}");
                }
                catch (Exception e) { Log.Info($"march: the going raster of {scene} would not load: {e.GetType().Name}: {e.Message}"); }
            });
            return null;
        }

        // ------------------------------------------------------------------ the road choice on the going (march_route_going)

        /// <summary>RoadRouting reads this before it asks (a worker or the main thread): march_route_going is on. The road choice
        /// then counts the going (from the raster; in a world without one, the census's average) and uses the slack by kind.</summary>
        public static bool RouteOn => _now.Route;

        /// <summary>RoadRouting (4.2): metres of open flat ground that take as long as this stretch of a party's native path, off
        /// the road: each 50 m divided by the going at its middle. Scene metres. Reads only the snapshot.</summary>
        public static float OffRoadTime(Vec2 from, Vec2 to, MobileParty party)
        {
            Vec2 d = to - from;
            float length = d.Length;
            Snapshot n = _now;
            if (!n.Route || length < 1e-3f) return length;
            if (n.Raster == null) return length * MarchGoing.BlindGoing;
            MarchGoing.Kind kind = MarchGoing.Kind.Foot;
            if (party != null)
            {
                Count(party, out int men, out int riders);
                kind = MarchGoing.KindOf(men, riders, false, CamelCaravan(party));
            }
            int parts = Math.Max(1, (int)Math.Ceiling(length / 50f));
            float part = length / parts, total = 0f;
            for (int p = 0; p < parts; p++)
            {
                Vec2 at = from + d * ((p + 0.5f) / parts);
                total += part / MarchGoing.FactorAt(n.Raster, at.x, at.y, d.x, d.y, kind, n.Season, false, false);
            }
            return total;
        }

        /// <summary>The slack a road route is allowed over the off-road way with the going counted: a host 1.03 (about what a
        /// commander's habit costs), a caravan 1.5 (merchants kept to the roads).</summary>
        public static float RoadSlack(MobileParty party) => MarchGoing.RoadSlack(party != null && party.IsCaravan);

        // ------------------------------------------------------------------ bridges (march_crossings; main thread)

        private sealed class Crossing
        {
            public MarchCrossings.Astride At = MarchCrossings.Astride.None;
            /// <summary>The halt owed for the bridge it is on (game hours), and the hour its halt on the far side ends.</summary>
            public float Halt;
            public double Until;
        }

        private static readonly Dictionary<MobileParty, Crossing> _cross = new Dictionary<MobileParty, Crossing>();
        private static readonly List<MobileParty> _crossDone = new List<MobileParty>();
        private static int _crossCursor;
        public static int Crossings { get; private set; }

        /// <summary>A slice of the parties, twice a second: one on a bridge segment owes a halt (once a crossing), paid on the far
        /// side as it comes off the bridge: it holds there while its tail closes up. A party chasing or fleeing does not re-form.</summary>
        private static void CrossingScan(double hoursNow)
        {
            Roads.RoadNetwork net = Roads.RoadNetwork.Current;
            if (net == null) return;
            var all = MobileParty.All;
            int count = all.Count;
            for (int k = 0; k < 120 && count > 0; k++)
            {
                _crossCursor = (_crossCursor + 1) % count;
                MobileParty p = all[_crossCursor];
                if (p == null || !p.IsActive || p.IsMainParty || p.IsCurrentlyAtSea || p.CurrentSettlement != null || p.AttachedTo != null || p.MapEvent != null) continue;
                Vec2 world = LivingWorld.MapToScene(p.Position.ToVec2());
                int segment = -1, tier = 3;
                if (net.TierAt(world) != 0 && net.NearestRoad(world, 15f, out Roads.RoadNetwork.Segment s, out _, out _) && s.IsBridge)
                {
                    segment = s.Index;
                    tier = s.Tier;
                }
                if (!_cross.TryGetValue(p, out Crossing c))
                {
                    if (segment < 0) continue;
                    _cross[p] = c = new Crossing();
                }
                if (MarchCrossings.Enters(ref c.At, segment))
                {
                    _dirty = true;   // (astride from now: march_crossings_sim)
                    Count(p, out int men, out int riders);
                    c.Halt = MarchCrossings.BridgeHalt(Math.Max(0, men - riders), riders, 0, MarchCrossings.BridgeLanes(tier));
                }
                else if (segment < 0 && c.Halt > 0f)
                {
                    if (c.Halt * 60f >= 1f && !UrgentNow(p))
                    {
                        c.Until = hoursNow + c.Halt;
                        _dirty = true;
                        Crossings++;
                        Log.Info($"march: {p.Name} ({p.MemberRoster.TotalManCount} men) is over the bridge and closes up for {c.Halt * 60f:F0} game minutes");
                    }
                    c.Halt = 0f;
                    _dirty = true;
                }
            }
            _crossDone.Clear();
            foreach (KeyValuePair<MobileParty, Crossing> kv in _cross)
                if (kv.Value.At.Segment < 0 && kv.Value.Halt <= 0f && kv.Value.Until <= hoursNow) _crossDone.Add(kv.Key);
            for (int i = 0; i < _crossDone.Count; i++)
            {
                if (_cross[_crossDone[i]].Until > 0.0) _dirty = true;   // (a halt ended)
                _cross.Remove(_crossDone[i]);
            }
        }

        // ------------------------------------------------------------------ the speed (worker threads)

        private static bool Urgent(MobileParty p, Snapshot n)
        {
            bool chasing = p.ShortTermBehavior == AiBehavior.EngageParty, fleeing = p.IsFleeing();
            if (!n.Forced) return chasing || fleeing;   // (4.4: chases and flights are exempt)
            if (!n.Dark) return chasing || fleeing;
            // march_forced: on past dark for three hours at the most, and for a relief or a late muster too.
            bool relieving = p.DefaultBehavior == AiBehavior.DefendSettlement && p.TargetSettlement != null && p.TargetSettlement.IsUnderSiege;
            bool muster = p.Army != null && p.Army.LeaderParty != null && p.Army.LeaderParty != p && p.AttachedTo == null;
            return MarchDay.ForcedNow(MarchDay.MayForce(chasing, fleeing, relieving, muster), n.HoursPastDark);
        }

        private static void Count(MobileParty p, out int men, out int riders)
        {
            men = p.MemberRoster.TotalManCount;
            riders = p.Party.NumberOfMenWithHorse;
            for (int i = 0; i < p.AttachedParties.Count; i++)   // (no enumerator: worker threads)
            {
                MobileParty q = p.AttachedParties[i];
                men += q.MemberRoster.TotalManCount;
                riders += q.Party.NumberOfMenWithHorse;
            }
        }

        private static bool CamelCaravan(MobileParty p) => p.IsCaravan && p.Party.Culture != null && p.Party.Culture.StringId == "aserai";

        /// <summary>On the campaign's worker threads: reads the snapshot and the party, writes only the result.</summary>
        private static void SpeedPostfix(MobileParty mobileParty, ref ExplainedNumber __result)
        {
            Snapshot n = _now;
            if (!n.Any || mobileParty == null || mobileParty.IsMainParty || mobileParty.IsCurrentlyAtSea) return;
            try
            {
                float result = __result.ResultNumber, start = __result.BaseNumber;
                if (result <= 0f || start <= 0f) return;
                float sum = result / start;   // (ExplainedNumber: base x (1 + the sum of factors); a factor k is added as (k - 1) x sum)
                TerrainType face = Campaign.Current.MapSceneWrapper.GetFaceTerrainType(mobileParty.CurrentNavigationFace);
                Count(mobileParty, out int men, out int riders);
                bool camels = CamelCaravan(mobileParty);

                if (n.Going && n.Raster != null)
                {
                    Vec2 at = mobileParty.Position.ToVec2();
                    Vec2 world = LivingWorld.MapToScene(at);
                    Vec2 way = mobileParty.NextTargetPosition.IsValid() ? LivingWorld.MapToScene(mobileParty.NextTargetPosition.ToVec2()) - world : Vec2.Zero;
                    Roads.RoadNetwork net = Roads.RoadNetwork.Published;
                    bool road = net != null && net.TierAt(world) != 0;
                    MarchGoing.Kind kind = MarchGoing.KindOf(men, riders, false, camels);
                    float g = road
                        ? MarchGoing.Factor(kind, MarchGoing.Ground.Open, n.Raster.GradeAlong(world.x, world.y, way.x, way.y), n.Raster.LyingSnow(world.x, world.y, n.Season), true, false, false)
                        : MarchGoing.FactorAt(n.Raster, world.x, world.y, way.x, way.y, kind, n.Season, face == TerrainType.Forest, face == TerrainType.Desert || face == TerrainType.Dune);
                    if (Math.Abs(g - 1f) > 0.005f)
                    {
                        __result.AddFactor((g - 1f) * sum, GoingText);
                        sum *= g;
                        System.Threading.Interlocked.Increment(ref _goingFactors);
                    }
                }

                bool urgent = Urgent(mobileParty, n);
                MobileParty owner = mobileParty.AttachedTo ?? mobileParty;
                TextObject halt = null;
                if (n.Day)
                {
                    bool desert = face == TerrainType.Desert || face == TerrainType.Dune;
                    MarchDay.Traveller who = mobileParty.IsBandit ? MarchDay.Traveller.Bandits
                        : mobileParty.IsCaravan ? (camels && desert ? MarchDay.Traveller.DesertCaravan : MarchDay.Traveller.Caravan)
                        : mobileParty.IsVillager ? MarchDay.Traveller.Villagers : MarchDay.Traveller.Host;
                    if (!MarchDay.Marches(who, n.Dark, n.HoursToDark, n.SolarHour, urgent, mobileParty.IsLordParty, n.Season == MarchGoing.Season.Summer, false)) halt = NightText;
                }
                if (halt == null && n.Midday && mobileParty.IsLordParty)
                {
                    bool hot = face == TerrainType.Desert || face == TerrainType.Dune || face == TerrainType.Steppe;
                    if (MarchDay.InMidday(n.SolarHour, MarchDay.MiddayHours(men, n.Season, hot, urgent))) halt = MiddayText;
                }
                if (halt == null && !urgent && n.Rest.ContainsKey(owner)) halt = RestText;
                if (halt == null && !urgent && n.Cross.ContainsKey(owner)) halt = CrossText;
                if (halt != null)
                {
                    __result.AddFactor((MarchDay.NightShare - 1f) * sum, halt);
                    __result.LimitMin(0.01f);   // (native holds every speed to 1 at the least: a halt is under it)
                    System.Threading.Interlocked.Increment(ref _halts);
                    return;
                }
                if (n.Tired.TryGetValue(owner, out float share) && share < 0.995f) __result.AddFactor((share - 1f) * sum, ForcedText);
            }
            catch (Exception) { }
        }

        /// <summary>march_gait, on native's base speed (worker threads; the player's party too: PartyBurden reads it).</summary>
        private static void BasePostfix(MobileParty mobileParty, ref ExplainedNumber __result)
        {
            Snapshot n = _now;
            if (!n.Gait || mobileParty == null || mobileParty.IsCurrentlyAtSea) return;
            try
            {
                float result = __result.ResultNumber, start = __result.BaseNumber;
                if (result <= 0f || start <= 0f) return;
                Count(mobileParty, out int men, out int riders);
                if (men <= 0) return;
                int mounts = mobileParty.ItemRoster != null ? mobileParty.ItemRoster.NumberOfMounts : 0;
                int mountedFoot = Math.Min(Math.Max(0, men - riders), mounts);
                float factor = MarchDay.GaitFactor(MarchRules.KindOf(men, riders, false, CamelCaravan(mobileParty)), men, 0.3f * riders / men, 0.15f * mountedFoot / men, n.BaseSpeed, n.UnitsPerMetre);
                if (Math.Abs(factor - 1f) > 0.005f) __result.AddFactor((factor - 1f) * (result / start), GaitText);
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ the evening and the dawn (main thread, hourly)

        private static bool Host(MobileParty p) => p.IsLordParty && p.AttachedTo == null && p != MobileParty.MainParty && p.IsActive;

        private static bool EnemyLand(MobileParty p)
        {
            Vec2 at = p.Position.ToVec2();
            Settlement nearest = null;
            float best = float.MaxValue;
            foreach (Settlement s in Settlement.All)
            {
                if (!s.IsFortification) continue;
                float d = (s.Position.ToVec2() - at).LengthSquared;
                if (d < best) { best = d; nearest = s; }
            }
            return nearest?.MapFaction != null && p.MapFaction != null && nearest.MapFaction.IsAtWarWith(p.MapFaction);
        }

        private static bool UrgentNow(MobileParty p)
        {
            if (p.ShortTermBehavior == AiBehavior.EngageParty || p.IsFleeing()) return true;
            if (p.DefaultBehavior == AiBehavior.DefendSettlement && p.TargetSettlement != null && p.TargetSettlement.IsUnderSiege) return true;
            return p.Army != null && p.Army.LeaderParty != null && p.Army.LeaderParty != p && p.AttachedTo == null;
        }

        internal static void Hour(MobileParty p)
        {
            bool rest = BattleSettings.MarchRestDays, forced = BattleSettings.MarchForced;
            if ((!rest && !forced) || !Host(p))
            {
                if (States.Count > 0 && States.Remove(p)) _dirty = true;
                return;
            }
            if (!States.TryGetValue(p, out State st)) States[p] = st = new State { WasDark = Weather.Darkness.IsDark };
            bool dark = Weather.Darkness.IsDark;
            bool dusk = dark && !st.WasDark, dawn = !dark && st.WasDark;
            st.WasDark = dark;
            bool urgent = UrgentNow(p);
            if (forced && dark && urgent && p.IsMoving && p.CurrentSettlement == null) st.ForcedTonight = true;
            if (dusk && rest)
            {
                bool rested = st.Resting;
                st.Marched = MarchDay.MarchedAfter(st.Marched, rested);
                int men = p.MemberRoster.TotalManCount;
                var e = new MarchDay.Evening
                {
                    Marched = st.Marched,
                    EnemyLand = EnemyLand(p),
                    ForcedLately = st.ForcedDaysAgo <= 2,
                    Urgent = urgent,
                    FoodDays = p.GetNumDaysForFoodToLast(),
                    HealthyShare = men > 0 ? (float)p.MemberRoster.TotalHealthyCount / men : 1f,
                    Morale = p.Morale,
                };
                st.Resting = men >= MarchDay.HostFrom && p.CurrentSettlement == null && MarchDay.RestsTomorrow(e);
                if (st.Resting != rested) _dirty = true;
                if (st.Resting)
                {
                    RestDays++;
                    Log.Info($"march: {p.Name} ({men} men) rests tomorrow after {st.Marched} days' march{(e.EnemyLand ? " in enemy land" : "")}{(MarchDay.HardStretch(e) ? ", a hard stretch" : "")}");
                }
            }
            else if (dusk && st.Resting)
            {
                st.Resting = false;   // (the switch went off during a rest)
                _dirty = true;
            }
            if (dawn)
            {
                if (st.Resting) p.RecentEventsMorale += MarchDay.RestMorale;
                int nights = forced && st.ForcedTonight ? Math.Min(2, st.ForcedNights + 1) : 0;
                st.ForcedDaysAgo = st.ForcedTonight ? 0 : Math.Min(99, st.ForcedDaysAgo + 1);
                st.ForcedTonight = false;
                if (nights != st.ForcedNights) _dirty = true;
                st.ForcedNights = nights;
                if (nights > 0)
                {
                    MarchDay.ForcedCost(nights, out float share, out float loss);
                    ForcedMornings++;
                    Log.Info($"march: {p.Name} marched on into the night ({nights} night{(nights > 1 ? "s running" : "")}): today at {share:P0}, {loss:P0} of its mounts and foot lost");
                    MarchPaces.Pay(p, loss, loss, "the forced march");
                }
            }
        }

        // ------------------------------------------------------------------ the save

        internal static string SaveText()
        {
            var sb = new StringBuilder();
            foreach (KeyValuePair<MobileParty, State> kv in States)
            {
                State s = kv.Value;
                if (kv.Key == null || !kv.Key.IsActive || kv.Key.StringId == null) continue;
                if (s.Marched == 0 && !s.Resting && s.ForcedNights == 0 && !s.ForcedTonight && s.ForcedDaysAgo > 2) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(kv.Key.StringId).Append('=').Append(s.Marched).Append(',').Append(s.Resting ? 1 : 0).Append(',').Append(s.ForcedNights).Append(',')
                    .Append(s.ForcedTonight ? 1 : 0).Append(',').Append(s.ForcedDaysAgo).Append(',').Append(s.WasDark ? 1 : 0);
            }
            return sb.ToString();
        }

        internal static void LoadText(string text)
        {
            States.Clear();
            _dirty = true;
            _loaded = null;
            if (string.IsNullOrEmpty(text)) return;
            _loaded = new Dictionary<string, string>();
            foreach (string part in text.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0) _loaded[part.Substring(0, eq)] = part.Substring(eq + 1);
            }
        }

        private static void Resolve()
        {
            if (_loaded == null) return;
            Dictionary<string, string> loaded = _loaded;
            _loaded = null;
            foreach (MobileParty p in MobileParty.All)
            {
                if (p?.StringId == null || !loaded.TryGetValue(p.StringId, out string text)) continue;
                string[] f = text.Split(',');
                if (f.Length != 6 || !int.TryParse(f[0], out int marched) || !int.TryParse(f[2], out int nights) || !int.TryParse(f[4], out int ago)) continue;
                States[p] = new State { Marched = Math.Max(0, Math.Min(255, marched)), Resting = f[1] == "1", ForcedNights = Math.Max(0, Math.Min(2, nights)), ForcedTonight = f[3] == "1", ForcedDaysAgo = ago, WasDark = f[5] == "1" };
            }
            _dirty = true;
        }
    }

    /// <summary>The campaign behaviour of march_rest_days and march_forced: the hour of each party, the save.</summary>
    public class MarchCampaignBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents() => CampaignEvents.HourlyTickPartyEvent.AddNonSerializedListener(this, Hourly);

        private static void Hourly(MobileParty p)
        {
            if (p == null || (!BattleSettings.MarchRestDays && !BattleSettings.MarchForced && MarchCampaign.States.Count == 0)) return;
            try { MarchCampaign.Hour(p); }
            catch (Exception e) { Log.Info($"march: the hour of {p.Name} failed: {e.GetType().Name}: {e.Message}"); }
        }

        public override void SyncData(IDataStore dataStore)
        {
            // In chunks: one string over 32,767 bytes saves but cannot be loaded (TollLedger).
            const int chunk = 8000;
            string text = dataStore.IsSaving ? MarchCampaign.SaveText() : "";
            int chunks = dataStore.IsSaving ? (text.Length + chunk - 1) / chunk : 0;
            dataStore.SyncData("cwe_march_campaign_chunks", ref chunks);
            var sb = new StringBuilder();
            for (int i = 0; i < chunks; i++)
            {
                string part = dataStore.IsSaving ? text.Substring(i * chunk, Math.Min(chunk, text.Length - i * chunk)) : null;
                dataStore.SyncData("cwe_march_campaign_" + i, ref part);
                if (dataStore.IsLoading) sb.Append(part);
            }
            if (dataStore.IsLoading) MarchCampaign.LoadText(sb.ToString());
        }
    }
}
