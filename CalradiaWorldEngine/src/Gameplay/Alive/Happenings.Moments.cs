using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Routines;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.ObjectSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// R-147 roadside moments (tools/design/ROADSIDE_MOMENTS.md; battle_settings roadside_moments, 0 while built). With the switch on, the
    /// roadside director paces itself by <see cref="MomentRules"/> instead of its 360 s cooldown and 0.35 a kilometre:
    /// <list type="bullet">
    /// <item>a riding clock (real time from a canter up, slower below, still when standing or off the road);</item>
    /// <item>one moment staged on the road ahead at the distance the rider covers in the gap left (450-1,600 m), at the first point from there
    /// that is out of sight (PartyPresence.Hidden, pop_view's rule), clear of junctions and
    /// settlements; a scene of people only may instead be built 450 m or more out and faded in (Agent.FadeIn), a scene with props waits;</item>
    /// <item>the scene is chosen among the catalogue's rows whose kind has a cause at the spot (<see cref="Weights"/>, the old director's own
    /// causes, with no once-a-day-per-region rule), that fit the hour and the weather, and that the rule allows (no scene twice in an hour,
    /// no kind within 8 minutes, the least recent kind first);</item>
    /// <item>met (within 40 m, talked to, or stopped for) or ridden past: the next gap starts, the scene stays behind and walks on until it
    /// is 300 m back and out of sight (1.5 km at the latest); one left unmet for 10 riding minutes goes when out of sight, the gap running on.</item>
    /// </list>
    /// A staged native incident (PhysicalIncidents) holds the director as before, and counts as a moment when it is met.
    /// </summary>
    public sealed partial class Happenings
    {
        public const float MomentLookSeconds = 1f, MeetMetres = 40f, PassMetres = 60f, BehindTear = 300f, BehindHardTear = 1500f,
                           StaleRidingSeconds = 600f, SearchStep = 40f, SearchReach = 500f, JunctionClear = 40f, FadeMin = 450f, RiderHeight = 2.6f;

        /// <summary>A row of the moment catalogue: a kind, which of its variants, when it fits, and whether it has props (props are never faded in).</summary>
        internal readonly struct MomentRow
        {
            public readonly Kind Kind;
            public readonly int Variant, Phases, Weather;
            public readonly bool Props;
            public MomentRow(Kind kind, int variant, int phases, int weather, bool props) { Kind = kind; Variant = variant; Phases = phases; Weather = weather; Props = props; }
        }

        /// <summary>The kinds R-147 has built so far (the rest stay out of the draw).</summary>
        internal static readonly bool[] MomentBuilt = BuiltKinds();

        internal static readonly MomentRow[] Catalogue = MakeCatalogue();

        private static readonly int KindCount = Enum.GetValues(typeof(Kind)).Length;

        private static bool[] BuiltKinds()
        {
            var b = new bool[Enum.GetValues(typeof(Kind)).Length];
            foreach (Kind k in new[] { Kind.Pilgrims, Kind.Refugees, Kind.BrokenWagon, Kind.Wounded, Kind.Deserters, Kind.LostChild, Kind.Duel, Kind.Funeral,
                                       Kind.Traveller, Kind.Pedlar, Kind.Messenger, Kind.Beggar })
                b[(int)k] = true;
            return b;
        }

        private static MomentRow[] MakeCatalogue()
        {
            const int all = MomentRules.AllPhases, light = MomentRules.Daylight, day = MomentRules.DayPhases;
            const int any = MomentRules.AnyWeather, dry = MomentRules.Dry, wet = MomentRules.Dry | MomentRules.Rain;
            var rows = new List<MomentRow>();
            void Add(Kind k, int variants, int phases, int weather, bool props)
            {
                for (int v = 0; v < variants; v++) rows.Add(new MomentRow(k, v, phases, weather, props));
            }
            // The old director's kinds (their causes are Weights').
            Add(Kind.Pilgrims, 4, light, wet, false);
            Add(Kind.Refugees, 3, all, any, false);
            Add(Kind.BrokenWagon, 4, light, any, true);
            Add(Kind.Wounded, 3, all, any, false);
            Add(Kind.Deserters, 3, all, any, false);
            Add(Kind.LostChild, 3, light, dry, false);
            Add(Kind.Duel, 2, light, wet, false);
            Add(Kind.Funeral, 3, light, any, true);
            // R-147's kinds (drawn only once MomentBuilt says so).
            Add(Kind.Traveller, 4, all, any, false);
            Add(Kind.Sheep, 4, light, dry, false);
            Add(Kind.Brawl, 4, day | (1 << MomentRules.Evening), dry, false);
            Add(Kind.Pedlar, 5, light, wet, false);
            Add(Kind.DeadHorse, 3, light, any, true);
            Add(Kind.Hunter, 4, (1 << MomentRules.Dawn) | (1 << MomentRules.Morning) | (1 << MomentRules.Evening), any, false);
            Add(Kind.Messenger, 5, all, any, false);
            Add(Kind.Ford, 3, day, dry, false);
            Add(Kind.Beggar, 4, all, any, false);
            return rows.ToArray();
        }

        private static readonly int[] KindVariants = MakeKindVariants();

        private static int[] MakeKindVariants()
        {
            var n = new int[Enum.GetValues(typeof(Kind)).Length];
            foreach (MomentRow r in Catalogue) n[(int)r.Kind]++;
            return n;
        }

        private MomentRules _moments;
        private readonly List<Live> _behind = new List<Live>();
        private readonly int[] _cScene = new int[Catalogue.Length], _cKind = new int[Catalogue.Length];
        private readonly float[] _cWeight = new float[Catalogue.Length];
        private readonly Random _mrnd = new Random(147);
        private Vec2 _mLastPos;
        private float _mLastT = -1f, _mNoneLogged = -1000f, _mNextStage;
        private bool _incidentCounted;

        // Tests and reports (things:moments).
        public MomentRules Moments => _moments ?? (_moments = NewMoments());
        public int MomentsStaged { get; private set; }
        public int MomentsMet { get; private set; }
        public int MomentsPassed { get; private set; }
        public int MomentsMissed { get; private set; }
        public int MomentsFaded { get; private set; }
        public int MomentsNone { get; private set; }
        public int MomentsIncidents { get; private set; }
        /// <summary>Riding seconds between moments met or passed, oldest first (at most 256 kept).</summary>
        public readonly List<float> MomentGaps = new List<float>();
        /// <summary>The scene ids ("Kind:variant") met or passed, oldest first (at most 256 kept).</summary>
        public readonly List<string> MomentIds = new List<string>();
        private float _mLastCountedClock = -1f;

        private static MomentRules NewMoments()
        {
            var r = new MomentRules(Catalogue.Length, KindCount);
            return r;
        }

        internal static int PhaseNow()
        {
            float hour = CampaignTime.Now.CurrentHourInDay;
            return (int)(RoutineClock.Known ? RoutineClock.Phase : RoutineClock.PhaseOf(hour, hour < 5f || hour >= 21f));
        }

        private static int WeatherAt(Vec2 scene)
        {
            try
            {
                MapWeatherModel.WeatherEvent e = Campaign.Current.Models.MapWeatherModel.GetWeatherEventInPosition(LivingWorld.SceneToMap(scene));
                switch (e)
                {
                    case MapWeatherModel.WeatherEvent.LightRain: case MapWeatherModel.WeatherEvent.HeavyRain: case MapWeatherModel.WeatherEvent.Storm: return MomentRules.Rain;
                    case MapWeatherModel.WeatherEvent.Snowy: case MapWeatherModel.WeatherEvent.Blizzard: return MomentRules.Snow;
                    default: return MomentRules.Dry;
                }
            }
            catch (Exception)
            {
                return MomentRules.Dry;
            }
        }

        /// <summary>Out of the rider's sight (pop_view's rule for a man on a horse); without PartyPresence, 600 m off or behind him.</summary>
        private static bool HiddenAt(Vec2 p)
        {
            Scene scene = Mission.Current?.Scene;
            if (scene == null) return false;
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp != null) return pp.Hidden(new Vec3(p.x, p.y, scene.GetTerrainHeight(p, true)), RiderHeight);
            Agent me = Mission.Current.MainAgent;
            if (me == null) return true;
            Vec2 to = p - me.Position.AsVec2;
            return to.Length > 600f || Vec2.DotProduct(to.Normalized(), me.LookDirection.AsVec2.Normalized()) < 0f;
        }

        private void RemoveBehind()
        {
            for (int i = _behind.Count - 1; i >= 0; i--)
            {
                Live l = _behind[i];
                _behind.RemoveAt(i);
                Tear(l);
            }
        }

        // ---------------------------------------------------------------- the look, once a second

        private void MomentLook(Agent me)
        {
            MomentRules m = Moments;
            Vec2 p = me.Position.AsVec2;
            float dt = _mLastT < 0f ? 0f : _t - _mLastT;
            float moved = _mLastT < 0f ? 0f : (p - _mLastPos).Length;
            _mLastT = _t;
            _mLastPos = p;
            bool onRoad = Roads.Nearest(p, 40f, out int road, out float along, out _);
            float speed = dt > 0f && dt < 5f && onRoad ? moved / dt : 0f;
            if (speed > 40f) speed = 0f;   // a jump (a load, a test's teleport), not a ride
            m.Advance(dt, speed);
            int dir = onRoad && road == _lastRoad && along < _lastAlong ? -1 : 1;
            if (onRoad) { _lastRoad = road; _lastAlong = along; } else _lastRoad = -1;

            // Behind: walk on, and go once back and out of sight.
            for (int i = _behind.Count - 1; i >= 0; i--)
            {
                Live b = _behind[i];
                if (b.Following || b.Escort) continue;
                float bd = (b.At - p).Length;
                if ((bd > BehindTear && HiddenAt(b.At)) || bd > BehindHardTear) RemoveLive(b);
            }

            // A native incident staged on the road holds the director; met, it is a moment.
            string incident = PhysicalIncidents.Instance?.State;
            if (incident == "met" && !_incidentCounted)
            {
                _incidentCounted = true;
                MomentsIncidents++;
                CountGap("incident");
                m.StartGap((float)_mrnd.NextDouble(), PhaseNow());
            }
            else if (incident != "met") _incidentCounted = false;

            Live c = Current;
            if (c != null)
            {
                float d = (c.At - p).Length;
                c.ClosestApproach = Math.Min(c.ClosestApproach, d);
                if (c.Following || c.Escort) return;   // the player is part of the scene: nothing new until it ends
                if (!c.Counted)
                {
                    bool met = d < MeetMetres || c.Done || c.Halted;
                    bool passed = !met && c.ClosestApproach < 250f && d > c.ClosestApproach + PassMetres;
                    if (met || passed)
                    {
                        c.Counted = true;
                        if (met) MomentsMet++; else MomentsPassed++;
                        if (c.Scene >= 0) m.Met(c.Scene, (int)c.Kind, _t);
                        CountGap($"{c.Kind}:{c.Variant}");
                        m.StartGap((float)_mrnd.NextDouble(), PhaseNow());
                        Log.Info($"moments: {(met ? "met" : "rode past")} {c.Kind}:{c.Variant} (closest {c.ClosestApproach:F0} m); next gap {m.GapTarget:F0} riding s");
                        Current = null;
                        _behind.Add(c);
                    }
                    else if (m.Clock - c.BuiltAt > StaleRidingSeconds || (d > MomentRules.StageMax + 400f && HiddenAt(c.At)))
                    {
                        if (HiddenAt(c.At))
                        {
                            MomentsMissed++;
                            Log.Info($"moments: {c.Kind}:{c.Variant} missed ({d:F0} m off); the gap runs on");
                            Remove();
                        }
                    }
                    return;
                }
            }
            if (Current != null || Busy() || !onRoad) return;
            if (incident == "waiting" || incident == "met" || _t < _mNextStage) return;
            if (!Stage(me, p, road, along, dir)) _mNextStage = _t + 2f;   // nothing could be staged: look again in 2 s, from farther on
        }

        private void CountGap(string id)
        {
            MomentRules m = Moments;
            if (_mLastCountedClock >= 0f)
            {
                if (MomentGaps.Count >= 256) MomentGaps.RemoveAt(0);
                MomentGaps.Add(m.Clock - _mLastCountedClock);
            }
            _mLastCountedClock = m.Clock;
            if (MomentIds.Count >= 256) MomentIds.RemoveAt(0);
            MomentIds.Add(id);
        }

        // ---------------------------------------------------------------- staging the next moment

        private bool Stage(Agent me, Vec2 p, int road, float along, int dir)
        {
            MomentRules m = Moments;
            float ahead = m.StageDistance();
            Vec2 spot = default, fade = default;
            int sRoad = -1, sDir = 1, fRoad = -1, fDir = 1;
            float sAlong = 0f, fAlong = 0f;
            bool hidden = false, faded = false;
            for (float k = ahead; k <= ahead + SearchReach; k += SearchStep)
            {
                if (!Roads.Walk(road, along, dir, k, out int r2, out float a2, out int d2)) break;
                if (a2 < JunctionClear || a2 > Roads.Length(r2) - JunctionClear) continue;
                Vec2 q = Roads.PointAt(r2, a2, out _);
                float dq = (q - p).Length;
                if (dq < HoldMetres || NearSettlement(q, FromSettlement) != null) continue;
                if (HiddenAt(q)) { spot = q; sRoad = r2; sAlong = a2; sDir = d2; hidden = true; break; }
                if (!faded && dq >= FadeMin) { fade = q; fRoad = r2; fAlong = a2; fDir = d2; faded = true; }
            }
            if (!hidden && !faded)
            {
                NoneLog($"no point {ahead:F0}-{ahead + SearchReach:F0} m ahead (a road's end, junctions or settlements)");
                return false;
            }
            Vec2 at = hidden ? spot : fade;
            Dictionary<Kind, float> w = Weights(at, false);
            int phase = PhaseNow(), weather = WeatherAt(at), n = 0;
            if (w != null)
            {
                for (int i = 0; i < Catalogue.Length; i++)
                {
                    MomentRow row = Catalogue[i];
                    if (!MomentBuilt[(int)row.Kind] || (!hidden && row.Props)) continue;
                    if (!MomentRules.Fits(row.Phases, phase, row.Weather, weather)) continue;
                    if (!w.TryGetValue(row.Kind, out float kw) || kw <= 0f) continue;
                    _cScene[n] = i;
                    _cKind[n] = (int)row.Kind;
                    _cWeight[n] = kw / Math.Max(1, KindVariants[(int)row.Kind]);
                    n++;
                }
            }
            int pick = m.Choose(_cScene, _cKind, _cWeight, n, _t, (float)_mrnd.NextDouble());
            if (pick < 0)
            {
                NoneLog($"nothing caused and allowed at ({at.x:F0},{at.y:F0}) ({n} candidates, phase {phase}, weather {weather}, {(hidden ? "hidden" : "fade")})");
                return false;
            }
            MomentRow chosen = Catalogue[_cScene[pick]];
            Live l = Build(chosen.Kind, hidden ? sRoad : fRoad, hidden ? sAlong : fAlong, -(hidden ? sDir : fDir), new Random(_mrnd.Next()));
            if (l == null) return false;
            l.Scene = _cScene[pick];
            l.Variant = chosen.Variant;
            l.BuiltAt = m.Clock;
            MomentsStaged++;
            if (!hidden)
            {
                MomentsFaded++;
                foreach (Agent a in l.People) { try { if (a.IsActive()) a.FadeIn(); } catch (Exception) { } }
            }
            Log.Info($"moments: staged {chosen.Kind}:{chosen.Variant} {(at - p).Length:F0} m ahead ({(hidden ? "out of sight" : "faded in")}); gap left {m.GapLeft:F0} of {m.GapTarget:F0} riding s, mean {m.MeanSpeed:F1} m/s, clock {m.Clock:F0}");
            return true;
        }

        private void NoneLog(string why)
        {
            MomentsNone++;
            if (_t - _mNoneLogged < 30f) return;
            _mNoneLogged = _t;
            Log.Info($"moments: {why}");
        }

        // ---------------------------------------------------------------- the R-147 kinds: causes and scenes

        /// <summary>The R-147 kinds' causes where the moment would stand (added to <see cref="Weights"/> with roadside_moments on).</summary>
        private void MomentWeights(Dictionary<Kind, float> w, Vec2 spot, bool day, Settlement near, HappeningsBehavior hb)
        {
            try
            {
                if (BanditsNear(spot, 6000f) != null) w[Kind.Traveller] = 1.5f;                       // robbed on the road: bandits are about
                Settlement town = Nearest(spot, s => s.IsTown);
                if (town != null && (ScenePos(town) - spot).Length < 6000f) w[Kind.Pedlar] = 1f;     // a pedlar between the villages and his town
                bool war = AtWar(near);
                if (hb?.BattleNear(spot, 20000f, 48) != null) w[Kind.Messenger] = 2f;               // news of a battle rides out
                else if (war) w[Kind.Messenger] = 0.6f;                                             // a realm at war sends riders
                if (war) w[Kind.Beggar] = 0.8f;                                                     // war makes deserters
            }
            catch (Exception e)
            {
                Log.Info($"moments: weights: {e.GetType().Name}: {e.Message}");
            }
        }

        private static bool AtWar(Settlement near)
        {
            IFaction f = near?.MapFaction;
            if (f == null) return false;
            foreach (Kingdom k in Kingdom.All) if (k != f && f.IsAtWarWith(k)) return true;
            return false;
        }

        /// <summary>The nearest town, castle or village to a scene point (for the lines).</summary>
        internal static Settlement NearestPlace(Vec2 scene) => Nearest(scene);

        /// <summary>The nearest bandit party within <paramref name="metres"/> of a scene point (no allocation).</summary>
        internal static MobileParty BanditsNear(Vec2 scene, float metres)
        {
            MobileParty best = null;
            float bd = metres;
            foreach (MobileParty mp in MobileParty.AllBanditParties)
            {
                if (mp == null || !mp.IsActive || mp.MemberRoster.TotalManCount <= 0) continue;
                float d = (LivingWorld.MapToScene(mp.Position.ToVec2()) - scene).Length;
                if (d < bd) { bd = d; best = mp; }
            }
            return best;
        }

        /// <summary>The R-147 kinds' scenes (a row is drawn only once <see cref="MomentBuilt"/> says its kind is built).</summary>
        private void BuildMoment(Kind kind, Live l, Vec2 at, Random rnd, CultureObject culture, Vec2 side)
        {
            switch (kind)
            {
                case Kind.Traveller:
                {
                    // A traveller robbed on the road, sitting at its edge.
                    Agent man = Person(l, rnd.Next(2) == 0 ? culture.Townsman ?? culture.Villager : culture.Villager, at + side * 4f, false);
                    Pose(man, "act_dungeon_prisoner_sitting_ground_cycle");
                    break;
                }
                case Kind.Pedlar:
                {
                    // A pedlar and his mule, walking toward the player.
                    Person(l, culture.Townsman ?? culture.Villager, at + side * 0.8f, false);
                    Beast(l, "mule", at - Along(l, 2.5f) + side * 0.8f);
                    l.Goods = Goods(culture, rnd);
                    l.Speed = 1.1f;
                    break;
                }
                case Kind.Messenger:
                {
                    // A rider on the realm's business, riding hard toward the player; he reins in when the player is near.
                    Rider(l, culture, at + side * 0.5f);
                    l.Speed = 9f;
                    break;
                }
                case Kind.Beggar:
                {
                    // One deserter, his weapons gone, begging by the road.
                    Agent man = Person(l, culture.BasicTroop ?? culture.Villager, at + side * 4f, false);
                    Pose(man, "act_dungeon_prisoner_sitting_ground_cycle");
                    break;
                }
                default:
                    Log.Info($"moments: {kind} has no scene yet");
                    break;
            }
        }

        /// <summary>A mounted man of the culture (its noble line's horse where it has one, else a sumpter horse), no weapons.</summary>
        private Agent Rider(Live l, CultureObject culture, Vec2 p)
        {
            CharacterObject c = culture.Townsman ?? culture.Villager;
            Vec3 at = OnNavmesh(p);
            if (c == null || !at.IsValid) return null;
            try
            {
                Equipment eq = (c.RandomCivilianEquipment ?? c.FirstBattleEquipment).Clone();
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) eq[i] = EquipmentElement.Invalid;
                EquipmentElement horse = culture.EliteBasicTroop?.FirstBattleEquipment?[EquipmentIndex.Horse] ?? EquipmentElement.Invalid;
                if (horse.IsEmpty)
                {
                    ItemObject sumpter = MBObjectManager.Instance.GetObject<ItemObject>("sumpter_horse");
                    horse = sumpter != null ? new EquipmentElement(sumpter) : EquipmentElement.Invalid;
                }
                if (horse.IsEmpty) return Person(l, c, p, false);
                eq[EquipmentIndex.Horse] = horse;
                eq[EquipmentIndex.HorseHarness] = culture.EliteBasicTroop?.FirstBattleEquipment?[EquipmentIndex.HorseHarness] ?? EquipmentElement.Invalid;
                Vec2 dir = (Heading(l) * l.Dir).Normalized();
                if (!dir.IsNonZero()) dir = new Vec2(1f, 0f);
                var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c)).Equipment(eq).InitialPosition(in at).InitialDirection(in dir)
                    .NoHorses(false).Controller(AgentControllerType.AI);
                Agent a = Mission.SpawnAgent(data);
                if (a == null) return null;
                l.People.Add(a);
                _of[a] = l;
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"moments: the rider could not be spawned: {e.Message}");
                return null;
            }
        }
    }
}
