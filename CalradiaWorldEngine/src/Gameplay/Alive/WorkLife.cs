using System;
using CalradiaWorldEngine.Gameplay.World;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using SandBox;
using SandBox.Objects.AnimationPoints;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Visible work and life (ALIVE_WORLD 2; battle_settings alive_work). The world's settlement copies lost their
    /// AnimationPoint scripts in the bake, so the cast stood. Foundation A1, WorkPoints: for each settlement within
    /// <see cref="NearMetres"/> of the player, its work spots in use by <see cref="WorkCalendar"/> are instantiated again
    /// from their own native prefab at the frame the spot table keeps (the prefab carries the UsablePlace and its
    /// AnimationPoint: arrive, loop and hand items), and one of the settlement's people walks to each with an
    /// AgentNavigator and uses it. Off hours they stop, walk off and fade where nobody sees. Also:
    /// <list type="bullet">
    /// <item>children by day (≤ 6 a settlement): running after one another between the village's spots;</item>
    /// <item>carriers in towns by day (≤ 3): a load on the shoulder in the native carrying walk, spot to spot;</item>
    /// <item>a shepherd and a small flock per village: out to pasture at dawn, grazing, home at dusk.</item>
    /// </list>
    /// Nobody works in a looted village or a besieged settlement. Nothing appears or vanishes in view (PartyPresence's
    /// rule); budgets: ≤ 25 workers a village, ≤ 40 a town, ≤ 80 in all; ≤ 10 points placed a frame.
    /// A point whose AnimationPoint never takes its user gets the fallback: its loop played on the agent at the spot.
    /// </summary>
    public class WorkLife : MissionLogic
    {
        public const float NearMetres = 400f, DropMetres = 500f;
        public const int PerVillage = 25, PerTown = 40, Total = 80, PlacePerFrame = 10, ChildrenPer = 6, CarriersPer = 3, Sheep = 6, PerSite = 8;

        public static WorkLife Instance => Mission.Current?.GetMissionBehavior<WorkLife>();
        public static bool Enabled => BattleSettings.AliveWork;

        internal sealed class Point
        {
            public Spot Spot;
            public Labour Labour;
            public GameEntity Entity;
            public GameEntity Prop;   // work_props: a prop beside the worker (washing line, plough, hay cart)
            public UsableMachine Machine;
            public bool Failed;
            public Worker Worker;
            public string Loop => (Machine?.StandingPoints?.OfType<AnimationPoint>().FirstOrDefault())?.LoopStartAction ?? "";
            public string Hand => (Machine?.StandingPoints?.OfType<AnimationPoint>().FirstOrDefault())?.RightHandItem ?? "";
        }

        internal sealed class Worker
        {
            public Agent Agent;
            public Point Point;
            public bool Leaving, Fallback, Tried;
            public Vec3 Home;
            public float Since, NearSince = -1f, StillSince = -1f;
            public float Born;   // when he was sent (tests: a site's workers 45-220 m off after 150 s, run 20261108_071314)
            public float BestD = float.MaxValue, BestAt;   // his nearest yet to his point, and when (progress, not velocity)
        }

        internal sealed class Herd
        {
            public Agent Shepherd;
            public List<Agent> Flock = new List<Agent>();
            public Vec3 Fold, Pasture;
            public string Phase = "";
            public bool Leaving;
        }

        internal sealed class Place
        {
            public string Id;
            public Settlement Settlement;
            public List<Spot> Spots, Work, Homes;
            public Vec2 Centre;
            public float Reach;
            public readonly Dictionary<int, Point> Points = new Dictionary<int, Point>();
            public readonly List<Worker> Workers = new List<Worker>();
            public readonly List<Worker> Children = new List<Worker>();
            public readonly List<Worker> Carriers = new List<Worker>();
            public Herd Herd;
            public HashSet<int> Wanted = new HashSet<int>();
            public WorkSite Site;          // a countryside work site of the village (WorkSites), not the village itself
            public float NextSend;         // a site's workers set off one at a time
            public int Sent, Lost;         // workers sent here, and lost while still wanted (tests)
            public bool FarmHome;          // D158 (farm_yard_work): a farm yard site whose one home is its house door (Homes[0])
        }

        /// <summary>Countryside work sites with people now, and their workers (tests, reports).</summary>
        public int SitesNow => _places.Values.Count(p => p.Site != null);
        public int SiteWorkers => _places.Values.Where(p => p.Site != null).Sum(p => p.Workers.Count(w => !w.Leaving));

        private readonly Dictionary<string, Place> _places = new Dictionary<string, Place>();
        private readonly Queue<Point> _toPlace = new Queue<Point>();
        private readonly Random _rng = new Random(23);
        private float _timer, _t;
        private bool _wasOn, _wordsRead;

        // Tests and reports.
        public int PointsPlaced { get; private set; }
        public int PointsFailed { get; private set; }
        public int PointsSteep { get; private set; }   // worksite_slope: work spots refused on ground too steep for their props
        public int Spawned { get; private set; }
        public int FadedInView { get; private set; }
        public int FallbacksUsed { get; private set; }
        public int WorkersNow => _places.Values.Sum(p => p.Workers.Count(w => !w.Leaving));
        /// <summary>Every agent of ours alive: workers, children, carriers, shepherds and their flocks.</summary>
        public int OwnAgents => _places.Values.Sum(p => p.Workers.Concat(p.Children).Concat(p.Carriers).Count(w => w.Agent != null && w.Agent.IsActive())
                                                        + (p.Herd == null ? 0 : (p.Herd.Shepherd?.IsActive() == true ? 1 : 0) + p.Herd.Flock.Count(x => x.IsActive())));
        public int Working => _places.Values.Sum(p => p.Workers.Count(w => !w.Leaving && IsWorking(w)));
        /// <summary>Furlongs with people now, their workers, and the flocks out (field_work, pasture_flocks: tests and the once-a-minute report).</summary>
        public int FieldsNow => _places.Values.Count(p => p.Site != null && WorkSites.IsField(p.Site));
        public int FieldWorkers => _places.Values.Where(p => p.Site != null && WorkSites.IsField(p.Site)).Sum(p => p.Workers.Count(w => !w.Leaving));
        public int FlocksNow => LiveFlocks();
        private float _reportAt;

        internal IEnumerable<Place> Places => _places.Values;
        internal Place PlaceOf(string id) => _places.TryGetValue(id, out Place p) ? p : null;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            for (int i = 0; i < PlacePerFrame && _toPlace.Count > 0; i++) Instantiate(_toPlace.Dequeue());
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            try
            {
                Update();
            }
            catch (Exception e)
            {
                Log.Info($"alive: work life {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _timer = 5f;
            }
        }

        protected override void OnEndMission()
        {
            foreach (Place p in _places.Values.ToList()) Teardown(p, true);
            _places.Clear();
            base.OnEndMission();
        }

        private void Update()
        {
            if (!Enabled)
            {
                if (_wasOn) { foreach (Place p in _places.Values.ToList()) Teardown(p, false); _wasOn = false; Log.Info("alive: work life off"); }
                return;
            }
            Agent me = Mission.MainAgent;
            var table = AliveSpots.Table(Mission);
            if (me == null || table == null) return;
            if (!_wordsRead) { _wordsRead = true; WorkCalendar.ReadRunWords(); }
            if (!_wasOn) { _wasOn = true; Log.Info($"alive: work life on -- {WorkCalendar.Season}, day {WorkCalendar.DayOfSeason + 1}, {WorkCalendar.Hour:F1} h"); }
            Vec2 here = me.Position.AsVec2;
            // The settlements near: their spots' reach within NearMetres of the player.
            var near = new List<(Place Place, float D)>();
            foreach (var kv in table)
            {
                var (centre, reach) = AliveSpots.Of(kv.Key, kv.Value);
                float d = (centre - here).Length - reach;
                _places.TryGetValue(kv.Key, out Place had);
                if (had != null && d > DropMetres) { Teardown(had, false); continue; }
                if (had == null && d > NearMetres) continue;
                if (had == null)
                {
                    Settlement s = Settlement.Find(kv.Key);
                    if (s == null || !(s.IsVillage || s.IsTown || s.IsCastle)) continue;
                    had = _places[kv.Key] = new Place
                    {
                        Id = kv.Key, Settlement = s, Spots = kv.Value, Centre = centre, Reach = reach,
                        Work = kv.Value.Where(x => x.Set == x.Name && WorkCalendar.IsWork(x.Set)).ToList(),
                        Homes = kv.Value.Where(x => !WorkCalendar.IsWork(x.Set) && (x.Name.StartsWith("sp_npc") || x.Name == "sp_common")).ToList(),
                    };
                    if (had.Homes.Count == 0) had.Homes = kv.Value;
                }
                near.Add((had, d));
            }
            Sites(table, here, near);
            int budget = Total;
            foreach (var (p, d) in near.OrderBy(x => x.D))
            {
                budget -= Plan(p, me, budget);
                if (p.Site == null) Life(p, me);
            }
            // (R-121 week 5: once a minute while a slice switch is on, what the run can be read by)
            if ((BattleSettings.FieldWork || BattleSettings.PastureFlocks) && _t - _reportAt >= 60f)
            {
                _reportAt = _t;
                Log.Info($"alive: slice people: {FieldsNow} furlongs staffed, {FieldWorkers} furlong workers, {Working} at work in all, {LiveFlocks()} flocks out, {OwnAgents} agents of ours; hour {WorkCalendar.Hour:F1}, {WorkCalendar.Season} day {WorkCalendar.DayOfSeason + 1}" +
                         (_landPlan != null ? $"; land plan: {_planNow} of the scene's {_planFields} planned furlongs at work now (day {PlanDay} of the year), nearest staffed {string.Join(" ", _planStaffed)}" : ""));
            }
        }

        // Furlongs near the player, and the nearest FieldsNear of them (reused every second: no allocation).
        private readonly List<KeyValuePair<string, float>> _fieldDist = new List<KeyValuePair<string, float>>();
        private readonly HashSet<string> _staffed = new HashSet<string>();

        // field_work_plan: S5's land plan (land_work_<scene>.tsv), read once a scene; what it says now, for the report line.
        private LandWorkPlan _landPlan;
        private string _landPlanScene;
        private int _planNow, _planFields;
        private readonly List<string> _planStaffed = new List<string>();

        private static int PlanDay => LandWorkPlan.DayOfYear((int)WorkCalendar.Season, WorkCalendar.DayOfSeason);

        /// <summary>The land plan of this scene with field_work and field_work_plan on; null otherwise or without the file (field work then keeps the calendar and the crop table).</summary>
        private LandWorkPlan LandPlan()
        {
            if (!BattleSettings.FieldWork || !BattleSettings.FieldWorkPlan) return null;
            if (_landPlanScene == Mission.SceneName) return _landPlan;
            _landPlanScene = Mission.SceneName;
            _landPlan = null;
            string path = System.IO.Path.Combine(WorldData.Root, $"land_work_{Mission.SceneName}.tsv");
            if (!System.IO.File.Exists(path)) { Log.Info($"alive: field_work_plan: no land_work_{Mission.SceneName}.tsv -- field work keeps the calendar and the crops"); return null; }
            _landPlan = LandWorkPlan.Parse(System.IO.File.ReadLines(path));
            int fields = 0, planned = 0;
            foreach (WorkSite f in WorkSites.Of(Mission)) if (WorkSites.IsField(f)) { fields++; if (_landPlan.Has(f.Furlong)) planned++; }
            _planFields = planned;
            Log.Info($"alive: field_work_plan: {_landPlan.Rows} rows of work on {_landPlan.Furlongs} furlongs ({_landPlan.Bad} unreadable); {planned} of the scene's {fields} field sites have a plan, the rest lie idle");
            return _landPlan;
        }

        /// <summary>The countryside work sites near the player (WorkSites), each a place of its village: its work spots
        /// laid round it, its village's spots for homes (they walk out from there and back).</summary>
        private void Sites(Dictionary<string, List<Spot>> table, Vec2 here, List<(Place Place, float D)> near)
        {
            // Furlongs: only the nearest FieldsNear are staffed at once (24 workers by day: SARGOT_PEOPLE.md section 4); the others wait until the player is closer.
            bool fields = WorkSites.HasFields;
            if (fields)
            {
                _fieldDist.Clear();
                LandWorkPlan plan = LandPlan();
                int day = PlanDay;
                float hour = WorkCalendar.Hour;
                foreach (WorkSite f in WorkSites.Of(Mission))
                {
                    if (!WorkSites.IsField(f)) continue;
                    // field_work_plan: only a furlong the plan works now is a candidate (an idle one lies empty however near)
                    if (plan != null && !plan.Active(f.Furlong, day, hour, FieldRules.WorkersPerFurlong, out _, out _, out _, FieldRules.LandKind(f.Crop))) continue;
                    _fieldDist.Add(new KeyValuePair<string, float>(f.Id, (f.At.AsVec2 - here).Length - f.Radius));
                }
                FieldRules.Nearest(_fieldDist, FieldRules.FurlongsNear, _staffed);
                if (plan != null)
                {
                    _planNow = _fieldDist.Count;
                    _planStaffed.Clear();
                    foreach (WorkSite f in WorkSites.Of(Mission))
                        if (_staffed.Contains(f.Id) && plan.Active(f.Furlong, day, hour, FieldRules.WorkersPerFurlong, out int n_, out _, out string op_, FieldRules.LandKind(f.Crop)))
                            _planStaffed.Add($"{f.Furlong}{(FieldRules.PlanOnly(f.Crop) ? "/" + f.Crop : "")}:{n_}:{op_.Replace(' ', '_')}");
                }
            }
            foreach (WorkSite site in WorkSites.Of(Mission))
            {
                float d = (site.At.AsVec2 - here).Length - site.Radius;
                if (fields && WorkSites.IsField(site) && !_staffed.Contains(site.Id) && !_places.ContainsKey(site.Id)) continue;
                _places.TryGetValue(site.Id, out Place had);
                if (had != null && d > DropMetres) { Teardown(had, false); continue; }
                if (had == null && d > NearMetres) continue;
                if (had == null)
                {
                    string village = site.Village;
                    if (string.IsNullOrEmpty(village) || !table.ContainsKey(village))
                        village = table.Keys.Where(k => Settlement.Find(k)?.IsVillage == true)
                            .OrderBy(k => (AliveSpots.Of(k, table[k]).Centre - site.At.AsVec2).LengthSquared).FirstOrDefault();
                    Settlement s = village == null ? null : Settlement.Find(village);
                    if (s == null) continue;
                    List<Spot> work = WorkSites.Layout(Mission, site, village);
                    if (work.Count == 0) continue;   // (its ground not streamed yet: tried again next second)
                    List<Spot> homes = table[village].Where(x => !WorkCalendar.IsWork(x.Set) && (x.Name.StartsWith("sp_npc") || x.Name == "sp_common")).ToList();
                    bool farm = WorkSites.HasOwnHome(site);
                    if (farm)   // D158: the farm's people live at the farm: its one home is the house door
                        homes = new List<Spot> { new Spot { Settlement = village, Set = "farm_door", Name = "sp_common", At = site.Home, Facing = site.Facing, Index = 1_000_000 + site.Number * 32 + 31 } };
                    had = _places[site.Id] = new Place
                    {
                        Id = site.Id, Settlement = s, Site = site, Spots = work, Work = work, Centre = site.At.AsVec2, Reach = site.Radius,
                        Homes = homes.Count > 0 ? homes : table[village], FarmHome = farm,
                    };
                    Log.Info($"alive: {site.Kind} site {site.Number} of {s.Name}, {(site.At.AsVec2 - AliveSpots.Of(village, table[village]).Centre).Length:F0} m from it: {work.Count} spots");
                }
                near.Add((had, d));
            }
        }

        // ------------------------------------------------------------------ work

        private static float Thrift(Settlement s)
        {
            if (s.IsVillage) return MathF.Clamp(s.Village.Hearth / 500f, 0.5f, 1f);
            return s.Town != null ? MathF.Clamp(s.Town.Prosperity / 4000f, 0.5f, 1f) : 1f;
        }

        /// <summary>Why nobody works here now, or null.</summary>
        internal static string Idle(Settlement s)
        {
            if (s.IsUnderSiege) return "under siege";
            if (Sieges.SiegeAlarm.HandsIn(s) != null) return "the alarm";   // (R-146 siege_alarm_hands: they run for the gate)
            if (s.IsVillage && s.Village.VillageState != Village.VillageStates.Normal) return s.Village.VillageState.ToString();
            return null;
        }

        /// <summary>The spots in use now, and their workers: placed, sent, released. Returns the workers it keeps.</summary>
        private int Plan(Place p, Agent me, int budget)
        {
            Settlement s = p.Settlement;
            bool idle = Idle(s) != null;
            float thrift = Thrift(s);
            int cap = Math.Min(budget, p.FarmHome && FarmYardRules.IsFarmKind(p.Site.Kind) ? FarmYardRules.PerSite : p.Site != null ? FieldRules.Cap(WorkSites.IsField(p.Site), PerSite) : s.IsVillage ? PerVillage : PerTown);
            // field_work_plan: a furlong's people now and what they do are the land plan's (-1: no plan, the calendar and the crop table as before)
            int planPeople = -1;
            FieldTask planTask = FieldTask.Dig;
            LandWorkPlan lp = p.Site != null && WorkSites.IsField(p.Site) ? LandPlan() : null;
            if (lp != null)
            {
                lp.Active(p.Site.Furlong, PlanDay, WorkCalendar.Hour, FieldRules.WorkersPerFurlong, out planPeople, out planTask, out _, FieldRules.LandKind(p.Site.Crop));
                cap = Math.Min(cap, planPeople);
            }
            p.Wanted = new HashSet<int>(idle ? Enumerable.Empty<int>() : p.Work
                .Where(x => LabourOf(p, x, out Labour l) && !WorkCalendar.Stopped(l, s) && !Weather.RiverFloods.Blocks(x.At.AsVec2) && WorkCalendar.Drawn(x.Index, ShareOf(p, l, thrift, planPeople, planTask))
                            // (The visited town's own blacksmith works its anvil natively: People.UsablePoints.)
                            && !(l == Labour.Smith && BattleSettings.NativeBehaviours && People.SettlementPeople.VisitedId == s.StringId))
                .OrderBy(x => (x.At - me.Position).LengthSquared).Take(cap).Select(x => x.Index));
            // Off: stop, walk off, fade unseen.
            foreach (Worker w in p.Workers.ToList())
            {
                if (w.Agent == null || !w.Agent.IsActive()) { if (!w.Leaving) p.Lost++; Forget(p, w); continue; }
                if (!w.Leaving && !p.Wanted.Contains(w.Point.Spot.Index) && Leave(p, w)) continue;   // (taken by a KnockedOff handler)
                if (w.Leaving) { Away(p, w); continue; }
                Tend(w);
            }
            bool fight = OpenWorldCampaignContext.InPlayerFight;
            foreach (Spot spot in p.Work.Where(x => p.Wanted.Contains(x.Index)))
            {
                if (!p.Points.TryGetValue(spot.Index, out Point pt))
                {
                    LabourOf(p, spot, out Labour l);
                    p.Points[spot.Index] = pt = new Point { Spot = spot, Labour = l };
                    _toPlace.Enqueue(pt);
                    continue;
                }
                if (pt.Failed || pt.Machine == null || pt.Worker != null || fight) continue;
                if (p.Site != null) { if (_t < p.NextSend) continue; p.NextSend = _t + 3f + (float)_rng.NextDouble() * 5f; }
                Send(p, pt);
            }
            return p.Workers.Count(w => !w.Leaving);
        }

        /// <summary>A spot's labour: its prefab's, but a work site's spots (bar its rest) keep the site's working day.</summary>
        private static bool LabourOf(Place p, Spot x, out Labour l)
        {
            if (!WorkCalendar.Of(x.Set, out l)) return false;
            if (p.Site != null && l != Labour.Rest && !WorkSites.IsField(p.Site)) l = Labour.Site;   // (a furlong's spots keep their own labour and its season: field_work)
            return true;
        }

        /// <summary>The share of a spot's labour in use now: the calendar's times the village's thrift times the crop's season; with the land plan (planPeople >= 0) a furlong's digging or reaping spots work when
        /// the plan's operation asks for them and not otherwise (its people already count the village's hands), and its rest spot keeps the calendar's noon and evening.</summary>
        private static float ShareOf(Place p, Labour l, float thrift, int planPeople, FieldTask planTask)
        {
            if (planPeople >= 0 && l != Labour.Rest)
            {
                // a vine, olive, flax, garden or meadow row's spots are its kind's own (WorkSites.CropPrefabs): all of them while the plan has people there
                if (FieldRules.PlanOnly(p.Site?.Crop)) return planPeople > 0 ? 1f : 0f;
                return planPeople > 0 && l == (planTask == FieldTask.Harvest ? Labour.Harvest : Labour.Digging) ? 1f : 0f;
            }
            return WorkCalendar.Share(l) * (l == Labour.Rest ? 1f : thrift) * CropShareOf(p, l);
        }

        /// <summary>A furlong's crop narrows its labour's calendar (FieldRules.CropShare): spring corn is sown in spring, winter corn in autumn, a fallow ploughed in summer, every other site and spot is untouched (1).
        /// Digging stands for sowing, ploughing and hoeing; the harvest labour is the scythe, the pitchfork and the cart.</summary>
        private static float CropShareOf(Place p, Labour l)
        {
            if (p.Site == null || !WorkSites.IsField(p.Site) || l == Labour.Rest) return 1f;
            return FieldRules.CropShare(p.Site.Crop, l == Labour.Harvest ? FieldTask.Harvest : FieldTask.Dig, (int)WorkCalendar.Season, WorkCalendar.DayOfSeason);
        }

        /// <summary>worksite_slope (R-140, D137): a work spot's props (its children with no standing point: the barrel, the
        /// baskets) settled one by one onto the ground, each by the ground's rise between the spot and itself
        /// (WorkSiteGround.SettleChildren); false when the ground is too steep for them (the caller refuses the spot). The
        /// children that carry the worker's standing points are left where the prefab puts them.</summary>
        private bool SettleOnSlope(Point pt)
        {
            Scene scene = Mission.Scene;
            var kids = new List<GameEntity>();
            foreach (GameEntity ch in pt.Entity.GetChildren())
                if (ch.GetFirstScriptOfType<StandingPoint>() == null && !MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<StandingPoint>(ch).Any()) kids.Add(ch);
            if (kids.Count == 0) return true;
            float root = FineGround.Spot(scene, pt.Entity.GlobalPosition.AsVec2);
            var h = new float[kids.Count];
            var dz = new float[kids.Count];
            for (int i = 0; i < kids.Count; i++) h[i] = FineGround.Spot(scene, kids[i].GlobalPosition.AsVec2);
            if (!WorkSiteGround.SettleChildren(root, h, dz)) return false;
            for (int i = 0; i < kids.Count; i++)
            {
                if (dz[i] == 0f) continue;
                MatrixFrame g = kids[i].GetGlobalFrame();
                g.origin.z += dz[i];
                kids[i].SetGlobalFrame(g);
            }
            return true;
        }

        private void Instantiate(Point pt)
        {
            if (pt.Entity != null || pt.Failed) return;
            try
            {
                if (!GameEntity.PrefabExists(pt.Spot.Set)) { pt.Failed = true; PointsFailed++; Log.Info($"alive: no prefab {pt.Spot.Set}"); return; }
                MatrixFrame f = MatrixFrame.Identity;
                Vec2 face = pt.Spot.Facing.LengthSquared > 0.01f ? pt.Spot.Facing.Normalized() : new Vec2(0f, 1f);
                f.rotation.RotateAboutUp((float)Math.Atan2(-face.x, face.y));
                f.origin = pt.Spot.At;
                pt.Entity = GameEntity.Instantiate(Mission.Scene, pt.Spot.Set, f, true);
                pt.Machine = pt.Entity?.GetFirstScriptOfType<UsableMachine>();
                if (pt.Machine == null)
                {
                    pt.Failed = true;
                    PointsFailed++;
                    Log.Info($"alive: {pt.Spot.Set} at {pt.Spot.Settlement} has no usable machine once placed");
                    return;
                }
                if (BattleSettings.WorksiteSlope && pt.Spot.OnTerrain && !SettleOnSlope(pt))
                {
                    pt.Entity.Remove(0);
                    pt.Entity = null;
                    pt.Machine = null;
                    pt.Failed = true;
                    PointsSteep++;
                    return;
                }
                PointsPlaced++;
                if (BattleSettings.WorkProps) PlaceProp(pt, f, face);
            }
            catch (Exception e)
            {
                pt.Failed = true;
                PointsFailed++;
                Log.Info($"alive: placing {pt.Spot.Set} failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>work_props: what the work leaves about it, placed with the spot and gone with it: washing on a line, a plough in
        /// the field, a hay cart at the harvest. Native prefabs, only if they exist; the spot's own ground.</summary>
        private void PlaceProp(Point pt, MatrixFrame spot, Vec2 face)
        {
            try
            {
                string prefab;
                Vec2 right = face.RightVec(), back = -face;
                Vec2 off;
                switch (pt.Labour)
                {
                    case Labour.Laundry: prefab = "bd_cloth_hanging_a"; off = right * 2.4f; break;
                    case Labour.Digging: prefab = WorkCalendar.Season == CampaignTime.Seasons.Summer || WorkCalendar.Season == CampaignTime.Seasons.Winter ? null : "bd_plough_a"; off = back * 3f + right * 1f; break;
                    case Labour.Harvest: prefab = "bd_hay_cart_b"; off = back * 3.5f + right * 1.5f; break;
                    default: return;
                }
                if (prefab == null || !GameEntity.PrefabExists(prefab)) return;
                Vec2 at = pt.Spot.At.AsVec2 + off;
                var f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp((float)Math.Atan2(-face.x, face.y) + (pt.Labour == Labour.Laundry ? (float)Math.PI / 2f : 0f));
                f.origin = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true));
                if (Settlement.Find(pt.Spot.Settlement ?? "")?.IsVillage != true || !AlivePeople.Hidden(f.origin)) return;   // (villages only; nothing pops in view)
                pt.Prop = GameEntity.Instantiate(Mission.Scene, prefab, f);
            }
            catch (Exception e) { Log.Info($"alive: a work prop failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>One of the settlement's people to this point: from where nobody sees him appear (the point itself if it
        /// is out of view and on the navmesh, else the nearest unseen spot of the settlement on the navmesh within 150 m),
        /// walking there; <see cref="Tend"/> sets him to it on arrival. (Not the navigator's SetTarget: native
        /// IDetachment.AddAgent threw a NullReferenceException on every runtime point, standalone run 20261018_185703.)</summary>
        private void Send(Place p, Point pt)
        {
            if (p.FarmHome)
            {
                // D158: out of the farm's own door when nobody sees it, else already at work out of sight, else a moment later; never from the village
                Vec3 door = p.Homes[0].At;
                FarmYardRules.From fy = FarmYardRules.Start(AlivePeople.Hidden(door), OnMesh(door), AlivePeople.Hidden(pt.Spot.At), OnMesh(pt.Spot.At));
                if (fy == FarmYardRules.From.Wait) return;
                SendFrom(p, pt, fy == FarmYardRules.From.Door ? door : pt.Spot.At);
                return;
            }
            Vec3 from;
            // To a work site: from his village, out of a house nobody sees, walking the way to work. A village 500 m off is
            // 6 minutes at a walk and nobody is there when the player rides by (portal run 20261022_182003: 0 of 3 at work
            // after 60 s): from the nearest unseen navmesh point 70-260 m out on the line to the village, so they are seen
            // coming in along the way, not standing in a house.
            Spot village = p.Site == null ? null : p.Homes.Where(h => AlivePeople.Hidden(h.At) && OnMesh(h.At))
                .OrderBy(h => (h.At - pt.Spot.At).LengthSquared).FirstOrDefault();
            Vec3 along = Vec3.Invalid;
            if (village != null)
            {
                Vec2 dir = village.At.AsVec2 - pt.Spot.At.AsVec2;
                float span = dir.Length;
                dir = span > 1f ? dir * (1f / span) : new Vec2(1f, 0f);
                for (float d = 70f; d <= Math.Min(260f, span) && !along.IsValid; d += 30f)
                {
                    Vec2 q = pt.Spot.At.AsVec2 + dir * d;
                    if (Ambush.Hiding.OnNavmesh(Mission.Scene, q, out Vec3 g) && AlivePeople.Hidden(g) && Math.Abs(g.z - pt.Spot.At.z) < 12f) along = g;
                }
            }
            // (Run 20261108_084959, the test's state lines: with the player 45 m from a site nearly every point on that line is in
            // view, so workers set off from the village itself, 309-342 m out -- four minutes at a walk, and nobody at work
            // when the player came by. A site's day has been going since morning: a spot out of the player's sight is simply
            // worked already; else the nearest unseen navmesh point 50-200 m round the spot, any side; the village last.)
            Vec3 round = Vec3.Invalid;
            bool there = p.Site != null && AlivePeople.Hidden(pt.Spot.At) && OnMesh(pt.Spot.At);
            if (p.Site != null && !there && !along.IsValid)
            {
                for (float r = 50f; r <= 200f && !round.IsValid; r += r < 80f ? 30f : 40f)
                {
                    for (int k = 0; k < 8 && !round.IsValid; k++)
                    {
                        double b = k * Math.PI / 4.0 + r * 0.01;
                        Vec2 q = pt.Spot.At.AsVec2 + new Vec2((float)Math.Cos(b), (float)Math.Sin(b)) * r;
                        if (Ambush.Hiding.OnNavmesh(Mission.Scene, q, out Vec3 g) && AlivePeople.Hidden(g) && Math.Abs(g.z - pt.Spot.At.z) < 12f) round = g;
                    }
                }
            }
            if (there) from = pt.Spot.At;
            else if (along.IsValid) from = along;
            else if (round.IsValid) from = round;
            else if (village != null) from = village.At;
            else if (AlivePeople.Hidden(pt.Spot.At) && OnMesh(pt.Spot.At)) from = pt.Spot.At;
            else
            {
                Spot home = p.Homes.Where(h => (h.At - pt.Spot.At).LengthSquared < 150f * 150f && AlivePeople.Hidden(h.At) && OnMesh(h.At))
                    .OrderBy(h => (h.At - pt.Spot.At).LengthSquared).FirstOrDefault();
                if (home == null) return;   // a moment later, when the camera turns
                from = home.At;
            }
            SendFrom(p, pt, from);
        }

        private void SendFrom(Place p, Point pt, Vec3 from)
        {
            Agent a = AlivePeople.Spawn(Mission, p.Settlement, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, from), pt.Spot.Facing, p.Site != null,
                country: p.Site != null && BattleSettings.FieldWorkVillagers);
            if (a == null) return;
            Spawned++;
            p.Sent++;
            var w = new Worker { Agent = a, Point = pt, Home = from, Since = _t, Born = _t };
            pt.Worker = w;
            p.Workers.Add(w);
            Walk(a, pt.Spot.At);
        }

        private bool OnMesh(Vec3 at) => new WorldPosition(Mission.Scene, AlivePeople.Ground(Mission, at)).GetNavMesh() != UIntPtr.Zero;

        /// <summary>The point's place to stand (its AnimationPoint, else its first free standing point).</summary>
        private static StandingPoint PlaceToStand(Point pt) =>
            (StandingPoint)pt.Machine?.StandingPoints?.OfType<AnimationPoint>().FirstOrDefault(x => !x.HasUser)
            ?? pt.Machine?.StandingPoints?.FirstOrDefault(x => !x.HasUser);

        internal static bool IsWorking(Worker w) => w.Fallback || (w.Agent.IsActive() && w.Agent.CurrentlyUsedGameObject != null);

        /// <summary>A worker on his way or at work: within 1.5 m of the point (or 4 m and no nearer for 8 s: a point off
        /// the navmesh) he is set on it and uses it (Agent.UseGameObject: the AnimationPoint plays its arrive and loop and
        /// gives him its hand item through his navigator); if the point never takes him in 20 s, its loop is played on him
        /// (the fallback); if he never gets there in 120 s, he is sent again.</summary>
        private void Tend(Worker w)
        {
            if (IsWorking(w)) return;
            Agent a = w.Agent;
            float d = (a.Position.AsVec2 - w.Point.Spot.At.AsVec2).Length;
            if (d < 4f) { if (w.NearSince < 0f) w.NearSince = _t; }
            else w.NearSince = -1f;
            if (!w.Tried && (d < 1.5f || (w.NearSince >= 0f && _t - w.NearSince > 8f)))
            {
                w.Tried = true;
                StandingPoint sp = PlaceToStand(w.Point);
                try
                {
                    a.DisableScriptedMovement();
                    if (d > 0.5f) a.TeleportToPosition(w.Point.Spot.At);
                    a.LookDirection = w.Point.Spot.Facing.ToVec3();
                    if (sp != null && !sp.IsDisabledForAgent(a)) a.UseGameObject(sp);
                    else Log.Info($"alive: {w.Point.Spot.Set} at {w.Point.Spot.Settlement}: no standing point for its worker ({sp?.GetType().Name ?? "none"})");
                }
                catch (Exception e) { Log.Info($"alive: using {w.Point.Spot.Set} failed: {e.GetType().Name}: {e.Message}"); }
                w.NearSince = _t;
                return;
            }
            if (w.NearSince >= 0f && _t - w.NearSince > 20f)
            {
                string loop = w.Point.Loop;
                if (loop.Length > 0)
                {
                    try { if (a.CurrentlyUsedGameObject != null) a.StopUsingGameObject(false); } catch (Exception) { }
                    a.TeleportToPosition(w.Point.Spot.At);
                    a.LookDirection = w.Point.Spot.Facing.ToVec3();
                    a.SetActionChannel(0, ActionIndexCache.Create(loop), true);
                    string hand = w.Point.Hand;
                    if (hand.Length > 0 && GameEntity.PrefabExists(hand)) a.AddSynchedPrefabComponentToBone(hand, a.Monster.MainHandItemBoneIndex);
                    w.Fallback = true;
                    FallbacksUsed++;
                    Log.Info($"alive: {w.Point.Spot.Set} at {w.Point.Spot.Settlement} never took its user -- its loop {loop} played on him");
                }
                return;
            }
            // Walking and getting nowhere (run 20261108_084959: the quarry's two at 1.3 m/s, 42 m off their spots for two minutes
            // and off the navmesh -- pressed against ground the 32 m grid navmesh calls walkable and agents can't climb): no 2 m of
            // progress in 15 s and nobody sees him or his spot -> he is put at it; after 45 s, put there anyway.
            if (d > 4f)
            {
                if (d < w.BestD - 2f) { w.BestD = d; w.BestAt = _t; }
                // pop_view_props (D122): never put there in plain view -- the old 45 s "anyway" was a 77 m jump the audit watched.
                else if (_t - w.BestAt > 15f && (BattleSettings.PopViewProps
                             ? Logic.PopWaitRules.MayPutWorker(AlivePeople.Hidden(a.Position), AlivePeople.Hidden(w.Point.Spot.At))
                             : (AlivePeople.Hidden(a.Position) && AlivePeople.Hidden(w.Point.Spot.At)) || _t - w.BestAt > 45f))
                {
                    NoProgressMoves++;
                    if (NoProgressMoves <= 5) Log.Info($"alive: a worker of {w.Point.Spot.Set} at {w.Point.Spot.Settlement} made no headway in {_t - w.BestAt:F0} s, {d:F0} m off " +
                                                       $"(on the navmesh {OnMesh(a.Position)}, velocity {a.Velocity.AsVec2.Length:F2}) -- put at his point");
                    if (PopIn.PopLog.On)
                    {
                        PopIn.PopLog.Event("worker put", false, a.Position, PopIn.PopLog.ManHeight(false), 0.4f, 0f);
                        PopIn.PopLog.Event("worker put", true, w.Point.Spot.At, PopIn.PopLog.ManHeight(false), 0.4f, 0f);
                    }
                    try { a.TeleportToPosition(w.Point.Spot.At); } catch (Exception) { }
                    w.BestD = 0f;
                    w.BestAt = _t;
                    return;
                }
            }
            // Standing still far from his point: sent again after 6 s, not 120 (run 20261107_223109: workers 46-249 m off region one's
            // mine, vines and quarry, each with a walk to the site, had not moved in 150 s -- something drops the scripted walk).
            if (d > 4f && a.MovementVelocity.Length < 0.2f)
            {
                if (w.StillSince < 0f) w.StillSince = _t;
                else if (_t - w.StillSince > 6f)
                {
                    w.StillSince = _t;
                    StillResends++;
                    if (StillResends <= 5) Log.Info($"alive: a worker of {w.Point.Spot.Set} at {w.Point.Spot.Settlement} stood {d:F0} m off his point -- sent again (controller {a.Controller}, using {a.CurrentlyUsedGameObject?.GetType().Name ?? "nothing"}, scripted {a.GetScriptedFlags()})");
                    Walk(a, w.Point.Spot.At);
                }
                return;
            }
            w.StillSince = -1f;
            if (_t - w.Since > 120f && d > 4f)
            {
                w.Since = _t;
                Walk(a, w.Point.Spot.At);   // once more
            }
        }

        /// <summary>Workers standing still far from their point and sent again (tests, logs).</summary>
        public static int StillResends { get; private set; }
        /// <summary>Workers who walked without getting nearer and were put at their point (tests, logs).</summary>
        public static int NoProgressMoves { get; private set; }

        /// <summary>D161 (R-144 evening life): raised when an off-hours worker has stopped work, just before he walks off to
        /// fade, with the worker and the home spot he is heading for. A handler that returns true takes the agent: WorkLife
        /// drops him from its lists and neither walks nor fades him; from then the handler owns him (moving him, and fading or
        /// removing him when done, including at mission end). Handlers are asked in subscription order; the first true wins.
        /// No subscriber (evening_life=0): no change. Once per worker per working day, not per tick.</summary>
        public static event Func<Agent, Vec3, bool> KnockedOff;

        private static bool TakenOff(Agent a, Vec3 home)
        {
            Func<Agent, Vec3, bool> h = KnockedOff;
            if (h == null) return false;
            foreach (Func<Agent, Vec3, bool> f in h.GetInvocationList())
            {
                try { if (f(a, home)) return true; }
                catch (Exception e) { Log.Info("alive: KnockedOff handler threw: " + e.Message); }
            }
            return false;
        }

        /// <summary>Off work: he stops (the point's leave action), and walks to the nearest spot of the settlement out of
        /// the player's sight, then fades there. True when a KnockedOff handler took him instead (he is then forgotten).</summary>
        private bool Leave(Place p, Worker w)
        {
            w.Leaving = true;
            if (w.Point != null && w.Point.Worker == w) w.Point.Worker = null;
            Agent a = w.Agent;
            try
            {
                if (a.CurrentlyUsedGameObject != null) a.StopUsingGameObject(true);
                if (w.Fallback) a.SetActionChannel(0, ActionIndexCache.act_none, true);
            }
            catch (Exception) { }
            Vec3 home = Exit(p, a.Position);
            Settlement alarm = Sieges.SiegeAlarm.HandsIn(p.Settlement);
            if (alarm == null && TakenOff(a, home)) { Forget(p, w); return true; }   // R-144 D161; a siege alarm (R-146) comes first
            Off(p, a);   // R-146: home, or the gate on a siege alarm
            w.Since = _t;
            return false;
        }

        /// <summary>Off home, out of view -- or, on a siege alarm (R-146), at a run for the fortification's gate.</summary>
        private void Off(Place p, Agent a)
        {
            Settlement f = Sieges.SiegeAlarm.HandsIn(p.Settlement);
            Vec3 refuge = f != null ? Sieges.SiegeAlarm.Refuge(f) : Vec3.Invalid;
            if (refuge.IsValid) Walk(a, refuge, true);
            else Walk(a, Exit(p, a.Position));
        }

        private Vec3 Exit(Place p, Vec3 from)
        {
            if (p.FarmHome) return p.Homes[0].At;   // D158: home is the door
            Spot s = p.Homes.Where(h => AlivePeople.Hidden(h.At) && (h.At - from).LengthSquared > 15f * 15f).OrderBy(h => (h.At - from).LengthSquared).FirstOrDefault()
                     ?? p.Homes.OrderByDescending(h => (h.At.AsVec2 - (Mission.MainAgent?.Position.AsVec2 ?? from.AsVec2)).LengthSquared).FirstOrDefault();
            return s?.At ?? from;
        }

        /// <summary>One leaving: fades once out of view; re-routed every 30 s to a spot out of view.</summary>
        private void Away(Place p, Worker w)
        {
            Agent a = w.Agent;
            if (p.FarmHome ? FarmYardRules.GoneIn((a.Position - p.Homes[0].At).Length, AlivePeople.Hidden(a.Position)) : AlivePeople.Hidden(a.Position))
            {
                PopIn.PopLog.FadeOut("field gang", a, false, true);
                Forget(p, w);
                return;
            }
            Settlement refuge = Sieges.SiegeAlarm.HandsIn(p.Settlement);
            if (refuge != null) Sieges.SiegeAlarm.Refuge(refuge);   // (a hand still out: the gates wait for them)
            if (_t - w.Since > 30f) { w.Since = _t; Off(p, a); }
        }

        private void Walk(Agent a, Vec3 to, bool run = false)
        {
            var wp = new WorldPosition(Mission.Scene, AlivePeople.Ground(Mission, to));
            a.SetMaximumSpeedLimit(run ? -1f : 1.3f, false);
            a.SetScriptedPosition(ref wp, false);
        }

        private static void Forget(Place p, Worker w)
        {
            p.Workers.Remove(w);
            p.Children.Remove(w);
            p.Carriers.Remove(w);
            if (w.Point != null && w.Point.Worker == w) w.Point.Worker = null;
        }

        /// <summary>The settlement gone from near the player: its people and points go (beyond 400 m nobody sees them).</summary>
        private void Teardown(Place p, bool ending)
        {
            foreach (Worker w in p.Workers.Concat(p.Children).Concat(p.Carriers).ToList()) Drop(w.Agent, ending);
            if (p.Herd != null) { Drop(p.Herd.Shepherd, ending); foreach (Agent s in p.Herd.Flock) Drop(s, ending); }
            foreach (Point pt in p.Points.Values)
            {
                try { pt.Entity?.Remove(0); } catch (Exception) { }
                try { pt.Prop?.Remove(0); } catch (Exception) { }
                pt.Entity = null;
                pt.Prop = null;
                pt.Machine = null;
            }
            _places.Remove(p.Id);
        }

        private void Drop(Agent a, bool ending)
        {
            if (a == null || !a.IsActive()) return;
            if (!ending && !AlivePeople.Hidden(a.Position)) FadedInView++;
            try
            {
                if (a.CurrentlyUsedGameObject != null) a.StopUsingGameObject(false);
                PopIn.PopLog.FadeOut(a.IsHuman ? "field gang" : "flock", a, true, true, a.IsHuman ? 0f : 0.9f);
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ children, carriers, the herd

        private void Life(Place p, Agent me)
        {
            float h = WorkCalendar.Hour;
            bool idle = Idle(p.Settlement) != null || OpenWorldCampaignContext.InPlayerFight;
            bool day = h >= 8f && h < 18f;
            // (Children keep indoors in rain and snow: child_play.)
            Crowd(p, p.Children, idle || !day || ChildPlay.Indoors(p.Settlement) ? 0 : Math.Min(ChildrenPer, 2 + p.Homes.Count / 25), AlivePeople.Kind.Child, true);
            // (A market-day morning: twice the carters, the stalls being stocked.)
            int carters = CarriersPer * (BattleSettings.WorkRules && h < 12f && Gameplay.Festivals.Festivals.IsMarketDay(p.Settlement) ? 2 : 1);
            Crowd(p, p.Carriers, idle || !(h >= 7f && h < 18f) || !p.Settlement.IsTown ? 0 : carters, AlivePeople.Kind.Carrier, false);
            if (p.Settlement.IsVillage) Shepherd(p, h, idle);
        }

        /// <summary>Children and carriers: topped up to want from spots out of view, each walking (children: running, the
        /// second of each pair after the first) between the settlement's spots; over want, they walk off and fade.</summary>
        private void Crowd(Place p, List<Worker> list, int want, AlivePeople.Kind kind, bool chase)
        {
            foreach (Worker w in list.ToList())
            {
                if (w.Agent == null || !w.Agent.IsActive()) { list.Remove(w); continue; }
                if (w.Leaving) { if (AlivePeople.Hidden(w.Agent.Position)) { PopIn.PopLog.FadeOut("field gang", w.Agent, false, true); list.Remove(w); } else if (_t - w.Since > 30f) { w.Since = _t; Off(p, w.Agent); } }
            }
            var live = list.Where(w => !w.Leaving).ToList();
            for (int i = want; i < live.Count; i++) { live[i].Leaving = true; live[i].Since = _t; Off(p, live[i].Agent); }
            if (live.Count < want)
            {
                Spot from = p.Homes.Where(x => AlivePeople.Hidden(x.At)).OrderBy(_ => _rng.Next()).FirstOrDefault();
                if (from != null)
                {
                    Agent a = AlivePeople.Spawn(Mission, p.Settlement, kind, AlivePeople.Ground(Mission, from.At), from.Facing);
                    if (a != null) { Spawned++; list.Add(new Worker { Agent = a, Home = from.At, Since = _t - 100f }); }
                }
            }
            live = list.Where(w => !w.Leaving).ToList();
            for (int i = 0; i < live.Count; i++)
            {
                Worker w = live[i];
                if (chase && i % 2 == 1 && live[i - 1].Agent.IsActive())
                {
                    Walk(w.Agent, live[i - 1].Agent.Position, true);   // after the other one
                    continue;
                }
                bool there = (w.Agent.Position.AsVec2 - w.Home.AsVec2).Length < 2.5f;
                // Stopped short (a wall, a stall, a spot the navmesh cannot reach): on to another one after 8 s, not 45
                // (playtest 2026-10-21: a carrier with his rug stood facing a wall).
                bool stalled = !there && _t - w.Since > 8f && w.Agent.MovementVelocity.LengthSquared < 0.01f;
                if (there || stalled || _t - w.Since > 45f)
                {
                    if (there && _t - w.Since < (chase ? 3f : 6f)) continue;   // a moment at each
                    Spot next = p.Homes.Where(x => { float d = (x.At - w.Agent.Position).Length; return d > 20f && d < (chase ? 60f : 140f); })
                        .OrderBy(_ => _rng.Next()).FirstOrDefault();
                    if (next == null) continue;
                    w.Home = next.At;
                    w.Since = _t;
                    Walk(w.Agent, next.At, chase);
                }
            }
        }

        /// <summary>The village's flock: out to pasture at dawn (5-8 h), grazing there by day, home at dusk (17-20 h), with
        /// one shepherd walking behind it in the native staff walk. Nobody at night. (Where Gameplay/Wildlife's village
        /// herds are built, a merge should give them this shepherd instead of a second flock.)</summary>
        private void Shepherd(Place p, float h, bool idle)
        {
            string phase = idle || h < 5f || h >= 20f ? "" : h < 8f ? "out" : h < 17f ? "graze" : "home";
            bool seasons = BattleSettings.PastureFlocks && BattleSettings.PastureFlocksSeasons;
            int season = seasons ? Wildlife.LivestockClock.SeasonOf(WorkCalendar.Season) : 0;
            if (seasons && !idle)
            {
                // R-145 pasture_flocks_seasons: the flock's day by the season (summer 05-19.5, winter 08.5-16, a walk an hour each way)
                switch (Wildlife.LivestockRules.At("sheep", h, season))
                {
                    case Wildlife.LivestockRules.State.Going: phase = "out"; break;
                    case Wildlife.LivestockRules.State.Out: phase = "graze"; break;
                    case Wildlife.LivestockRules.State.Coming: phase = "home"; break;
                    default: phase = ""; break;
                }
            }
            Herd herd = p.Herd;
            if (herd != null && (herd.Shepherd == null || !herd.Shepherd.IsActive())) { foreach (Agent s in herd.Flock) Drop(s, false); p.Herd = herd = null; }
            if (herd == null)
            {
                if (phase == "") return;
                if (BattleSettings.PastureFlocks && !PastureRules.MayStart(LiveFlocks())) return;   // (pasture_flocks: at most 3 flocks out round the player)
                herd = new Herd { Fold = Fold(p) };
                herd.Pasture = Pasture(p, herd.Fold);
                Vec3 start = phase == "out" ? herd.Fold : herd.Pasture;
                if (!AlivePeople.Hidden(start)) return;
                herd.Shepherd = AlivePeople.Spawn(Mission, p.Settlement, AlivePeople.Kind.Herder, AlivePeople.Ground(Mission, start), (herd.Pasture - herd.Fold).AsVec2);
                if (herd.Shepherd == null) return;
                Spawned++;
                ItemObject sheep = MBObjectManager.Instance.GetObject<ItemObject>("sheep");
                for (int i = 0; sheep != null && i < Sheep; i++)
                {
                    Vec3 at = AlivePeople.Ground(Mission, start + new Vec3((i % 3 - 1) * 1.6f, 3f + i / 3 * 1.8f, 0f));
                    Vec2 dir = (herd.Pasture - herd.Fold).AsVec2.Normalized();
                    Agent s = Mission.SpawnMonster(new EquipmentElement(sheep), EquipmentElement.Invalid, in at, in dir);
                    if (s != null) { herd.Flock.Add(s); if (PopIn.PopLog.On) PopIn.PopLog.Came("flock", s, 0.9f); }
                }
                p.Herd = herd;
                Log.Info($"alive: {p.Settlement.Name}'s flock ({herd.Flock.Count}) and its shepherd -- {phase}, pasture {(herd.Pasture - herd.Fold).Length:F0} m out");
            }
            herd.Flock.RemoveAll(s => s == null || !s.IsActive());
            if (phase == "")
            {
                if (!herd.Leaving) { herd.Leaving = true; Walk(herd.Shepherd, herd.Fold); }
                if (AlivePeople.Hidden(herd.Shepherd.Position)) { PopIn.PopLog.FadeOut("field gang", herd.Shepherd, false, true); foreach (Agent s in herd.Flock) PopIn.PopLog.FadeOut("flock", s, false, true, 0.9f); p.Herd = null; }
                return;
            }
            herd.Phase = phase;
            Vec3 goal = phase == "home" ? herd.Fold : herd.Pasture;
            Agent sh = herd.Shepherd;
            bool there = (sh.Position.AsVec2 - goal.AsVec2).Length < 8f;
            // Behind its hour and nobody watching (the player came by at noon): caught up out of sight, to where it should
            // be by now along its way (out 05-08, home 17-20; at pasture between) -- not straight to its goal (the flock of
            // 06:00 stood at pasture at once, standalone run 20261019_040007).
            Vec3 from = phase == "home" ? herd.Pasture : herd.Fold;
            float way = (goal - from).Length;
            float done = phase == "out" ? (h - 5f) / 3f : phase == "home" ? (h - 17f) / 3f : 1f;
            if (seasons)
            {
                float along = Wildlife.LivestockRules.Along("sheep", h, season);   // 0 at the fold .. 1 at pasture
                done = phase == "home" ? 1f - along : along;
            }
            float remainingDue = way * (1f - MathF.Clamp(done, 0f, 1f));
            Vec3 dueAt = from + (goal - from) * MathF.Clamp(done, 0f, 1f);
            if (!there && (sh.Position - goal).Length > remainingDue + 100f && AlivePeople.Hidden(sh.Position) && AlivePeople.Hidden(dueAt))
            {
                sh.TeleportToPosition(AlivePeople.Ground(Mission, dueAt));
                foreach (Agent s in herd.Flock) s.TeleportToPosition(AlivePeople.Ground(Mission, dueAt + new Vec3((float)_rng.NextDouble() * 8f - 4f, (float)_rng.NextDouble() * 8f - 4f, 0f)));
                there = (dueAt.AsVec2 - goal.AsVec2).Length < 8f;
            }
            if (!there) Walk(sh, goal);
            Vec2 ahead = (goal - sh.Position).AsVec2;
            ahead = ahead.LengthSquared > 1f ? ahead.Normalized() : new Vec2(0f, 1f);
            for (int i = 0; i < herd.Flock.Count; i++)
            {
                Agent s = herd.Flock[i];
                Vec3 to = there
                    ? goal + new Vec3((float)Math.Cos(i * 1.7f + _t * 0.05f) * 10f, (float)Math.Sin(i * 1.3f + _t * 0.04f) * 10f, 0f)   // grazing round the spot
                    : sh.Position + (ahead * (5f + i / 3 * 1.8f) + ahead.RightVec() * ((i % 3 - 1) * 1.6f)).ToVec3();   // driven ahead of him
                var wp = new WorldPosition(Mission.Scene, AlivePeople.Ground(Mission, to));
                s.SetScriptedPosition(ref wp, false);
            }
        }

        private Vec3 Fold(Place p) =>
            p.Homes.OrderBy(h => (h.At.AsVec2 - p.Centre).LengthSquared).FirstOrDefault()?.At ?? p.Spots[0].At;

        private int LiveFlocks()
        {
            int n = 0;
            foreach (Place q in _places.Values) if (q.Herd != null && q.Herd.Shepherd != null && q.Herd.Shepherd.IsActive()) n++;
            return n;
        }

        private float[] _pastureMetres = new float[64];
        private readonly List<WorkSite> _pastureRows = new List<WorkSite>();

        /// <summary>pasture_flocks: the pasture furlong of today, one of the nearest of this village's (or of no village's: R-122's castle rows) within 900 m of the fold; false when there is none (the old direction by hash is used).</summary>
        private bool PastureRow(Place p, Vec3 fold, out Vec3 at)
        {
            at = default;
            _pastureRows.Clear();
            string id = p.Settlement.StringId;
            foreach (WorkSite row in WorkSites.Pastures(Mission))
            {
                if (!string.IsNullOrEmpty(row.Village) && row.Village != id) continue;
                if (_pastureRows.Count == _pastureMetres.Length) Array.Resize(ref _pastureMetres, _pastureMetres.Length * 2);
                _pastureMetres[_pastureRows.Count] = (row.At.AsVec2 - fold.AsVec2).Length;
                _pastureRows.Add(row);
            }
            int pick = PastureRules.Pick(_pastureMetres, _pastureRows.Count, WorkCalendar.Day);
            if (BattleSettings.PastureFlocksSeasons)
            {
                // R-145: summer's high (farthest) pasture of the rotation, winter's nearest, spring and autumn the day's pick
                int kept = PastureRules.Kept(_pastureMetres, _pastureRows.Count);
                int dayRank = kept > 0 ? ((WorkCalendar.Day % kept) + kept) % kept : 0;
                pick = PastureRules.PickRank(_pastureMetres, _pastureRows.Count, Wildlife.LivestockRules.PastureRank(Wildlife.LivestockClock.SeasonOf(WorkCalendar.Season), kept, dayRank));
            }
            if (pick < 0) return false;
            WorkSite chosen = _pastureRows[pick];
            at = chosen.At;
            Log.Info($"alive: {p.Settlement.Name}'s flock grazes pasture {chosen.Number}, {_pastureMetres[pick]:F0} m from its fold (of {_pastureRows.Count} of its own)");
            return true;
        }

        /// <summary>Pasture: 200-300 m beyond the village's edge, the way its id's hash points, as far as the navmesh goes (with pasture_flocks, the village's pasture furlong of the day when it has one near).</summary>
        private Vec3 Pasture(Place p, Vec3 fold)
        {
            if (BattleSettings.PastureFlocks && PastureRow(p, fold, out Vec3 grazing)) return grazing;
            double ang = (p.Id.GetHashCode() & 0xffff) / 65536.0 * Math.PI * 2;
            Vec2 dir = new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang));
            for (int k = 0; k < 8; k++)
            {
                float r = k * MathF.PI / 4f;
                Vec2 d = new Vec2(dir.x * MathF.Cos(r) - dir.y * MathF.Sin(r), dir.x * MathF.Sin(r) + dir.y * MathF.Cos(r));
                Vec2 want = p.Centre + d * (p.Reach + 250f);
                var from = new WorldPosition(Mission.Scene, fold);
                Vec3 got = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, want);
                if (got.IsValid && (got.AsVec2 - p.Centre).Length > p.Reach + 100f) return got;
            }
            return fold + (dir * (p.Reach + 150f)).ToVec3();
        }

        // ------------------------------------------------------------------ tests

        internal IEnumerable<(Agent Agent, string Set, Labour Labour, string Loop, string Hand, bool Using, bool Fallback)> WorkersOf(string id) =>
            PlaceOf(id)?.Workers.Where(w => !w.Leaving && w.Agent.IsActive())
                .Select(w => (w.Agent, w.Point.Spot.Set, w.Point.Labour, w.Point.Loop, w.Point.Hand, IsWorking(w), w.Fallback))
            ?? Enumerable.Empty<(Agent, string, Labour, string, string, bool, bool)>();

        internal int LeavingOf(string id) => PlaceOf(id)?.Workers.Count(w => w.Leaving) ?? 0;

        /// <summary>Each worker of a place as a line: how far from his point and from where he set off, his age, what moves
        /// him (tests: a site's workers stood 45-220 m off after 150 s and the 6 s resend never logged, run 20261108_071314).</summary>
        internal IEnumerable<string> WorkerStates(string id)
        {
            Place p = PlaceOf(id);
            if (p == null) yield break;
            yield return $"sent {p.Sent}, lost while wanted {p.Lost}, resends after standing still {StillResends}, put at their point after no headway {NoProgressMoves} (all places)";
            foreach (Worker w in p.Workers)
            {
                Agent a = w.Agent;
                if (a == null || !a.IsActive()) { yield return "worker gone"; continue; }
                string state;
                try
                {
                    state = $"velocity {a.Velocity.AsVec2.Length:F2} m/s, movement {a.MovementVelocity.Length:F2}, controller {a.Controller}, " +
                            $"scripted {a.GetScriptedFlags()}, using {a.CurrentlyUsedGameObject?.GetType().Name ?? "nothing"}, action {a.GetCurrentAction(0).GetName()}";
                }
                catch (Exception e) { state = $"state unreadable: {e.GetType().Name}"; }
                yield return $"worker {a.Index}: {(a.Position.AsVec2 - w.Point.Spot.At.AsVec2).Length:F0} m to his point, " +
                             $"{(a.Position.AsVec2 - w.Home.AsVec2).Length:F0} m from where he set off ({(w.Home.AsVec2 - w.Point.Spot.At.AsVec2).Length:F0} m out), " +
                             $"age {_t - w.Born:F0} s; leaving {w.Leaving}, tried {w.Tried}, near since {w.NearSince:F0}, still since {w.StillSince:F0}; {state}";
            }
        }
        internal Dictionary<Labour, int> WantedOf(string id)
        {
            Place p = PlaceOf(id);
            if (p == null) return new Dictionary<Labour, int>();
            return p.Work.Where(x => p.Wanted.Contains(x.Index)).GroupBy(x => { WorkCalendar.Of(x.Set, out Labour l); return l; }).ToDictionary(g => g.Key, g => g.Count());
        }
    }
}
