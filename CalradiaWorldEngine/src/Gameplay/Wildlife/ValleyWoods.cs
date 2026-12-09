using System;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// R-125 (the valley RPG brief; battle_settings wildlife_valley_woods, wildlife_wolves_dusk, 0): the simulation's woods for the wildlife planner. The world's
    /// land_woods_&lt;scene&gt;.tsv (<see cref="LandWoods"/>) says where the trees close in; the campaign map's terrain faces do not, so the valley's painted
    /// woods read as plain land and planned deer on the meadows and no boar at all. With the table, a cell mostly in woods is forest, whatever the face
    /// says on plain land: deer and boar, as WildlifeLogic.Plan gives forest. Nothing in a world without the table. A test word "landwoods:&lt;file&gt;" names
    /// one for a run.
    /// </summary>
    public static class ValleyWoods
    {
        private static LandWoods _table;
        private static string _for;

        /// <summary>The world's woods, or null.</summary>
        public static LandWoods Table
        {
            get
            {
                string scene = LivingWorld.Scene;
                if (_for != scene) Load(scene);
                return _table;
            }
        }

        private static void Load(string scene)
        {
            _for = scene;
            _table = null;
            if (string.IsNullOrEmpty(scene)) return;
            try
            {
                string file = Path.Combine(WorldData.Root, $"land_woods_{scene}.tsv");
                string test = AutoTest.Enabled ? AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("landwoods:")) : null;
                if (test != null) file = test.Substring("landwoods:".Length);
                if (!File.Exists(file)) return;
                LandWoods w = LandWoods.Read(File.ReadAllLines(file));
                _table = w.Closed > 0 ? w : null;
                Log.Info($"wildlife: the woods of {scene}: {w.Closed} of {w.Cols * w.Rows} cells of {w.Cell:F0} m ({(w.Cols * w.Rows > 0 ? w.Closed * 100f / (w.Cols * w.Rows) : 0f):F0} %){(test != null ? ", A TEST TABLE: " + file : "")}");
                foreach (string p in w.Problems.Take(5)) Log.Info($"wildlife: the woods: {p}");
            }
            catch (Exception e)
            {
                Log.Info($"wildlife: the woods: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Is this cell (its centre and half its side) forest to the planner: mostly woodland in the table. False without the switch or the table.</summary>
        public static bool Forest(Vec2 centre, float half) =>
            BattleSettings.WildlifeValleyWoods && Table is LandWoods w && w.Fraction(centre.x, centre.y, half) >= 0.5f;

        /// <summary>Are the woods and water leads on: the switch and the table. A lead to a wood the wildlife doesn't use would send a player to nothing.</summary>
        public static bool Leads => BattleSettings.WildlifeValleyWoods && Table != null;

        /// <summary>The nearest stand of woods within reach of a point (scene metres), and how far.</summary>
        public static bool NearestStand(Vec2 at, float reach, out Vec2 centre, out float metres)
        {
            centre = Vec2.Invalid;
            metres = float.MaxValue;
            if (!Leads || !Table.Nearest(at.x, at.y, reach, out float x, out float y, out metres)) return false;
            centre = new Vec2(x, y);
            return true;
        }

        private static LandWater _water;
        private static string _waterFor;

        /// <summary>The world's water (ribbons and planes), or null.</summary>
        public static LandWater Water
        {
            get
            {
                string scene = LivingWorld.Scene;
                if (_waterFor == scene) return _water;
                _waterFor = scene;
                _water = null;
                if (string.IsNullOrEmpty(scene)) return null;
                try
                {
                    var w = new LandWater();
                    string ribbons = Path.Combine(WorldData.Root, $"water_ribbons_{scene}.tsv"), planes = Path.Combine(WorldData.Root, $"water_planes_{scene}.tsv");
                    if (File.Exists(ribbons)) foreach (string l in File.ReadLines(ribbons)) w.AddRibbon(l);
                    if (File.Exists(planes)) foreach (string l in File.ReadLines(planes)) w.AddPlane(l);
                    _water = w.Count > 0 ? w : null;
                    if (_water != null) Log.Info($"wildlife: the water of {scene}: {w.Count} points (ribbons and planes)");
                }
                catch (Exception e)
                {
                    Log.Info($"wildlife: the water: {e.GetType().Name}: {e.Message}");
                }
                return _water;
            }
        }

        public static bool NearestWater(Vec2 at, float reach, out Vec2 spot, out float metres)
        {
            spot = Vec2.Invalid;
            metres = float.MaxValue;
            if (!BattleSettings.WildlifeValleyWoods || Water == null || !Water.Nearest(at.x, at.y, reach, out float x, out float y, out metres)) return false;
            spot = new Vec2(x, y);
            return true;
        }

        /// <summary>The share of woodland within 100 m of a point (0 without the table): where the trees close in round a rider.</summary>
        public static float Around(Vec2 at) => Table is LandWoods w ? w.Fraction(at.x, at.y, 100f) : 0f;
    }
}
