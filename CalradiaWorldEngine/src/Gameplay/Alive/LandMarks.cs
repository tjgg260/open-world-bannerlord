using System;
using CalradiaWorldEngine.Gameplay.World;
using System.Collections.Generic;
using System.IO;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// R-142 lasting marks on the land (tools/design/LASTING_MARKS.md; battle_settings land_marks and its pieces, all 0).
    /// "I ride back through the valley a season later: the wood by the mill is cut back to stumps with saplings coming, the field
    /// I passed green is harvested, the charcoal mound is smoking, the mine's spoil heap has grown, and the farm that burned in
    /// the raid is still black."
    /// The layer: the saved ledger of events (raids; LandMarksBehavior), the land plan's furlongs for this scene, and the day.
    /// Everything shown is worked out from those by LandMarksRules, so nothing but the events is saved and a cell streaming back
    /// shows the same state it left with.
    /// </summary>
    internal static class LandMarks
    {
        public static bool On => BattleSettings.LandMarks;
        public static bool Fields => On && BattleSettings.LandMarksFields;

        /// <summary>The ledger as the views read it (swapped whole, never edited in place).</summary>
        public static LandMarkIndex Index = LandMarkIndex.Empty;
        public static double EpochDays = -1;

        /// <summary>Bumped when the day or the ledger changes: CropCalendar re-reads its strips then.</summary>
        public static int Version { get; private set; }
        private static int _day = int.MinValue;

        internal static readonly bool WorldStateAll = WorldStatics.Register("LandMarks._furlongs", Clear, () => _furlongs?.Count ?? 0);

        private static Dictionary<string, Furlong> _furlongs;
        private static Dictionary<long, List<Furlong>> _byCell;
        private static string _scene;

        public static void Clear() { _furlongs = null; _byCell = null; _scene = null; Index = LandMarkIndex.Empty; EpochDays = -1; _day = int.MinValue; Version++; }

        public static void Published(LandMarkIndex idx, double epoch) { Index = idx ?? LandMarkIndex.Empty; EpochDays = epoch; Version++; }

        public static int Day => (int)Math.Floor(CampaignTime.Now.ToDays);
        public static int Season => (int)CampaignTime.Now.GetSeasonOfYear;
        public static int DayOfYear => LandWorkPlan.DayOfYear(Season, CampaignTime.Now.GetDayOfSeason);
        public static double DaysSinceEpoch => EpochDays < 0 ? 0 : CampaignTime.Now.ToDays - EpochDays;

        /// <summary>Called by CropCalendar's tick (every 30 s): a new day bumps the version.</summary>
        public static void TickDay()
        {
            if (Campaign.Current == null) return;
            int d = Day;
            if (d != _day) { _day = d; Version++; }
        }

        // ---------------------------------------------------------------- the furlongs of this scene

        private static void Load()
        {
            string scene = Mission.Current?.SceneName;
            if (scene == null || scene == _scene) return;
            _scene = scene;
            _furlongs = new Dictionary<string, Furlong>();
            _byCell = new Dictionary<long, List<Furlong>>();
            string path = Path.Combine(WorldData.Root, $"land_work_{scene}.tsv");
            if (!File.Exists(path)) { Log.Info($"land marks: no land_work_{scene}.tsv -- the fields keep the season's calendar"); return; }
            try { _furlongs = FurlongTable.Parse(File.ReadLines(path)); }
            catch (Exception ex) { Log.Info($"land marks: land_work_{scene}.tsv unreadable ({ex.Message}) -- the fields keep the season's calendar"); return; }
            int corn = 0;
            foreach (Furlong f in _furlongs.Values)
            {
                if (f.Sow.Count > 0 && f.Reap.Count > 0) corn++;
                long c = LandMarksRules.Cell(f.X, f.Y);
                if (!_byCell.TryGetValue(c, out var l)) _byCell[c] = l = new List<Furlong>();
                l.Add(f);
            }
            Log.Info($"land marks: {_furlongs.Count} furlongs from land_work_{scene}.tsv, {corn} sown and reaped by the plan");
        }

        /// <summary>The furlong a point lies in (its own disc), or null. A tag cwe_furlong_&lt;id&gt; on the strip wins (the builder's
        /// follow-up: strips merged a furlong at a time).</summary>
        public static Furlong FurlongAt(GameEntity e, Vec3 at)
        {
            Load();
            if (_furlongs == null || _furlongs.Count == 0) return null;
            if (e != null) try
            {
                foreach (string t in e.Tags)
                    if (t != null && t.StartsWith("cwe_furlong_", StringComparison.Ordinal) && _furlongs.TryGetValue(t.Substring(12), out Furlong tagged)) return tagged;
            }
            catch (Exception) { }
            Furlong best = null;
            float bestD = float.MaxValue;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (!_byCell.TryGetValue(LandMarksRules.Cell(at.x + dx * LandMarksRules.CellMetres, at.y + dy * LandMarksRules.CellMetres), out var l)) continue;
                    foreach (Furlong f in l)
                    {
                        float d = (new Vec2(f.X, f.Y) - at.AsVec2).Length;
                        if (d <= f.Radius && d < bestD) { bestD = d; best = f; }
                    }
                }
            return best;
        }

        /// <summary>The scene's furlongs (the test word's walk).</summary>
        public static IEnumerable<Furlong> All
        {
            get { Load(); return _furlongs != null ? (IEnumerable<Furlong>)_furlongs.Values : Array.Empty<Furlong>(); }
        }

        /// <summary>The look of a furlong today, with the share reaped; null leaves it to the season.</summary>
        public static FieldLook? LookOf(Furlong f, out float reaped)
        {
            reaped = 0f;
            if (f == null) return null;
            int burnedDoy = -1;
            double since = -1;
            LandMark raid = BattleSettings.LandMarksBurned && f.Village.Length > 0 ? Index.Of("raid", f.Village) : null;
            if (raid != null) { burnedDoy = (int)raid.Value; since = CampaignTime.Now.ToHours / 24.0 - raid.Hours / 24.0; }
            return LandMarksRules.FieldLookOn(f, DayOfYear, out reaped, burnedDoy, since);
        }

        // ---------------------------------------------------------------- state prefabs

        /// <summary>Shows the family's child for this state and hides its other state children; false if the entity is not a
        /// family with that state.</summary>
        public static bool Apply(GameEntity e, string prefab, MarkState s)
        {
            if (e == null || !LandMarksRules.ChildFor(prefab, s, out string show)) return false;
            var states = LandMarksRules.States[prefab];
            foreach (GameEntity ch in e.GetChildren())
            {
                string n = ch.Name;
                bool isState = false;
                foreach (string v in states.Values) if (v != null && v == n) { isState = true; break; }
                if (isState) ch.SetVisibilityExcludeParents(n == show);
            }
            return true;
        }
    }

    /// <summary>The ledger of lasting events, saved (cwe_land_marks): raids that burned standing corn, and the day the layer began
    /// (mines and spoil count from it).</summary>
    public sealed class LandMarksBehavior : CampaignBehaviorBase
    {
        private List<LandMark> _marks = new List<LandMark>();
        private double _epoch = -1;
        private string _saved = "";

        public static LandMarksBehavior Instance => Campaign.Current?.GetCampaignBehavior<LandMarksBehavior>();
        public IReadOnlyList<LandMark> Marks => _marks;

        public override void RegisterEvents()
        {
            CampaignEvents.RaidCompletedEvent.AddNonSerializedListener(this, OnRaid);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Daily);
        }

        public override void SyncData(IDataStore dataStore)
        {
            if (dataStore.IsSaving) _saved = LandMarksRules.Write(_epoch, _marks);
            dataStore.SyncData("cwe_land_marks", ref _saved);
            if (!dataStore.IsLoading) return;
            _marks = LandMarksRules.Trim(LandMarksRules.Parse(_saved, out _epoch), CampaignTime.Now.ToHours);
            Publish();
        }

        private void Daily()
        {
            if (!BattleSettings.LandMarks) return;
            if (_epoch < 0) _epoch = Math.Floor(CampaignTime.Now.ToDays);
            int n = _marks.Count;
            _marks = LandMarksRules.Trim(_marks, CampaignTime.Now.ToHours);
            if (n != _marks.Count) Log.Info($"land marks: {n - _marks.Count} marks out of date");
            Publish();
        }

        private void OnRaid(BattleSideEnum winner, RaidEventComponent raid)
        {
            try
            {
                if (!BattleSettings.LandMarks || !BattleSettings.LandMarksBurned) return;
                Settlement s = raid?.MapEventSettlement;
                if (winner != BattleSideEnum.Attacker || s?.Village == null) return;
                // X, Y: the campaign map position (the ledger cell only groups it; the fields find it by its village id).
                Note(new LandMark { Kind = "raid", Key = s.StringId, X = s.Position.ToVec2().x, Y = s.Position.ToVec2().y, Hours = CampaignTime.Now.ToHours, Value = LandMarks.DayOfYear });
                Log.Info($"land marks: {s.Name} raided on day {LandMarks.DayOfYear} of the year -- its standing corn burned till the next ploughing");
            }
            catch (Exception ex) { Log.Info("land marks: raid not noted: " + ex.Message); }
        }

        /// <summary>A lasting mark from any system (raids here; R-136 siege ditches and others later).</summary>
        public void Note(LandMark m)
        {
            if (_epoch < 0) _epoch = Math.Floor(CampaignTime.Now.ToDays);
            _marks.Add(m);
            _marks = LandMarksRules.Trim(_marks, CampaignTime.Now.ToHours);
            Publish();
        }

        private void Publish() => LandMarks.Published(new LandMarkIndex(_marks), _epoch);
    }

    /// <summary>
    /// The work sites' lasting marks (land_marks_kilns, land_marks_mines): PB's charcoal kiln at each charcoal burners' camp, going
    /// round stacked, burning and opened; PB's mine face at each mine, worked out and driven anew; and spoil heaps at mines and
    /// quarries that grow with the days worked. Each is placed when its site comes within 450 m and only out of the player's sight,
    /// and taken away beyond 700 m the same way (memory no-visible-pop-in-1127). State swaps are children shown and hidden.
    /// </summary>
    public sealed class LandMarksView : MissionLogic
    {
        public const float PlaceMetres = 450f, DropMetres = 700f;
        public const float SpoilMaxStep = 5f;   // (spot_fine_ground: a rock further off its heap's level than this stays as the pile sets it)
        public static readonly string[] SpoilPrefabs = { "nord_rock_pile_03", "nord_rock_pile_06", "nord_rock_pile_08", "nord_rock_pile_09", "nord_rock_pile_05_edge", "nord_rock_pile_07" };

        private sealed class Placed
        {
            public WorkSite Site;
            public string Prefab;
            public GameEntity Main;
            public readonly List<GameEntity> Spoil = new List<GameEntity>();
            public MarkState Shown = (MarkState)(-1);
        }

        private readonly Dictionary<string, Placed> _placed = new Dictionary<string, Placed>();
        private float _next;

        public int Kilns { get; private set; }
        public int Mines { get; private set; }
        public int SpoilHeaps { get; private set; }
        public static LandMarksView Instance => Mission.Current?.GetMissionBehavior<LandMarksView>();

        // ---- for the test word (play:land_marks); not per frame ----
        public GameEntity MainAt(string siteId) => _placed.TryGetValue(siteId, out Placed p) ? p.Main : null;
        public int SpoilAt(string siteId) => _placed.TryGetValue(siteId, out Placed p) ? p.Spoil.Count : 0;
        public MarkState? ShownAt(string siteId) => _placed.TryGetValue(siteId, out Placed p) && p.Shown != (MarkState)(-1) ? p.Shown : (MarkState?)null;
        public string Report() => $"{_placed.Count} sites marked, {Kilns} kilns, {Mines} mine faces, {SpoilHeaps} spoil heaps placed";
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if ((_next -= dt) > 0f) return;
            _next = 2f;
            try
            {
                Agent me = Mission.MainAgent;
                if (!LandMarks.On || (!BattleSettings.LandMarksKilns && !BattleSettings.LandMarksMines) || me == null || Campaign.Current == null) { DropAll(); return; }
                Vec2 here = me.Position.AsVec2;
                foreach (WorkSite s in WorkSites.Of(Mission))
                {
                    bool kiln = s.Kind == "charcoal" && BattleSettings.LandMarksKilns;
                    bool mine = (s.Kind == "mine" || s.Kind == "quarry") && BattleSettings.LandMarksMines;
                    if (!kiln && !mine) continue;
                    float d = (s.At.AsVec2 - here).Length;
                    _placed.TryGetValue(s.Id, out Placed p);
                    if (p == null)
                    {
                        if (d > PlaceMetres || !Hidden(s.At)) continue;
                        p = Place(s, kiln);
                        if (p == null) continue;
                        _placed[s.Id] = p;
                    }
                    else if (d > DropMetres && Hidden(s.At)) { Drop(p); _placed.Remove(s.Id); continue; }
                    Update(p, kiln);
                }
            }
            catch (Exception ex) { Log.Info("land marks: sites skipped: " + ex.Message); _next = 30f; }
        }

        private Placed Place(WorkSite s, bool kiln)
        {
            var p = new Placed { Site = s };
            if (kiln) p.Prefab = "pb_charcoal_kiln";
            else if (s.Kind == "mine") p.Prefab = LandMarksRules.MinePrefab(LandMarksRules.OreOf(Settlement.Find(s.Village ?? "")?.Village?.VillageType?.StringId));
            if (p.Prefab != null && GameEntity.PrefabExists(p.Prefab))
            {
                var slot = kiln ? LandMarksRules.KilnSlot : LandMarksRules.MineSlot;
                p.Main = Put(p.Prefab, s, slot.X, slot.Y, 1f, kiln ? "#kiln" : "#face");
                if (p.Main != null) { if (kiln) Kilns++; else Mines++; }
            }
            return p;
        }

        private void Update(Placed p, bool kiln)
        {
            WorkSite s = p.Site;
            if (kiln)
            {
                Village v = Settlement.Find(s.Village ?? "")?.Village;
                bool worked = v == null || v.VillageState == Village.VillageStates.Normal;
                MarkState want = LandMarksRules.KilnOn(s.Id, LandMarks.Day, LandMarks.Season, worked);
                if (p.Main != null && want != p.Shown && (Hidden(p.Main.GlobalPosition) || p.Shown == (MarkState)(-1) || want == MarkState.Burning))
                {
                    LandMarks.Apply(p.Main, p.Prefab, want);
                    p.Shown = want;
                }
                return;
            }
            if (p.Main != null && s.Kind == "mine")
            {
                MarkState want = LandMarksRules.MineOn(s.Id, LandMarksRules.OreOf(Settlement.Find(s.Village ?? "")?.Village?.VillageType?.StringId), LandMarks.DaysSinceEpoch);
                if (want != p.Shown && Hidden(p.Main.GlobalPosition)) { LandMarks.Apply(p.Main, p.Prefab, want); p.Shown = want; }
            }
            int heaps = LandMarksRules.SpoilHeaps(LandMarks.DaysSinceEpoch);
            while (p.Spoil.Count < heaps && Hidden(s.At))
            {
                int i = p.Spoil.Count;
                string prefab = SpoilPrefabs[i % SpoilPrefabs.Length];
                if (!GameEntity.PrefabExists(prefab)) break;
                var slot = LandMarksRules.SpoilSlots[i];
                GameEntity e = Put(prefab, s, slot.X, slot.Y, LandMarksRules.SpoilScale(s.Id, i), "#spoil" + i);
                if (e == null) break;
                p.Spoil.Add(e);
                SpoilHeaps++;
            }
        }

        /// <summary>A piece in the site's frame (tools/world/inspector/spawned.py land_marks ports this): turned to face the way the
        /// site faces, give or take 0.3 rad by its key, on the terrain.</summary>
        private GameEntity Put(string prefab, WorkSite s, float dx, float dy, float scale, string key)
        {
            Vec2 f = s.Facing.Normalized();
            var at = new Vec2(s.At.x + f.x * dx - f.y * dy, s.At.y + f.y * dx + f.x * dy);
            MatrixFrame m = MatrixFrame.Identity;
            m.rotation.RotateAboutUp(LandMarksRules.SiteYaw(f.x, f.y, s.Id + key));
            if (Math.Abs(scale - 1f) > 1e-3f) m.rotation.ApplyScaleLocal(new Vec3(scale, scale, scale));
            m.origin = new Vec3(at.x, at.y, FineGround.Spot(Mission.Scene, at));
            GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, m);
            if (e != null && BattleSettings.SpotFineGround && key.StartsWith("#spoil", StringComparison.Ordinal)) SettleRocks(e, m.origin.z);
            return e;
        }

        /// <summary>spot_fine_ground (D150): each rock of a spoil heap moved by the fine ground's rise between the heap's origin and the
        /// rock (WorkSiteGround.SettleChildren with no step limit: rocks lie where they fall), so a heap on a slope keeps its rocks set
        /// in as the pile sets them; spawned.settle_marks ports this.</summary>
        private void SettleRocks(GameEntity heap, float rootZ)
        {
            var kids = new List<GameEntity>(heap.GetChildren());
            if (kids.Count == 0) return;
            var h = new float[kids.Count];
            var dz = new float[kids.Count];
            for (int i = 0; i < kids.Count; i++) h[i] = FineGround.Height(Mission.Scene, kids[i].GlobalPosition.AsVec2);
            WorkSiteGround.SettleChildren(rootZ, h, dz, SpoilMaxStep);
            for (int i = 0; i < kids.Count; i++)
            {
                if (dz[i] == 0f) continue;
                MatrixFrame g = kids[i].GetGlobalFrame();
                g.origin.z += dz[i];
                kids[i].SetGlobalFrame(g);
            }
        }

        private static void Drop(Placed p)
        {
            p.Main?.Remove(0);
            foreach (GameEntity e in p.Spoil) e?.Remove(0);
        }

        private void DropAll()
        {
            if (_placed.Count == 0) return;
            foreach (Placed p in _placed.Values) Drop(p);
            _placed.Clear();
        }

        private static bool Hidden(Vec3 p) => Party.PartyPresence.Instance?.Hidden(p, 3f) ?? true;
    }
}
