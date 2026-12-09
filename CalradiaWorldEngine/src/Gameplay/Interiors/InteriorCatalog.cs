using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    /// <summary>A spawn prop, usable point or exit of an interior scene (stream_interiors.py "M" rows), in the scene's
    /// local frame (origin at its sp_player).</summary>
    public sealed class InteriorMarker
    {
        public string Name;          // prefab, or entity name
        public Vec3 Local;
        public float RotZ;
        public string[] Tags;
    }

    /// <summary>A native spawn spot (a UsablePlace / Chair / AnimationPoint entity of a spawn prefab, its tags resolved
    /// through the prefab definition): local position and facing.</summary>
    public sealed class SpawnSpot
    {
        public Vec3 Position;
        public Vec2 Facing;
        public string[] Tags;
        public string Prefab;
    }

    /// <summary>One interior scene: its piece scenes, navmesh prefab, floor and markers.</summary>
    public sealed class InteriorScene
    {
        public string Name;
        public readonly List<(string Scene, string Group, Vec2 At)> Pieces = new List<(string, string, Vec2)>();
        public readonly List<InteriorMarker> Markers = new List<InteriorMarker>();
        /// <summary>Spawn spots (stream_interiors.py "T" rows), local frame.</summary>
        public readonly List<SpawnSpot> SpawnSpots = new List<SpawnSpot>();
        public int XmlEntities;
        public string NavPrefab;     // null: none
        /// <summary>Its faces in a combined prefab (stream_interiors.py "N" rows): prefab, face id within the import's
        /// id block, and how far below the local frame they were written.</summary>
        public string CombinedPrefab;
        public int CombinedId;
        public float CombinedDz;
        public bool HasFloor;
        public Vec3 Size;
        /// <summary>Its own atmosphere.xml values (stream_interiors.py "A" rows): InteriorLighting switches to them
        /// while the player is inside, if is_indoor.</summary>
        public readonly Dictionary<string, string> Atmosphere = new Dictionary<string, string>();

        public bool IsIndoor => Atmosphere.TryGetValue("is_indoor", out string v) && v == "true";

        /// <summary>The exit door (the scene's _barrier_passage_center), or null.</summary>
        public InteriorMarker Exit => Markers.Find(m => m.Name == "_barrier_passage_center");
    }

    /// <summary>A settlement's location (tavern, lordshall, prison): its scene per wall level and its door in the world.</summary>
    public sealed class InteriorLocation
    {
        public string Settlement, Location;
        public string[] Scenes = new string[4];
        public bool HasDoor;
        public Vec3 Door;            // the passage prefab's origin (world scene coordinates)
        public Vec3 DoorForward;     // its forward axis: the use point, and outside, are on the -forward side
    }

    /// <summary>native_&lt;set&gt;_&lt;world&gt;.tsv (tools/world/stream_interiors.py --set=&lt;set&gt;), read once per world:
    /// the newest set present (interiors4: also the campfires among a keep's wall rubble and defender spawns; interiors3:
    /// siege-only fire and smoke left out; interiors2: + arena, houses, port and
    /// atmospheres; interiors: the first build).</summary>
    public sealed class InteriorCatalog
    {
        private static readonly string[] Sets = { "interiors4", "interiors" };   // interiors4: no battle smoke in peacetime halls, nor campfires among a hall's siege rubble; interiors2/3 left out: their doors went stale with the levels (tools/world/door_drift.py)

        /// <summary>The set's name: its pack folder, piece scenes and prewarm scene are named &lt;world&gt;_&lt;set&gt;...</summary>
        public string Set;

        public readonly Dictionary<string, InteriorScene> Scenes = new Dictionary<string, InteriorScene>();
        public readonly Dictionary<string, Dictionary<string, InteriorLocation>> Locations = new Dictionary<string, Dictionary<string, InteriorLocation>>();
        public string PackDir;

        public static InteriorCatalog Load(string root, string world)
        {
            string set = Sets.FirstOrDefault(s => File.Exists(Path.Combine(root, $"native_{s}_{world}.tsv")));
            if (set == null) return null;
            string path = Path.Combine(root, $"native_{set}_{world}.tsv");
            var inv = CultureInfo.InvariantCulture;
            float F(string s) => float.Parse(s, inv);
            var c = new InteriorCatalog { Set = set, PackDir = Path.Combine(root, "StreamPacks", world + "_" + set) };
            InteriorScene Scene(string name)
            {
                if (!c.Scenes.TryGetValue(name, out InteriorScene s)) c.Scenes[name] = s = new InteriorScene { Name = name };
                return s;
            }
            foreach (string line in File.ReadAllLines(path))
            {
                string[] f = line.Split('\t');
                if (f.Length < 2) continue;
                switch (f[0])
                {
                    case "S":
                        InteriorScene s = Scene(f[1]);
                        s.XmlEntities = int.Parse(f[3]);
                        s.NavPrefab = f[4] == "-" ? null : f[4];
                        s.HasFloor = f[5] == "1";
                        string[] sz = f[7].Split(',');
                        s.Size = new Vec3(F(sz[0]), F(sz[1]), F(sz[2]));
                        break;
                    case "P":
                        Scene(f[1]).Pieces.Add((f[2], f[3], new Vec2(F(f[4]), F(f[5]))));
                        break;
                    case "M":
                        Scene(f[1]).Markers.Add(new InteriorMarker
                        {
                            Name = f[2], Local = new Vec3(F(f[3]), F(f[4]), F(f[5])), RotZ = F(f[6]),
                            Tags = f.Length > 7 && f[7].Length > 0 ? f[7].Split(',') : new string[0],
                        });
                        break;
                    case "T":
                        Scene(f[1]).SpawnSpots.Add(new SpawnSpot
                        {
                            Position = new Vec3(F(f[2]), F(f[3]), F(f[4])), Facing = new Vec2(F(f[5]), F(f[6])),
                            Tags = f[7].Length > 0 ? f[7].Split(',') : new string[0], Prefab = f.Length > 8 ? f[8] : "",
                        });
                        break;
                    case "A":
                        foreach (string kv in f[2].Split(';'))
                        {
                            int eq = kv.IndexOf('=');
                            if (eq > 0) Scene(f[1]).Atmosphere[kv.Substring(0, eq)] = kv.Substring(eq + 1);
                        }
                        break;
                    case "N":
                        InteriorScene ns = Scene(f[2]);
                        ns.CombinedPrefab = f[1];
                        ns.CombinedId = int.Parse(f[3]);
                        ns.CombinedDz = F(f[4]);
                        break;
                    case "L":
                        var l = new InteriorLocation { Settlement = f[1], Location = f[2] };
                        for (int k = 0; k < 4; k++) l.Scenes[k] = f[3 + k];
                        if (f.Length >= 13 && f[7] != "nan")
                        {
                            l.HasDoor = true;
                            l.Door = new Vec3(F(f[7]), F(f[8]), F(f[9]));
                            l.DoorForward = new Vec3(F(f[10]), F(f[11]), F(f[12]));
                        }
                        if (!c.Locations.TryGetValue(l.Settlement, out var byId)) c.Locations[l.Settlement] = byId = new Dictionary<string, InteriorLocation>();
                        byId[l.Location] = l;
                        break;
                }
            }
            if (BattleSettings.LowerTownHouses) ApplyHouseDoors(c, root, world, inv);
            return c;
        }

        /// <summary>A city's house doors in its lower town (lower_town_houses; CITIES_1200.md 4.6): `native_house_doors_&lt;world&gt;.tsv`, tab separated,
        /// <code>settlement  location  x  y  z  fx  fy  fz</code> -- the location (house_2, house_3: the houses of the native core nobody enters) now
        /// has its door at the door of a house in the new districts, as the passage prefab's origin and forward axis would give it. The world
        /// builder writes the rows when it places the blocks; the house's scene (the interior) stays the location's own. No file: nothing changes.</summary>
        private static void ApplyHouseDoors(InteriorCatalog c, string root, string world, CultureInfo inv)
        {
            string path = Path.Combine(root, $"native_house_doors_{world}.tsv");
            if (!File.Exists(path)) return;
            int n = 0;
            foreach (string line in File.ReadLines(path))
            {
                string[] f = line.Split('	');
                if (f.Length < 8 || line.StartsWith("#")) continue;
                if (!c.Locations.TryGetValue(f[0], out var byId) || !byId.TryGetValue(f[1], out InteriorLocation l)) continue;
                if (!float.TryParse(f[2], NumberStyles.Float, inv, out float x) || !float.TryParse(f[3], NumberStyles.Float, inv, out float y) || !float.TryParse(f[4], NumberStyles.Float, inv, out float z) ||
                    !float.TryParse(f[5], NumberStyles.Float, inv, out float fx) || !float.TryParse(f[6], NumberStyles.Float, inv, out float fy) || !float.TryParse(f[7], NumberStyles.Float, inv, out float fz)) continue;
                l.HasDoor = true;
                l.Door = new Vec3(x, y, z);
                l.DoorForward = new Vec3(fx, fy, fz);
                n++;
            }
            if (n > 0) Log.Info($"interiors: {n} house doors moved into the lower towns ({Path.GetFileName(path)})");
        }

        /// <summary>The scene of a settlement's location at a wall level (Location.GetSceneName: empty falls back to level 0).</summary>
        public static string SceneAt(InteriorLocation l, int level)
        {
            string s = level >= 0 && level < 4 ? l.Scenes[level] : "";
            return string.IsNullOrEmpty(s) ? l.Scenes[0] : s;
        }
    }
}
