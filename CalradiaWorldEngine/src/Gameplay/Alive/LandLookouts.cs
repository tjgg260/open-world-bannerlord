using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The land's lookouts (R-125, battle_settings alive_places_land_lookouts, 0): the summits a road passes, read from land_lookouts_&lt;scene&gt;.tsv in the
    /// world's data folder (tools/design/things_to_do/lookouts_table.py, from the world's own heights: nothing is placed by hand), become places of the
    /// lookout class in <see cref="Places"/>: pointed out to a rider who passes (Places.Sight), found at the top, the country round sketched on his map. The
    /// valley's table held shrines and no lookout (vc6 run 20261125_005648: play:things_places, "no standing lookout"), and the builder puts a tower or a cairn
    /// only where its own wilderness run did. A summit has no building, so a cairn of native stones (the heap each culture piles, LookoutRules) is raised on the
    /// top while the player is within 320 m and taken down beyond 380 m, as Wayside's props are; that is what a rider sees and is told of.
    /// Read when Places first loads: set the switch at launch (set:alive_places_land_lookouts=1), not by a word. Without the file nothing changes.
    /// </summary>
    public static class LandLookouts
    {
        public const string IdPrefix = "lk_";

        private sealed class Cairn
        {
            public Places.Place Place;
            public readonly List<TaleWorlds.Engine.GameEntity> Props = new List<TaleWorlds.Engine.GameEntity>();
            public bool Failed, Named;
        }

        private static readonly Dictionary<string, Cairn> Cairns = new Dictionary<string, Cairn>();
        private static readonly Dictionary<string, LookoutRules.Row> Rows = new Dictionary<string, LookoutRules.Row>(StringComparer.Ordinal);

        /// <summary>A v2 table's road past a lookout: where a rider on it is first told of it, and where it passes nearest (false for a v1 table).</summary>
        public static bool RoadPast(Places.Place pl, out LookoutRules.Row row) => Rows.TryGetValue(pl?.Id ?? "", out row) && row.HasRoad;

        /// <summary>Tests and reports: cairns raised so far, and what the last one was made of.</summary>
        public static int Built { get; private set; }
        public static string Last { get; private set; } = "";

        public static bool Is(Places.Place pl) => pl != null && pl.Id != null && pl.Kind == "summit" && pl.Id.StartsWith(IdPrefix, StringComparison.Ordinal);

        /// <summary>The table's lookouts as places (none when the switch is off or the file is missing).</summary>
        public static List<Places.Place> Load()
        {
            var list = new List<Places.Place>();
            if (!BattleSettings.AlivePlacesLandLookouts) return list;
            string file = Path.Combine(WorldData.Root, $"land_lookouts_{LivingWorld.Scene}.tsv");
            if (!File.Exists(file))
            {
                Log.Info($"places: no {file} (land lookouts)");
                return list;
            }
            List<LookoutRules.Row> rows = LookoutRules.Parse(File.ReadLines(file), out int problems);
            Rows.Clear();
            foreach (LookoutRules.Row r in rows)
            {
                list.Add(new Places.Place { Id = r.Id, Kind = "summit", Template = "summit_cairn", Culture = "", OwnerId = null, At = new Vec2(r.X, r.Y), Radius = r.Radius, Class = "lookout" });
                Rows[r.Id] = r;
            }
            Log.Info($"places: {list.Count} land lookouts from {Path.GetFileName(file)}, {problems} problems, {rows.Count(r => r.HasRoad)} with the road they are seen from");
            return list;
        }

        /// <summary>Once a second, with the places and where the player is: a cairn raised within 320 m of a lookout, taken down beyond 380 m.</summary>
        public static void Tend(IReadOnlyList<Places.Place> all, Vec2 here)
        {
            if (!BattleSettings.AlivePlacesLandLookouts)
            {
                if (Cairns.Count > 0) Clear();
                return;
            }
            TaleWorlds.Engine.Scene scene = Mission.Current?.Scene;
            if (scene == null) return;
            foreach (Places.Place pl in all)
            {
                if (!Is(pl)) continue;
                if (!Cairns.TryGetValue(pl.Id, out Cairn c)) Cairns[pl.Id] = c = new Cairn { Place = pl };
                bool shown = c.Props.Count > 0;
                if (!LookoutRules.Show((pl.At - here).Length, shown))
                {
                    if (shown) Take(c);
                    continue;
                }
                if (!shown && !c.Failed) Raise(c, scene);
            }
        }

        private static void Raise(Cairn c, TaleWorlds.Engine.Scene scene)
        {
            Places.Place pl = c.Place;
            if (!c.Named)
            {
                // The nearest settlement: the lookout is "near" it in its name, and its culture piles the stones.
                c.Named = true;
                Settlement near = Settlement.All.Where(s => s.IsTown || s.IsCastle || s.IsVillage).OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - pl.At).LengthSquared).FirstOrDefault();
                if (near != null)
                {
                    pl.OwnerId = near.StringId;
                    pl.Culture = near.Culture?.StringId ?? "";
                }
            }
            string prefab = LookoutRules.CairnPrefab(pl.Culture);
            if (!TaleWorlds.Engine.GameEntity.PrefabExists(prefab)) prefab = LookoutRules.CairnPrefab(null);
            if (!TaleWorlds.Engine.GameEntity.PrefabExists(prefab))
            {
                c.Failed = true;
                Log.Info($"places: no prefab {prefab} for the cairn of {pl.Id}");
                return;
            }
            foreach (LookoutRules.Piece p in LookoutRules.Cairn(pl.Id))
            {
                Vec2 at = pl.At + new Vec2(p.Dx, p.Dy);
                MatrixFrame m = MatrixFrame.Identity;
                m.rotation.RotateAboutUp(p.Yaw);
                m.rotation.ApplyScaleLocal(p.Scale);
                m.origin = new Vec3(at.x, at.y, scene.GetTerrainHeight(at, true) - 0.05f);
                TaleWorlds.Engine.GameEntity e = TaleWorlds.Engine.GameEntity.Instantiate(scene, prefab, m);
                if (e != null) c.Props.Add(e);
            }
            Built++;
            Last = $"{pl.Id}: {c.Props.Count} heaps of {prefab} ({pl.Culture}), near {pl.OwnerId}";
            Log.Info($"places: a cairn on {Last}");
        }

        private static void Take(Cairn c)
        {
            foreach (TaleWorlds.Engine.GameEntity e in c.Props) { try { e?.Remove(0); } catch (Exception) { } }
            c.Props.Clear();
        }

        /// <summary>Every cairn down (the mission ends, or the switch goes off).</summary>
        public static void Clear()
        {
            foreach (Cairn c in Cairns.Values) Take(c);
            Cairns.Clear();
        }
    }
}
