using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// R-133 step 4 (the user 2026-11-29: "D", water from real water physics): the 2D bake's per-section flow, read from
    /// water_flow_&lt;scene&gt;.tsv (tools/world/water_bake.py). Each ribbon section has five vertex colours, left to right as
    /// WaterRibbons draws them, packed as water_bake.encode_colour packs them: 0xAARRGGBB with r the flow along the river
    /// (0.5 + 0.5 cos), g across it (0.5 - 0.5 sin), b the strength and a the white water; then the five speeds, foams and
    /// depths. Rows join the ribbon file by (reach, i): i is the section's place in its reach in the ribbon file, 0 at the head
    /// (water_flow v2, 2026-11-30). v1 joined by the line point k, which a fall's face and foot and the end caps share with
    /// their neighbours (15 of vc11's 350 sections took another's row), so a v1 file is refused (<see cref="OldKeys"/>).
    /// Native's local water shader reads only the vertex alpha (watermap.rsh: Output.RGBColor.a = vertex alpha; the RGB is read
    /// nowhere outside a debug view), so <see cref="ForNative"/> sets alpha to 255: the native look is untouched. Our river shader
    /// (R-133 step 5, cwe_river_water_surface.rs) reads all four, so only it gets <see cref="Colours"/> as baked.
    /// Pure (no game types): xUnit WaterFlowBakeTests.
    /// </summary>
    public sealed class WaterFlowBake
    {
        public const int Across = 5;

        public sealed class Row
        {
            public uint[] Colours = new uint[Across];
            public float[] Speed = new float[Across], Foam = new float[Across], Depth = new float[Across];

            /// <summary>Mean speed over the wet vertices (depth over 2 cm), 0 if none.</summary>
            public float MeanWetSpeed
            {
                get
                {
                    float s = 0f;
                    int n = 0;
                    for (int m = 0; m < Across; m++) if (Depth[m] > 0.02f) { s += Speed[m]; n++; }
                    return n > 0 ? s / n : 0f;
                }
            }

            public float MaxFoam
            {
                get
                {
                    float f = 0f;
                    for (int m = 0; m < Across; m++) f = Math.Max(f, Foam[m]);
                    return f;
                }
            }
        }

        private readonly Dictionary<long, Row> _rows = new Dictionary<long, Row>();
        public int Count => _rows.Count;
        public int Bad { get; private set; }

        private static long Key(int reach, int k) => ((long)reach << 32) | (uint)k;

        public bool TryGet(int reach, int i, out Row row) => _rows.TryGetValue(Key(reach, i), out row);

        /// <summary>A v1 file (joined by the line point k): no rows are kept; rebake it (tools/world/water_bake.py).</summary>
        public bool OldKeys { get; private set; }

        /// <summary>The file's lines (comments and blanks skipped; a malformed row is counted in <see cref="Bad"/> and left out).</summary>
        public static WaterFlowBake Parse(IEnumerable<string> lines)
        {
            var b = new WaterFlowBake();
            var inv = CultureInfo.InvariantCulture;
            foreach (string line in lines)
            {
                if (!string.IsNullOrEmpty(line) && line.StartsWith("# water_flow v1", StringComparison.Ordinal)) b.OldKeys = true;
                if (string.IsNullOrEmpty(line) || line[0] == '#') continue;
                string[] t = line.Split('\t');
                if (t.Length < 2 + 4 * Across) { b.Bad++; continue; }
                try
                {
                    var r = new Row();
                    int reach = int.Parse(t[0], inv), k = int.Parse(t[1], inv);
                    for (int m = 0; m < Across; m++)
                    {
                        r.Colours[m] = uint.Parse(t[2 + m], NumberStyles.HexNumber, inv);
                        r.Speed[m] = float.Parse(t[2 + Across + m], inv);
                        r.Foam[m] = float.Parse(t[2 + 2 * Across + m], inv);
                        r.Depth[m] = float.Parse(t[2 + 3 * Across + m], inv);
                    }
                    b._rows[Key(reach, k)] = r;
                }
                catch (FormatException) { b.Bad++; }
                catch (OverflowException) { b.Bad++; }
            }
            if (b.OldKeys) { b.Bad += b._rows.Count; b._rows.Clear(); }
            return b;
        }

        /// <summary>The colour native's shader may be given: the bake's RGB (read nowhere natively) with alpha 255, as today.</summary>
        public static uint ForNative(uint c) => c | 0xFF000000u;

        /// <summary>Downstream ("+u") at the speed's strength, no foam: what our shader is given where no bake row is (water_bake's
        /// law: strength = clamp(0.425 + 0.25 v) x min(1, v / 0.1)). Never white: our shader reads alpha as foam.</summary>
        public static uint Neutral(float speed)
        {
            float s = Math.Max(0f, speed);
            float strength = Math.Min(1f, Math.Max(0f, 0.425f + 0.25f * s)) * Math.Min(1f, s / 0.1f);
            uint b = (uint)Math.Round(255f * strength);
            return (0u << 24) | (255u << 16) | (128u << 8) | b;
        }

        /// <summary>The colour a ribbon vertex is drawn with. Native's shader: white as today, or the bake with alpha 255. Ours: the
        /// bake, or <see cref="Neutral"/> at the section's speed where it has no row.</summary>
        public static uint Vertex(Row row, int m, bool ownShader, float speed) =>
            ownShader ? (row != null ? row.Colours[m] : Neutral(speed)) : (row != null ? ForNative(row.Colours[m]) : 0xFFFFFFFFu);
    }
}
