using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// inn_rooms (R-88, tools/design/ROADSIDE_INNS.md "Rooms inside the valley's inns"): a room laid out from native pieces inside one of our
    /// own runtime inn assets. The design is the table <c>ModuleData/cwe_inn_rooms.tsv</c>, tab separated, # comments, in the house's own frame:
    /// the asset's frame as CustomAssets places it (x along the front, y into the house, z up from its base). Rows, by their first column:
    /// <code>
    /// house  model  x0 y0 x1 y1  ceiling  lining  floor_asset  [floor_min]  (the inner box: the walls' inner faces; ceiling: the lowest beam or ceiling over the
    ///                                                         house's base; floor_min: the floor never lower than this over the base, above a slab or plinth
    ///                                                         the house's own model has inside)
    /// block  model  x0 y0 x1 y1  note                            (a solid part of the house inside the box: a chimney stack)
    /// keep   model  x0 y0 x1 y1  note                            (floor kept clear of furniture, still walked on: a door's way)
    /// door   model  in_x in_y in_yaw  out_x out_y out_yaw  wall_y (inside and outside spots; the front wall's y)
    /// prop   model  prefab x y z yaw  [tag]  [scale]            (a native prop at its origin; tag "-" for none when a scale follows)
    /// size   prefab x0 x1 y0 y1 z0 z1  source                    (a prefab's mesh bounds in its own frame: measured by a mesh dump, or "est"; any model)
    /// spot   model  role x y yaw                                 (where a person of that role stands; a chair's own sitting point serves a seated one)
    /// only   model  site_id                                      (the rooms of this model are only for these sites; no only row: every site of the model)
    /// </code>
    /// Angles are degrees, 0 facing +y. Pure: the xUnit project compiles it (InnRoomRulesTests), and its gates run over the shipped table.
    /// </summary>
    public static class InnRoomRules
    {
        public const float FloorOverGround = 0.05f;   // m: the floor over the highest ground inside, so no ground shows through it
        public const float MinClear = 2.3f;           // m: under the lowest beam; less and the inn stays shut
        public const float NavCell = 0.5f;            // m: the floor's navmesh cells
        public const float NavMargin = 0.3f;          // m: kept clear of furniture and walls by the navmesh (an agent's radius)
        public const float SpotClear = 0.45f;         // m: a standing person's spot from furniture and walls (centres)
        public const float BrawlFloor = 4.5f;         // m across: a free circle for the brawl (a ring of patrons round two fighters)

        public struct Box
        {
            public float X0, Y0, X1, Y1;
            public Box(float x0, float y0, float x1, float y1) { X0 = Math.Min(x0, x1); Y0 = Math.Min(y0, y1); X1 = Math.Max(x0, x1); Y1 = Math.Max(y0, y1); }
            public bool Contains(float x, float y, float margin = 0f) => x >= X0 - margin && x <= X1 + margin && y >= Y0 - margin && y <= Y1 + margin;
            public bool Overlaps(Box b, float margin = 0f) => X0 - margin < b.X1 && b.X0 < X1 + margin && Y0 - margin < b.Y1 && b.Y0 < Y1 + margin;
            /// <summary>Distance from a point to the box (0 inside).</summary>
            public float Distance(float x, float y)
            {
                float dx = Math.Max(Math.Max(X0 - x, 0f), x - X1), dy = Math.Max(Math.Max(Y0 - y, 0f), y - Y1);
                return (float)Math.Sqrt(dx * dx + dy * dy);
            }
            public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0:F2},{1:F2})-({2:F2},{3:F2})", X0, Y0, X1, Y1);
        }

        /// <summary>A prefab's mesh bounds in its own frame (a mesh dump's vertices, or an estimate).</summary>
        public sealed class Size
        {
            public float X0, X1, Y0, Y1, Z0, Z1;
            public string Source;
        }

        public sealed class Prop
        {
            public string Prefab, Tag;
            public float X, Y, Z, Yaw, Scale = 1f;
            public Size Size;   // null: no size row (a fault)
            /// <summary>Its footprint in the house frame: its own bounds, scaled, turned by the yaw about its origin (x' = x cos - y sin, y' = x sin + y cos, the
            /// engine's RotateAboutUp), the box round them, moved to (X, Y).</summary>
            public Box Footprint
            {
                get
                {
                    if (Size == null) return new Box(X, Y, X, Y);
                    double a = Yaw * Math.PI / 180.0;
                    float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                    float lo_x = float.MaxValue, lo_y = float.MaxValue, hi_x = float.MinValue, hi_y = float.MinValue;
                    foreach (float lx in new[] { Size.X0, Size.X1 })
                        foreach (float ly in new[] { Size.Y0, Size.Y1 })
                        {
                            float wx = (lx * c - ly * s) * Scale, wy = (lx * s + ly * c) * Scale;
                            lo_x = Math.Min(lo_x, wx); hi_x = Math.Max(hi_x, wx); lo_y = Math.Min(lo_y, wy); hi_y = Math.Max(hi_y, wy);
                        }
                    return new Box(X + lo_x, Y + lo_y, X + hi_x, Y + hi_y);
                }
            }
            /// <summary>Its top and bottom over the floor.</summary>
            public float Top => Z + (Size?.Z1 ?? 0f) * Scale;
            public float Bottom => Z + (Size?.Z0 ?? 0f) * Scale;
            /// <summary>Hung on a wall or set on a table (a torch, a candle, a mug): it does not stand on the floor.</summary>
            public bool OffFloor => Bottom > 0.5f;
        }

        public sealed class Spot
        {
            public string Role;
            public float X, Y, Yaw;
        }

        public sealed class Room
        {
            public string Model, Lining, FloorAsset;
            public Box Inner;
            public float Ceiling;
            /// <summary>The floor never lower than this over the base (the house's own slab or plinth top lies under it).</summary>
            public float FloorMin = FloorOverGround;
            public readonly List<(Box Box, string Note)> Blocks = new List<(Box, string)>();
            public readonly List<(Box Box, string Note)> Keep = new List<(Box, string)>();
            public float InX, InY, InYaw, OutX, OutY, OutYaw, WallY;
            public bool HasDoor;
            public readonly List<Prop> Props = new List<Prop>();
            public readonly List<Spot> Spots = new List<Spot>();
            /// <summary>The sites this model's room is for (empty: all of them). The relay's scope, 25 Nov: the inns, and of the alehouses only lp_alehouse_4.</summary>
            public readonly HashSet<string> Only = new HashSet<string>();
            public bool For(string siteId) => Only.Count == 0 || Only.Contains(siteId);

            /// <summary>Everything that stands on the floor: the blocks and the floor props' footprints.</summary>
            public IEnumerable<Box> Obstacles()
            {
                foreach (var b in Blocks) yield return b.Box;
                foreach (Prop p in Props) if (!p.OffFloor) yield return p.Footprint;
            }
        }

        // ---------------------------------------------------------------- the table

        public static Dictionary<string, Room> Read(IEnumerable<string> lines, List<string> bad)
        {
            var rooms = new Dictionary<string, Room>();
            if (lines == null) return rooms;
            var sizes = new Dictionary<string, Size>();
            int n = 0;
            foreach (string raw in lines)
            {
                n++;
                string line = raw?.TrimEnd('\r', '\n');
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                string[] f = line.Split('\t');
                if (f.Length < 2) { bad?.Add($"line {n}: no model"); continue; }
                string kind = f[0], model = f[1];
                if (kind == "size")
                {
                    try
                    {
                        Need(f, 8, n);
                        sizes[f[1]] = new Size { X0 = N(f[2]), X1 = N(f[3]), Y0 = N(f[4]), Y1 = N(f[5]), Z0 = N(f[6]), Z1 = N(f[7]), Source = f.Length > 8 ? f[8] : "" };
                    }
                    catch (FormatException e) { bad?.Add($"line {n}: {e.Message}"); }
                    continue;
                }
                if (kind != "house" && !rooms.ContainsKey(model)) { bad?.Add($"line {n}: {kind} for {model} before its house row"); continue; }
                try
                {
                    switch (kind)
                    {
                        case "house":
                            Need(f, 9, n);
                            rooms[model] = new Room { Model = model, Inner = new Box(N(f[2]), N(f[3]), N(f[4]), N(f[5])), Ceiling = N(f[6]), Lining = f[7], FloorAsset = f[8] };
                            if (f.Length > 9 && f[9].Length > 0) rooms[model].FloorMin = N(f[9]);
                            break;
                        case "block":
                            Need(f, 6, n);
                            rooms[model].Blocks.Add((new Box(N(f[2]), N(f[3]), N(f[4]), N(f[5])), f.Length > 6 ? f[6] : ""));
                            break;
                        case "keep":
                            Need(f, 6, n);
                            rooms[model].Keep.Add((new Box(N(f[2]), N(f[3]), N(f[4]), N(f[5])), f.Length > 6 ? f[6] : ""));
                            break;
                        case "door":
                            Need(f, 9, n);
                            Room r = rooms[model];
                            r.InX = N(f[2]); r.InY = N(f[3]); r.InYaw = N(f[4]); r.OutX = N(f[5]); r.OutY = N(f[6]); r.OutYaw = N(f[7]); r.WallY = N(f[8]); r.HasDoor = true;
                            break;
                        case "prop":
                            Need(f, 7, n);
                            rooms[model].Props.Add(new Prop
                            {
                                Prefab = f[2], X = N(f[3]), Y = N(f[4]), Z = N(f[5]), Yaw = N(f[6]),
                                Tag = f.Length > 7 && f[7].Length > 0 && f[7] != "-" ? f[7] : null,
                                Scale = f.Length > 8 && f[8].Length > 0 ? N(f[8]) : 1f,
                            });
                            break;
                        case "only":
                            Need(f, 3, n);
                            rooms[model].Only.Add(f[2]);
                            break;
                        case "spot":
                            Need(f, 6, n);
                            rooms[model].Spots.Add(new Spot { Role = f[2], X = N(f[3]), Y = N(f[4]), Yaw = N(f[5]) });
                            break;
                        default:
                            bad?.Add($"line {n}: unknown row kind '{kind}'");
                            break;
                    }
                }
                catch (FormatException e) { bad?.Add($"line {n}: {e.Message}"); }
            }
            // each prop's size from its prefab's size row (the rows may come in any order)
            foreach (Room r in rooms.Values)
                foreach (Prop p in r.Props)
                    p.Size = sizes.TryGetValue(p.Prefab, out Size s) ? s : null;
            return rooms;
        }

        private static void Need(string[] f, int k, int n)
        {
            if (f.Length < k) throw new FormatException($"{f[0]} row has {f.Length} columns, {k} wanted");
        }

        private static float N(string s)
        {
            if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || float.IsNaN(v)) throw new FormatException($"'{s}' is not a number");
            return v;
        }

        // ---------------------------------------------------------------- the floor and the clear height

        /// <summary>The floor's height over the house's base: the highest ground sampled inside the house, plus <see cref="FloorOverGround"/>; never below the base.</summary>
        public static float FloorRise(IEnumerable<float> groundOverBase)
        {
            float hi = 0f;
            foreach (float g in groundOverBase) if (!float.IsNaN(g) && g > hi) hi = g;
            return hi + FloorOverGround;
        }

        /// <summary>A room's floor over the base: over the highest ground inside (<see cref="FloorRise"/>) and never under its own <see cref="Room.FloorMin"/>.</summary>
        public static float RiseFor(Room r, IEnumerable<float> groundOverBase) => Math.Max(FloorRise(groundOverBase), r.FloorMin);

        /// <summary>The headroom under the room's lowest beam, with the floor at <paramref name="floorRise"/>.</summary>
        public static float Clear(Room r, float floorRise) => r.Ceiling - floorRise;

        public static bool Opens(Room r, float floorRise) => Clear(r, floorRise) >= MinClear;

        /// <summary>The inn's drinkers sit inside from this hour until morning (the player moment: a room full at dusk), or whenever it is dark.</summary>
        public const float EveningFrom = 17f, MorningAt = 5f;

        public static bool DrinkersIn(float hour, bool dark) => dark || hour >= EveningFrom || hour < MorningAt;

        /// <summary>Sample points inside the inner box, every <paramref name="step"/> m (the ground is read under each).</summary>
        public static List<(float X, float Y)> GroundSamples(Room r, float step = 0.5f)
        {
            var pts = new List<(float, float)>();
            for (float x = r.Inner.X0; x <= r.Inner.X1 + 1e-3f; x += step)
                for (float y = r.Inner.Y0; y <= r.Inner.Y1 + 1e-3f; y += step) pts.Add((Math.Min(x, r.Inner.X1), Math.Min(y, r.Inner.Y1)));
            return pts;
        }

        // ---------------------------------------------------------------- the navmesh

        /// <summary>The floor's navmesh cells (house frame): the inner box less <see cref="NavMargin"/> from the walls, on a <see cref="NavCell"/> grid, less every cell
        /// whose middle is within the margin of an obstacle. Each cell is (x0, y0, x1, y1).</summary>
        public static List<Box> NavCells(Room r)
        {
            var cells = new List<Box>();
            var obstacles = new List<Box>(r.Obstacles());
            float x0 = r.Inner.X0 + NavMargin, y0 = r.Inner.Y0 + NavMargin, x1 = r.Inner.X1 - NavMargin, y1 = r.Inner.Y1 - NavMargin;
            int nx = (int)Math.Floor((x1 - x0) / NavCell + 1e-4), ny = (int)Math.Floor((y1 - y0) / NavCell + 1e-4);
            // centre the grid in the box
            float ox = x0 + ((x1 - x0) - nx * NavCell) / 2f, oy = y0 + ((y1 - y0) - ny * NavCell) / 2f;
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                {
                    var c = new Box(ox + i * NavCell, oy + j * NavCell, ox + (i + 1) * NavCell, oy + (j + 1) * NavCell);
                    bool free = true;
                    foreach (Box b in obstacles) if (c.Overlaps(b, NavMargin)) { free = false; break; }
                    if (free) cells.Add(c);
                }
            return cells;
        }

        /// <summary>The cells joined into islands (by shared edges); the sizes, largest first.</summary>
        public static List<int> Islands(List<Box> cells)
        {
            var at = new Dictionary<(int, int), int>();
            for (int k = 0; k < cells.Count; k++) at[Key(cells[k])] = k;
            var seen = new bool[cells.Count];
            var sizes = new List<int>();
            for (int k = 0; k < cells.Count; k++)
            {
                if (seen[k]) continue;
                int size = 0;
                var stack = new Stack<int>();
                stack.Push(k);
                seen[k] = true;
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    size++;
                    (int i, int j) = Key(cells[c]);
                    foreach ((int di, int dj) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                        if (at.TryGetValue((i + di, j + dj), out int m) && !seen[m]) { seen[m] = true; stack.Push(m); }
                }
                sizes.Add(size);
            }
            sizes.Sort((a, b) => b.CompareTo(a));
            return sizes;
        }

        // (the cells of one grid: floor of x0 / cell differs by exactly 1 between neighbours)
        private static (int, int) Key(Box c) => ((int)Math.Floor(c.X0 / NavCell + 1e-3), (int)Math.Floor(c.Y0 / NavCell + 1e-3));

        /// <summary>The cell under a point, or -1.</summary>
        public static int CellAt(List<Box> cells, float x, float y)
        {
            for (int k = 0; k < cells.Count; k++) if (cells[k].Contains(x, y, 1e-3f)) return k;
            return -1;
        }

        // ---------------------------------------------------------------- the gates (the xUnit tests run them over the shipped table; the game logs them)

        /// <summary>What is wrong with a room's design, one line a fault (none: it passes). Gates 1-5 of ROADSIDE_INNS.md: inside the walls, nothing out,
        /// the door on the outward face, every spot clear, one island of navmesh.</summary>
        public static List<string> Faults(Room r)
        {
            var bad = new List<string>();
            if (r.Inner.X1 - r.Inner.X0 < 3f || r.Inner.Y1 - r.Inner.Y0 < 3f) bad.Add($"{r.Model}: inner box {r.Inner} is too small");
            // 1, 2: every prop inside the walls and under the ceiling
            foreach (Prop p in r.Props)
            {
                Box f = p.Footprint;
                if (f.X0 < r.Inner.X0 - 1e-3f || f.Y0 < r.Inner.Y0 - 1e-3f || f.X1 > r.Inner.X1 + 1e-3f || f.Y1 > r.Inner.Y1 + 1e-3f)
                    bad.Add($"{r.Model}: {p.Prefab} at ({p.X:F2},{p.Y:F2}) reaches {f}, outside the walls {r.Inner}");
                if (p.Size == null) { bad.Add($"{r.Model}: {p.Prefab} has no size row"); continue; }
                // (the floor rises with the ground, up to the ceiling less MinClear in a room that opens: a prop must fit under MinClear)
                if (p.Top > MinClear + 1e-3f)
                    bad.Add($"{r.Model}: {p.Prefab} at ({p.X:F2},{p.Y:F2}) reaches {p.Top:F2} m over the floor, over the lowest headroom an open room has ({MinClear:F1} m)");
                if (p.Bottom < -0.03f)
                    bad.Add($"{r.Model}: {p.Prefab} at ({p.X:F2},{p.Y:F2}) reaches {p.Bottom:F2} m, through the floor");
                foreach (var b in r.Blocks)
                    if (!p.OffFloor && f.Overlaps(b.Box)) bad.Add($"{r.Model}: {p.Prefab} at ({p.X:F2},{p.Y:F2}) stands in the {b.Note} {b.Box}");
                foreach (var k in r.Keep)
                    if (!p.OffFloor && f.Overlaps(k.Box)) bad.Add($"{r.Model}: {p.Prefab} at ({p.X:F2},{p.Y:F2}) stands in the {k.Note} {k.Box}, which is kept clear");
            }
            // floor props do not stand in each other (a chair may touch its table: 5 cm allowed)
            for (int a = 0; a < r.Props.Count; a++)
                for (int b = a + 1; b < r.Props.Count; b++)
                {
                    Prop p = r.Props[a], q = r.Props[b];
                    if (p.OffFloor || q.OffFloor) continue;
                    if (p.Footprint.Overlaps(q.Footprint, -0.05f)) bad.Add($"{r.Model}: {p.Prefab} at ({p.X:F2},{p.Y:F2}) and {q.Prefab} at ({q.X:F2},{q.Y:F2}) overlap");
                }
            // 3: the door
            if (!r.HasDoor) bad.Add($"{r.Model}: no door row");
            else
            {
                if (r.InY - r.WallY < 0.6f) bad.Add($"{r.Model}: the inside door spot is {r.InY - r.WallY:F2} m in from the wall (0.6 wanted)");
                if (r.WallY - r.OutY < 1.0f) bad.Add($"{r.Model}: the outside door spot is {r.WallY - r.OutY:F2} m out from the wall (1.0 wanted)");
                if (!r.Inner.Contains(r.InX, r.InY)) bad.Add($"{r.Model}: the inside door spot ({r.InX:F2},{r.InY:F2}) is outside the room");
            }
            // 4: spots clear, and the navmesh under them
            List<Box> cells = NavCells(r);
            var obstacles = new List<Box>(r.Obstacles());
            var spots = new List<(string, float, float)>();
            foreach (Spot s in r.Spots) if (s.Role != "brawl") spots.Add((s.Role, s.X, s.Y));
            if (r.HasDoor) spots.Add(("door", r.InX, r.InY));
            foreach ((string role, float x, float y) in spots)
            {
                float wall = Math.Min(Math.Min(x - r.Inner.X0, r.Inner.X1 - x), Math.Min(y - r.Inner.Y0, r.Inner.Y1 - y));
                if (wall < SpotClear - 1e-3f) bad.Add($"{r.Model}: {role} spot ({x:F2},{y:F2}) is {wall:F2} m from a wall");
                foreach (Box b in obstacles)
                    if (b.Distance(x, y) < SpotClear - 1e-3f && role != "keeper") bad.Add($"{r.Model}: {role} spot ({x:F2},{y:F2}) is {b.Distance(x, y):F2} m from furniture {b}");
                if (CellAt(cells, x, y) < 0 && NearestCell(cells, x, y) > NavCell) bad.Add($"{r.Model}: {role} spot ({x:F2},{y:F2}) has no navmesh within {NavCell} m");
            }
            foreach (Spot s in r.Spots)
            {
                if (s.Role != "brawl") continue;
                float rad = BrawlFloor / 2f;
                foreach (Box b in obstacles)
                    if (b.Distance(s.X, s.Y) < rad) bad.Add($"{r.Model}: the brawl floor round ({s.X:F2},{s.Y:F2}) has furniture {b} {b.Distance(s.X, s.Y):F2} m from its middle ({rad:F1} wanted)");
                float wall = Math.Min(Math.Min(s.X - r.Inner.X0, r.Inner.X1 - s.X), Math.Min(s.Y - r.Inner.Y0, r.Inner.Y1 - s.Y));
                if (wall < rad - 1e-3f) bad.Add($"{r.Model}: the brawl floor round ({s.X:F2},{s.Y:F2}) is {wall:F2} m from a wall ({rad:F1} wanted)");
            }
            // 5: one island
            List<int> islands = Islands(cells);
            if (cells.Count == 0) bad.Add($"{r.Model}: no navmesh cells");
            else if (islands.Count > 1) bad.Add($"{r.Model}: the floor's navmesh is {islands.Count} islands ({string.Join(", ", islands)} cells)");
            return bad;
        }

        private static float NearestCell(List<Box> cells, float x, float y)
        {
            float best = float.MaxValue;
            foreach (Box c in cells) best = Math.Min(best, c.Distance(x, y));
            return best;
        }
    }
}
