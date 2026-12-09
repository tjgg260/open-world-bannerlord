using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Workshops;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// A town's workshops show in its quarters (WISHLIST_SOCIETY_WAR 9, "your workshop as a place"; battle_settings workshop_look):
    /// native WorkshopMissionHandler's work -- which needs WorkshopAreaMarker scripts the bake does not run -- done from the
    /// world's own data. The visited town's workshop quarters are native_workshops_&lt;world&gt;.tsv (tools/world/workshop_areas.py:
    /// settlement, area index, position, radius; without the file, the town's `workshop_N` marker props with a 14 m radius).
    /// Inside a quarter, as native does it:
    /// <list type="bullet">
    /// <item>each `shop_prop_*` entity (its kind a-f the suffix of its name) is hidden and the prop of the same kind of the
    /// workshop's type (WorkshopType.PropMeshName1..6; kind c: the list, in turn) set at its frame -- a smithy's anvils and
    /// bellows, a brewery's barrels, a weaver's looms where there were stalls;</item>
    /// <item>each `shop_sign*` entity takes the type's sign mesh (WorkshopType.SignMeshName).</item>
    /// </list>
    /// The workshop of a quarter is Town.Workshops[area index]; a hidden type (a workshop slot that is empty) is left as it is.
    /// Applied once the town is streamed, again each campaign day (a workshop sold or changed); only in the visited town.
    /// </summary>
    public class WorkshopLook : MissionLogic
    {
        public static WorkshopLook Instance => Mission.Current?.GetMissionBehavior<WorkshopLook>();
        public static bool Enabled => BattleSettings.WorkshopLook;
        private const float DefaultRadius = 14f;
        private static readonly string[] Kinds = { "a", "b", "c", "d", "e", "f" };

        private sealed class Area
        {
            public int Index;
            public Vec3 At;
            public float Radius;
        }

        private static Dictionary<string, List<Area>> _file;
        private string _town = "";
        private int _day = -1;
        private float _timer;
        private readonly List<GameEntity> _hidden = new List<GameEntity>(), _made = new List<GameEntity>();

        public int Swapped { get; private set; }
        public int Signs { get; private set; }
        public string Report { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if ((_timer -= dt) > 0f) return;
            _timer = 3f;
            try { Update(); }
            catch (Exception e) { Log.Info($"alive: workshop look {e.GetType().Name}: {e.Message}"); _timer = 15f; }
        }

        protected override void OnEndMission()
        {
            Restore();
            base.OnEndMission();
        }

        private void Restore()
        {
            foreach (GameEntity e in _made) { try { e.Remove(0); } catch (Exception) { } }
            foreach (GameEntity e in _hidden) { try { e.SetVisibilityExcludeParents(true); } catch (Exception) { } }
            _made.Clear();
            _hidden.Clear();
        }

        private void Update()
        {
            Settlement s = SettlementPresence.Instance?.Inside;
            string id = Enabled && s != null && s.IsTown && s.Town?.Workshops != null ? s.StringId : "";
            int day = (int)CampaignTime.Now.ToDays;
            if (id != _town) { Restore(); _town = id; _day = -1; }
            if (id.Length == 0 || day == _day) return;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null || !loader.StreamComplete(id)) return;
            Restore();
            _day = day;
            Apply(s, loader);
        }

        private List<Area> AreasOf(string id, NativeSettlementLoader loader)
        {
            if (_file == null)
            {
                _file = new Dictionary<string, List<Area>>();
                string path = Path.Combine(WorldData.Root, $"native_workshops_{Mission.SceneName}.tsv");
                if (File.Exists(path))
                {
                    var inv = CultureInfo.InvariantCulture;
                    foreach (string line in File.ReadLines(path))
                    {
                        string[] f = line.Split('\t');
                        if (f.Length < 6 || !int.TryParse(f[1], out int index) || !float.TryParse(f[2], NumberStyles.Float, inv, out float x) ||
                            !float.TryParse(f[3], NumberStyles.Float, inv, out float y) || !float.TryParse(f[4], NumberStyles.Float, inv, out float z) ||
                            !float.TryParse(f[5], NumberStyles.Float, inv, out float r)) continue;
                        if (!_file.TryGetValue(f[0], out List<Area> l)) _file[f[0]] = l = new List<Area>();
                        l.Add(new Area { Index = index, At = new Vec3(x, y, z), Radius = r });
                    }
                }
                else Log.Info($"alive: no native_workshops_{Mission.SceneName}.tsv -- workshop quarters use the markers' props with {DefaultRadius:F0} m");
            }
            if (_file.TryGetValue(id, out List<Area> areas)) return areas;
            // (No row for the town: its marker props, `workshop_N`, N the area index.)
            var list = new List<Area>();
            foreach ((string prefab, MatrixFrame frame) in loader.PropFrames(id, n => n.StartsWith("workshop_") && n.Length > 9 && char.IsDigit(n[9])))
                if (int.TryParse(prefab.Substring(9), out int idx)) list.Add(new Area { Index = idx, At = frame.origin, Radius = DefaultRadius });
            return list;
        }

        /// <summary>The quarter of the town's workshop with this index (Town.Workshops), for Properties/WorkshopWorkers.</summary>
        internal bool QuarterOf(Settlement s, int index, NativeSettlementLoader loader, out Vec3 at, out float radius)
        {
            Area area = AreasOf(s.StringId, loader).FirstOrDefault(a => a.Index == index);
            at = area?.At ?? Vec3.Invalid;
            radius = area?.Radius ?? 0f;
            return area != null;
        }

        private static string[] PropNames(WorkshopType t, string kind)
        {
            switch (kind)
            {
                case "a": return new[] { t.PropMeshName1 };
                case "b": return new[] { t.PropMeshName2 };
                case "c": return t.PropMeshName3List?.ToArray() ?? new string[0];
                case "d": return new[] { t.PropMeshName4 };
                case "e": return new[] { t.PropMeshName5 };
                case "f": return new[] { t.PropMeshName6 };
            }
            return new string[0];
        }

        private void Apply(Settlement s, NativeSettlementLoader loader)
        {
            List<Area> areas = AreasOf(s.StringId, loader);
            if (areas.Count == 0) { Report = $"{s.Name}: no workshop quarters in the world data"; Log.Info("alive: " + Report); return; }
            Workshop[] shops = s.Town.Workshops;
            var turn = new Dictionary<(int, string), int>();
            int signs = 0;
            foreach (GameEntity e in loader.StreamedEntities(s.StringId))
            {
                if (e == null) continue;
                string name = e.Name ?? "";
                bool prop = name.StartsWith("shop_prop_"), sign = name.StartsWith("shop_sign");
                if (!prop && !sign) continue;
                Vec3 p = e.GlobalPosition;
                Area area = areas.Where(a => (a.At.AsVec2 - p.AsVec2).Length <= a.Radius).OrderBy(a => (a.At.AsVec2 - p.AsVec2).LengthSquared).FirstOrDefault();
                if (area == null || area.Index < 0 || area.Index >= shops.Length) continue;
                WorkshopType type = shops[area.Index]?.WorkshopType;
                if (type == null || type.IsHidden) continue;
                if (sign)
                {
                    if (string.IsNullOrEmpty(type.SignMeshName)) continue;
                    try
                    {
                        MetaMesh mesh = MetaMesh.GetCopy(type.SignMeshName);
                        if (mesh == null) continue;
                        e.ClearComponents();
                        e.AddMultiMesh(mesh);
                        signs++;
                    }
                    catch (Exception ex) { Log.Info($"alive: a workshop sign ({type.SignMeshName}) not set: {ex.Message}"); }
                    continue;
                }
                string kind = name.Length > 0 && Kinds.Contains(name.Substring(name.Length - 1)) ? name.Substring(name.Length - 1) : null;
                if (kind == null) continue;
                string[] names = PropNames(type, kind).Where(n => !string.IsNullOrEmpty(n) && GameEntity.PrefabExists(n)).ToArray();
                if (names.Length == 0) continue;
                turn.TryGetValue((area.Index, kind), out int k);
                turn[(area.Index, kind)] = k + 1;
                try
                {
                    GameEntity made = GameEntity.Instantiate(Mission.Scene, names[k % names.Length], e.GetGlobalFrame(), true);
                    if (made == null) continue;
                    e.SetVisibilityExcludeParents(false);
                    _hidden.Add(e);
                    _made.Add(made);
                    Swapped++;
                }
                catch (Exception ex) { Log.Info($"alive: a workshop prop ({names[k % names.Length]}) not set: {ex.Message}"); }
            }
            Signs += signs;
            Report = $"{s.Name}: {areas.Count} workshop quarters; {_made.Count} props swapped, {signs} signs ({string.Join(", ", shops.Where(w => w?.WorkshopType != null && !w.WorkshopType.IsHidden).Select(w => w.WorkshopType.Name.ToString()).Distinct())})";
            Log.Info("alive: workshop look -- " + Report);
        }
    }
}
