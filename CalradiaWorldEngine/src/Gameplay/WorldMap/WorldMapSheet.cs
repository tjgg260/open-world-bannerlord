using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>A landmark of the traveller sheet's table (peak, lake, strait, cape, sea), world metres.</summary>
    public sealed class MapLandmark
    {
        public string Kind, Name;
        public Vec2 Position;
    }

    /// <summary>A road link of the traveller sheet (a native fortification neighbour pair): world-metre polyline, days.</summary>
    public sealed class MapRoadLink
    {
        public string A, C;
        public float Days, Metres;
        public bool Main;
        public Vec2[] Points;
        public (Vec2 At, bool Bridge)[] Crossings;
    }

    /// <summary>
    /// One baked sheet (tools/world/map_prototype/bake.py): its texture and atlas files, and the transform between world
    /// metres and the texture's UV (MAP_UI_DESIGN.md 4 and 9.6). World (scene) metres: x east, y north, origin at the
    /// south-west corner. The sheet: p = (x / W * MS, (1 - y / W) * MS) in the map square (source pixels), plus the
    /// traveller warp D(p) (bilinear on an n x n grid), plus the frame B; UV = source pixel / source image size (the DDS
    /// is the whole source image resampled). The inverse uses the stored inverse grid E (crude sheet) or fixed-point steps.
    /// </summary>
    public sealed class WorldMapSheet
    {
        public string Style, Stamp, Folder, TextureFile, AtlasFile;
        public string[] AtlasCells = new string[0];
        public int AtlasGrid = 8;
        public float World, B, MS, SourceSize;
        public bool Crude;
        public float DayMarchMetres = 3900f;
        public readonly List<MapLandmark> Landmarks = new List<MapLandmark>();
        public readonly List<MapRoadLink> Links = new List<MapRoadLink>();
        /// <summary>Settlement ids drawn on the sheet (traveller: all towns and castles, a few villages; precise: none --
        /// its icons are live).</summary>
        public readonly HashSet<string> Drawn = new HashSet<string>();
        public readonly Dictionary<string, string> NamesAsWritten = new Dictionary<string, string>();

        private int _n, _m;
        private float[] _dx, _dy, _ex, _ey;
        /// <summary>map_sheet_window_origin (D084): sheet metres minus scene metres -- a window world's origin on the whole map's
        /// bake (Logic/MapSheetFrame), zero otherwise. Callers pass and get scene metres; landmarks and links are kept in scene metres.</summary>
        public Vec2 SceneOffset { get; private set; } = Vec2.Zero;

        public bool HasWarp => _dx != null;

        /// <summary>The map bakes of the world being played: GUI/MapTextures/&lt;world&gt; when that world has bakes of its
        /// own (the 1.5x world cwe_naval_x15: its roads and coast are drawn at its scale; render_map.py --scene &lt;world&gt;
        /// --bake-out ...\&lt;world&gt;), else GUI/MapTextures (the whole map's).</summary>
        public static string FolderFor(string root)
        {
            string folder = Path.Combine(root, "GUI", "MapTextures");
            string own = Path.Combine(folder, LivingWorld.Scene);
            return Directory.Exists(own) ? own : folder;
        }

        /// <summary>The newest bake of a style in a folder (cwe_map_current_&lt;style&gt;.txt), or null.</summary>
        public static WorldMapSheet Load(string folder, string style)
        {
            string pointer = Path.Combine(folder, $"cwe_map_current_{style}.txt");
            if (!File.Exists(pointer)) return null;
            string stamp = File.ReadAllText(pointer).Trim();
            string json = Path.Combine(folder, $"cwe_map_{style}_{stamp}.json");
            if (!File.Exists(json)) return null;
            JObject o = JObject.Parse(File.ReadAllText(json));
            var s = new WorldMapSheet { Style = style, Stamp = stamp, Folder = folder };
            s.TextureFile = (string)o["texture"];
            s.AtlasFile = (string)o["atlas"];
            s.AtlasCells = o["atlas_cells"]?.ToObject<string[]>() ?? new string[0];
            s.AtlasGrid = (int?)o["atlas_grid"] ?? 8;
            s.World = (float)o["world_size_m"];
            JArray rect = (JArray)o["source_map_rect"] ?? (JArray)o["map_rect"];
            s.B = (float)rect[0];
            s.MS = (float)rect[2];
            s.SourceSize = (float)(((JArray)o["source_image_size"] ?? (JArray)o["image_size"])[0]);
            s.Crude = (bool?)o["crude"] ?? false;
            s.DayMarchMetres = (float?)o["day_march_m"] ?? 3900f;
            foreach (JToken l in (JArray)o["landmarks"] ?? new JArray())
                s.Landmarks.Add(new MapLandmark { Kind = (string)l["kind"], Name = (string)l["name"], Position = new Vec2((float)l["x"], (float)l["y"]) });
            foreach (JToken l in (JArray)o["links"] ?? new JArray())
            {
                s.Links.Add(new MapRoadLink
                {
                    A = (string)l["a"], C = (string)l["c"], Days = (float)l["days"], Metres = (float)l["m"], Main = (bool)l["main"],
                    Points = ((JArray)l["world"]).Select(p => new Vec2((float)p[0], (float)p[1])).ToArray(),
                    Crossings = ((JArray)l["cross"] ?? new JArray()).Select(p => (new Vec2((float)p[0], (float)p[1]), (bool)p[2])).ToArray(),
                });
            }
            foreach (JToken d in (JArray)o["drawn"] ?? new JArray()) s.Drawn.Add((string)d);
            if (o["names_as_written"] is JObject names)
                foreach (KeyValuePair<string, JToken> kv in names) s.NamesAsWritten[kv.Key] = (string)kv.Value;
            string bin = (string)o["warp_bin"];
            if (bin != null && File.Exists(Path.Combine(folder, bin))) s.ReadWarp(Path.Combine(folder, bin));
            if (BattleSettings.MapSheetWindowOrigin)
            {
                Vec2 origin = LivingWorld.Origin;
                Logic.MapSheetFrame.Offset(origin.x, origin.y, Logic.MapSheetFrame.IsOwnBake(folder, LivingWorld.Scene), out float dx, out float dy);
                if (dx != 0f || dy != 0f)
                {
                    var off = new Vec2(dx, dy);
                    s.SceneOffset = off;
                    foreach (MapLandmark l in s.Landmarks) l.Position -= off;
                    foreach (MapRoadLink l in s.Links)
                    {
                        for (int i = 0; i < l.Points.Length; i++) l.Points[i] -= off;
                        for (int i = 0; i < l.Crossings.Length; i++) l.Crossings[i] = (l.Crossings[i].Item1 - off, l.Crossings[i].Item2);
                    }
                    Log.Info($"world map: the whole map's {style} sheet on window world {LivingWorld.Scene}: scene points moved by its origin ({dx:F0}, {dy:F0})");
                }
            }
            return s;
        }

        private void ReadWarp(string path)
        {
            using (var r = new System.IO.BinaryReader(File.OpenRead(path)))
            {
                if (new string(r.ReadChars(4)) != "CWEW") throw new InvalidDataException("not a warp grid file");
                _n = r.ReadInt32();
                _dx = ReadFloats(r, _n * _n);
                _dy = ReadFloats(r, _n * _n);
                _m = r.ReadInt32();
                if (_m > 0)
                {
                    _ex = ReadFloats(r, _m * _m);
                    _ey = ReadFloats(r, _m * _m);
                }
            }
        }

        private static float[] ReadFloats(System.IO.BinaryReader r, int count)
        {
            byte[] b = r.ReadBytes(count * 4);
            var f = new float[count];
            Buffer.BlockCopy(b, 0, f, 0, b.Length);
            return f;
        }

        /// <summary>Bilinear on an n x n grid spanning [0, MS] (row = y), clamped (traveller.Warp.D / .E).</summary>
        private Vec2 Sample(float[] gx, float[] gy, int n, float px, float py)
        {
            float f = (n - 1) / MS;
            float u = MathF.Clamp(px * f, 0f, n - 1.0001f), v = MathF.Clamp(py * f, 0f, n - 1.0001f);
            int i = (int)v, j = (int)u;
            float fu = u - j, fv = v - i;
            float S(float[] g) => (g[i * n + j] * (1 - fu) + g[i * n + j + 1] * fu) * (1 - fv) + (g[(i + 1) * n + j] * (1 - fu) + g[(i + 1) * n + j + 1] * fu) * fv;
            return new Vec2(S(gx), S(gy));
        }

        /// <summary>World metres -> map-square source pixels, before the warp.</summary>
        private Vec2 Square(Vec2 world) => new Vec2((world.x + SceneOffset.x) / World * MS, (1f - (world.y + SceneOffset.y) / World) * MS);

        /// <summary>World metres -> source pixels on the sheet (with the warp).</summary>
        public Vec2 WorldToSheetPx(Vec2 world)
        {
            Vec2 p = Square(world);
            if (_dx != null) p += Sample(_dx, _dy, _n, p.x, p.y);
            return new Vec2(B + p.x, B + p.y);
        }

        /// <summary>World metres -> texture UV (0..1 across the whole sheet image, v down).</summary>
        public Vec2 WorldToUV(Vec2 world)
        {
            Vec2 s = WorldToSheetPx(world);
            return new Vec2(s.x / SourceSize, s.y / SourceSize);
        }

        /// <summary>Texture UV -> world metres (a click, a pin): the stored inverse, or fixed-point steps (fine sheet).</summary>
        public Vec2 UVToWorld(Vec2 uv)
        {
            var q = new Vec2(uv.x * SourceSize - B, uv.y * SourceSize - B);
            Vec2 p = q;
            if (_ex != null) p = q + Sample(_ex, _ey, _m, q.x, q.y);
            else if (_dx != null)
                for (int k = 0; k < 4; k++) p = q - Sample(_dx, _dy, _n, p.x, p.y);
            return new Vec2(p.x / MS * World - SceneOffset.x, (1f - p.y / MS) * World - SceneOffset.y);
        }

        /// <summary>Sheet pixels per source pixel at a world point (sqrt det J of the warp): a ring of a given ground size
        /// is drawn this much bigger or smaller (Warp.local_scale).</summary>
        public float LocalScale(Vec2 world)
        {
            if (_dx == null) return 1f;
            Vec2 p = Square(world);
            const float h = 4f;
            Vec2 F(float x, float y) => new Vec2(x, y) + Sample(_dx, _dy, _n, x, y);
            Vec2 a = F(p.x - h, p.y), b = F(p.x + h, p.y), c = F(p.x, p.y - h), d = F(p.x, p.y + h);
            float j = ((b.x - a.x) * (d.y - c.y) - (b.y - a.y) * (d.x - c.x)) / (4 * h * h);
            return (float)Math.Sqrt(Math.Max(1e-6, j));
        }

        /// <summary>Metres on the ground -> UV units across the sheet at a world point (rings, circles).</summary>
        public float MetresToUV(Vec2 world, float metres) => metres / World * MS / SourceSize * LocalScale(world);

        /// <summary>The name a settlement carries on this sheet (the scribe's spelling where it differs).</summary>
        public string NameOnSheet(string settlementId, string name) => NamesAsWritten.TryGetValue(settlementId, out string n) ? n : name;
    }
}
