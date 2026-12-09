using System;
using CalradiaWorldEngine.Gameplay.World;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>One countryside work site (GAMEPLAY_PLAN "The countryside: Kingdom Come 2 as the model"): a quarry, a
    /// lumber camp, a charcoal burners' camp, a clay pit or a mine the world lane placed, and the village whose people
    /// work it.</summary>
    internal sealed class WorkSite
    {
        public int Number;
        public string Kind, Village;
        public Vec3 At;
        public Vec2 Facing;
        public float Radius;
        public string Crop = "";   // a furlong's crop (FieldRules): winter_corn, spring_corn, fallow; empty for every other kind
        public string Furlong = "";   // a furlong's id (the row's ninth column; land_work's furlong): field_work_plan reads its work by it
        public Vec3 Home = Vec3.Invalid;   // D158 (farm_yard_work): the site's own home (columns 10-12; a holding's house door, at a farm or a village's edge), any kind; Invalid: its village's homes
        public string Farm = "";   // D158: the farm's land_places id (column 13)
        public string Id => "site:" + Number;
    }

    /// <summary>
    /// The world's countryside work sites, read from native_worksites_&lt;world&gt;.tsv (written by the world lane's build
    /// next to native_spots): one row a site, tab-separated --
    /// <c>kind  x  y  z  facing_deg  village_id  [radius]</c>
    /// with kind quarry | mine | clay | lumber | charcoal | salt | fish | vines | olive | fold | horses | hunters, facing the way the site's face looks (the rock face, the log
    /// pile, the kiln's mouth; 0 = +y), village_id the village whose people work it (empty: the nearest village of the
    /// spot table), radius the working ring (default 7 m). No file: no sites, nothing else changes.
    /// WorkLife makes each site a place of its village: by day its villagers walk out along the footpaths to native work
    /// spots laid round the site (WorkSites.Layout), work there in the spots' own animations, rest at noon, and walk home
    /// in the evening.
    /// </summary>
    internal static class WorkSites
    {
        private static List<WorkSite> _sites;
        private static string _scene;

        /// <summary>The native spot prefabs a site's people use, by kind (each a UsablePlace with its AnimationPoint and
        /// hand item: shovel, pickaxe-like hoe, axe, cart), and a place to rest.</summary>
        private static readonly Dictionary<string, string[]> Prefabs = new Dictionary<string, string[]>
        {
            ["quarry"] = new[] { "sp_npc_villager_shoveling", "sp_npc_farmer_digging", "sp_villager_filling_cart", "sp_npc_villager_shoveling", "sp_npc_farmer_digging", "sp_villager_filling_cart" },
            ["mine"] = new[] { "sp_npc_farmer_digging", "sp_npc_villager_shoveling", "sp_villager_filling_cart", "sp_npc_farmer_digging" },
            ["clay"] = new[] { "sp_npc_villager_shoveling", "sp_npc_villager_shoveling", "sp_npc_farmer_digging", "sp_villager_filling_cart" },
            ["lumber"] = new[] { "sp_npc_villager_lumberjack", "sp_villager_woodcutter", "sp_npc_villager_lumberjack", "sp_villager_woodcutter", "sp_villager_filling_cart" },
            ["charcoal"] = new[] { "sp_villager_woodcutter", "sp_npc_villager_shoveling", "sp_npc_villager_working_while_stand", "sp_villager_woodcutter" },
            // The other production sites (countryside.py, 2026-10-24: every village's production places a site): the
            // native villager spots nearest each trade. Not tested in game (the user's "build everything" change).
            ["salt"] = new[] { "sp_npc_villager_shoveling", "sp_villager_filling_cart", "sp_npc_villager_shoveling", "sp_npc_villager_working_while_stand" },
            ["fish"] = new[] { "sp_npc_villager_fishing", "sp_fishnet_repairer", "sp_npc_villager_fishing", "sp_npc_villager_working_while_stand_2" },
            ["vines"] = new[] { "sp_npc_farmer_bush_cutting", "sp_npc_farmer_bush_cutting_while_stand", "sp_villager_filling_cart", "sp_npc_farmer_digging" },
            ["olive"] = new[] { "sp_npc_farmer_bush_cutting", "sp_npc_farmer_bush_cutting_while_stand", "sp_villager_filling_cart", "sp_npc_villager_working_while_stand" },
            ["fold"] = new[] { "sp_npc_villager_pitchforking", "sp_npc_villager_working_while_stand", "sp_villager_arms_on_fence_idle" },
            ["horses"] = new[] { "sp_npc_villager_pitchforking", "sp_npc_villager_leather_cleaning", "sp_villager_arms_on_fence_idle", "sp_npc_villager_working_while_stand" },
            ["hunters"] = new[] { "sp_npc_villager_leather_cleaning", "sp_npc_villager_working_while_stand_2", "sp_villager_woodcutter" },
            // A furlong (R-121 week 5, field_work): the digging and shovelling spots stand for ploughing, sowing and hoeing, the scythe, the pitchfork and the cart for the reaping; which of them are in use is the season's (WorkCalendar
            // x FieldRules.CropShare), each labour keeping its own calendar (WorkLife.LabourOf does not fold a field's spots into the plain site's working day).
            ["field"] = new[] { "sp_npc_farmer_digging", "sp_npc_farmer_scythe_using", "sp_npc_villager_pitchforking", "sp_npc_villager_shoveling", "sp_villager_filling_cart", "sp_npc_farmer_digging" },
        };
        private const string RestPrefab = "sp_sit_on_the_ground";

        /// <summary>A plan-only piece of land's spots (field rows with a crop of FieldRules.PlanOnly, S5's --land-growth-work-kinds): vines and olives pruned, dug and picked with the bush-cutting spots, a garden
        /// dug and tended, flax sown and pulled, a meadow mown and carted. Which are in use is the plan's (WorkLife.ShareOf: all of them while the plan has people there).</summary>
        private static readonly Dictionary<string, string[]> CropPrefabs = new Dictionary<string, string[]>
        {
            [FieldRules.Vine] = new[] { "sp_npc_farmer_bush_cutting", "sp_npc_farmer_bush_cutting_while_stand", "sp_npc_farmer_digging", "sp_npc_farmer_bush_cutting" },
            [FieldRules.Olive] = new[] { "sp_npc_farmer_bush_cutting", "sp_npc_farmer_bush_cutting_while_stand", "sp_villager_filling_cart", "sp_npc_farmer_bush_cutting" },
            [FieldRules.Flax] = new[] { "sp_npc_farmer_digging", "sp_npc_villager_pitchforking", "sp_npc_farmer_digging", "sp_villager_filling_cart" },
            [FieldRules.Garden] = new[] { "sp_npc_farmer_digging", "sp_npc_villager_shoveling", "sp_npc_villager_working_while_stand", "sp_npc_farmer_digging" },
            [FieldRules.Meadow] = new[] { "sp_npc_farmer_scythe_using", "sp_npc_villager_pitchforking", "sp_npc_farmer_scythe_using", "sp_villager_filling_cart" },
        };

        public static bool Known(string kind) => kind != null && (Prefabs.ContainsKey(kind) && (kind != "field" || BattleSettings.FieldWork)
                                                                  || FarmYardRules.IsFarmKind(kind) && BattleSettings.FarmYardWork);

        /// <summary>D158: a farm yard site with its own home (farm_yard_work).</summary>
        public static bool HasOwnHome(WorkSite site) => site != null && site.Home.IsValid && BattleSettings.FarmYardWork;

        /// <summary>A furlong: the kind that carries a crop and a season's work (field_work).</summary>
        public static bool IsField(WorkSite site) => site != null && site.Kind == "field";

        /// <summary>The scene's sites include at least one furlong (read by Of; false without field_work or the file).</summary>
        public static bool HasFields { get; private set; }

        private static List<WorkSite> _pastures = new List<WorkSite>();

        /// <summary>The scene's pasture furlongs (rows of kind pasture; only read with pasture_flocks; empty without the file). They are not sites to work: nobody is laid round them, a village's flock grazes on one.</summary>
        public static List<WorkSite> Pastures(Mission m) { Of(m); return _pastures; }

        /// <summary>The scene's sites (empty without the file).</summary>
        public static List<WorkSite> Of(Mission m)
        {
            if (_sites != null && _scene == m.SceneName) return _sites;
            _scene = m.SceneName;
            _sites = new List<WorkSite>();
            HasFields = false;
            _pastures = new List<WorkSite>();
            string path = Path.Combine(WorldData.Root, $"native_worksites_{m.SceneName}.tsv");
            if (!File.Exists(path)) { Log.Info($"alive: no native_worksites_{m.SceneName}.tsv -- no countryside work sites"); return _sites; }
            int n = 0, bad = 0;
            foreach (string line in File.ReadLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                if (WorkSiteRows.TryParse(line, out WorkSiteRow furlong) && (furlong.Kind == "pasture" || (furlong.Kind == "field" && !BattleSettings.FieldWork) ||
                                                                             (furlong.Kind == "field" && FieldRules.PlanOnly(furlong.Crop) && !BattleSettings.FieldWorkPlan)))
                {
                    // R-122's rows (~1,300): fields are staffed only with field_work; pasture rows only name where a village's flock grazes (pasture_flocks), nobody works them; neither is an unreadable row
                    if (furlong.Kind == "pasture" && BattleSettings.PastureFlocks)
                    {
                        float pa = furlong.FacingDeg * MathF.PI / 180f;
                        _pastures.Add(new WorkSite { Number = _pastures.Count, Kind = "pasture", At = new Vec3(furlong.X, furlong.Y, furlong.Z), Facing = new Vec2(-MathF.Sin(pa), MathF.Cos(pa)), Village = furlong.Village, Radius = furlong.Radius, Crop = furlong.Crop });
                    }
                    continue;
                }
                if (!WorkSiteRows.TryParse(line, out WorkSiteRow row) || !Known(row.Kind))
                {
                    bad++;
                    continue;
                }
                float a = row.FacingDeg * MathF.PI / 180f;
                _sites.Add(new WorkSite
                {
                    Number = n++, Kind = row.Kind, At = new Vec3(row.X, row.Y, row.Z), Facing = new Vec2(-MathF.Sin(a), MathF.Cos(a)),
                    Village = row.Village, Radius = row.Radius, Crop = row.Crop, Furlong = row.Furlong,
                    Home = row.HasHome ? new Vec3(row.HomeX, row.HomeY, row.HomeZ) : Vec3.Invalid, Farm = row.Farm ?? "",
                });
            }
            HasFields = _sites.Any(x => x.Kind == "field");
            Log.Info($"alive: {_sites.Count} countryside work sites ({string.Join(", ", _sites.GroupBy(s => s.Kind).Select(g => $"{g.Count()} {g.Key}"))}){(bad > 0 ? $", {bad} rows unreadable" : "")}");
            return _sites;
        }

        /// <summary>A site's work spots: its kind's prefabs on a ring round it (an arc before its face for a quarry or a
        /// mine, all round a camp), each facing the site's middle, plus one place to rest a little apart; only where the
        /// navmesh is (within 2 m) and the ground within 3 m of the site's height. Spot indices from 1,000,000 up (the
        /// calendar's seeded draws).</summary>
        public static List<Spot> Layout(Mission m, WorkSite site, string village)
        {
            var spots = new List<Spot>();
            string[] kinds = site.Kind == "field" && CropPrefabs.TryGetValue(site.Crop ?? "", out string[] byCrop) ? byCrop : (FarmYardRules.Prefabs.TryGetValue(site.Kind, out string[] farm) ? farm : Prefabs[site.Kind]);
            if (site.Kind == "field" && site.Crop == FieldRules.Vine && BattleSettings.FieldWorkVineRows)
            {
                List<Spot> rows = LayoutInRows(m, site, village, kinds);
                if (rows != null) return rows;
            }
            bool face = site.Kind == "quarry" || site.Kind == "mine";
            Vec2 f = site.Facing.LengthSquared > 0.01f ? site.Facing.Normalized() : new Vec2(0f, 1f);
            float baseAng = MathF.Atan2(f.y, f.x);
            for (int i = 0; i <= kinds.Length; i++)
            {
                bool rest = i == kinds.Length;
                string prefab = rest ? RestPrefab : kinds[i];
                // A quarry's men stand in an arc of 140 deg in front of its face; a camp's all round it.
                float ang = face ? baseAng + (i / (float)Math.Max(1, kinds.Length - 1) - 0.5f) * 2.44f : baseAng + i * MathF.PI * 2f / kinds.Length;
                float r = rest ? site.Radius + 5f : site.Radius * (0.6f + 0.4f * ((i * 7 + 3) % 5) / 4f);
                if (rest) ang = baseAng + MathF.PI * 0.75f;
                Vec2 p = site.At.AsVec2 + new Vec2(MathF.Cos(ang), MathF.Sin(ang)) * r;
                if (!Ambush.Hiding.OnNavmesh(m.Scene, p, out Vec3 g) || Math.Abs(g.z - site.At.z) > 3f) continue;
                Vec2 look = site.At.AsVec2 - g.AsVec2;
                spots.Add(new Spot
                {
                    Settlement = village, Set = prefab, Name = prefab,
                    At = BattleSettings.WorksiteGround
                        ? new Vec3(g.x, g.y, WorkSiteGround.SpotZ(g.z, FineGround.Spot(m.Scene, g.AsVec2), true))
                        : AlivePeople.Ground(m, g),
                    OnTerrain = BattleSettings.WorksiteGround,
                    Facing = look.LengthSquared > 0.01f ? look.Normalized() : f, Index = 1_000_000 + site.Number * 32 + i,
                });
            }
            return spots;
        }

        private static List<VineRowSpots.Piece> _vinePieces;
        private static string _vineScene;

        /// <summary>The scene's land-growth vine row pieces (lg_flora_footprints_&lt;scene&gt;.tsv, world metres) in scene metres; empty without the file.</summary>
        private static List<VineRowSpots.Piece> VinePieces(Mission m)
        {
            if (_vinePieces != null && _vineScene == m.SceneName) return _vinePieces;
            _vineScene = m.SceneName;
            string path = Path.Combine(WorldData.Root, $"lg_flora_footprints_{m.SceneName}.tsv");
            if (!File.Exists(path))
            {
                _vinePieces = new List<VineRowSpots.Piece>();
                Log.Info($"alive: field_work_vine_rows: no lg_flora_footprints_{m.SceneName}.tsv -- vine furlongs keep the ring");
                return _vinePieces;
            }
            Vec2 o = LivingWorld.Origin;
            _vinePieces = VineRowSpots.Parse(File.ReadLines(path), o.x, o.y);
            Log.Info($"alive: field_work_vine_rows: {_vinePieces.Count} vine row pieces from {Path.GetFileName(path)} (origin {o.x:F0},{o.y:F0})");
            return _vinePieces;
        }

        /// <summary>field_work_vine_rows: a vine furlong's spots between its own plot's rows (VineRowSpots.PlotOf: the nearest plot
        /// within the furlong's radius + PlotReach that is not nearer another vine furlong; VineRowSpots.Lay), on the navmesh and within
        /// 3 m of the plot's ground; null when the plot has fewer than two pieces or none of its places stands (the ring then).</summary>
        private static List<Spot> LayoutInRows(Mission m, WorkSite site, string village, string[] kinds)
        {
            var others = new List<float>();
            foreach (WorkSite o in _sites ?? new List<WorkSite>())
                if (o != site && o.Kind == "field" && o.Crop == FieldRules.Vine) { others.Add(o.At.x); others.Add(o.At.y); }
            List<VineRowSpots.Piece> near = VineRowSpots.PlotOf(VinePieces(m), site.At.x, site.At.y, site.Radius + VineRowSpots.PlotReach, others);
            List<VineRowSpots.Place> places = VineRowSpots.Lay(near, kinds.Length, site.At.x, site.At.y, out VineRowSpots.Place rest);
            if (places == null) return null;
            float px = 0f, py = 0f;
            foreach (VineRowSpots.Piece p in near) { px += p.X; py += p.Y; }
            px /= near.Count;
            py /= near.Count;
            float plotZ = m.Scene.GetTerrainHeight(new Vec2(px, py), true);
            var spots = new List<Spot>();
            for (int i = 0; i <= kinds.Length; i++)
            {
                VineRowSpots.Place pl = i == kinds.Length ? rest : places[i];
                string prefab = i == kinds.Length ? RestPrefab : kinds[i];
                if (!Ambush.Hiding.OnNavmesh(m.Scene, new Vec2(pl.X, pl.Y), out Vec3 g) || Math.Abs(g.z - plotZ) > 3f) continue;
                spots.Add(new Spot
                {
                    Settlement = village, Set = prefab, Name = prefab, At = AlivePeople.Ground(m, g),
                    Facing = new Vec2(pl.FaceX, pl.FaceY), Index = 1_000_000 + site.Number * 32 + i,
                });
            }
            if (spots.Count == 0) return null;
            Log.Info($"alive: field_work_vine_rows: furlong {site.Furlong} ({site.Number}): {spots.Count} spots between {near.Count} row pieces of plot {near[0].Plot}, " +
                     $"its middle {new Vec2(px - site.At.x, py - site.At.y).Length:F0} m from the furlong's");
            return spots;
        }
    }
}
