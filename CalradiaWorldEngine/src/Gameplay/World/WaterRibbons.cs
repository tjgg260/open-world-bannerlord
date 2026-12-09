using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// One Water Field stage 3 (R-50; the user 2026-11-14: "Rivers that slope to the sea I approve"): the sloped rivers drawn as
    /// ribbons near the player. A world built with --river-slope-reaches has no flat planes on its wide upper channels; instead
    /// water_ribbons_&lt;scene&gt;.tsv (tools/world/water_slopes.py) lists their cross-sections downstream -- centre, the two
    /// edges buried in the banks, the level W, a fall flag -- and water_field.py v2 adds each section's five vertex heights
    /// from the field itself, so what is drawn is what the engine's water lookup returns (swimming, wading, ships).
    ///
    /// Each reach is cut into chunks of <see cref="ChunkSections"/> sections. A chunk within water_draw_radius of the player is
    /// meshed: its vertices on a worker (pure arithmetic on the loaded arrays), the mesh itself on the main thread inside
    /// water_ribbons_budget_ms; beyond the radius plus <see cref="RemoveMargin"/> it is removed. Texture u runs downstream
    /// (metres along the centre line / water_ribbons_uv_m) and v across, so one "+u" flow map flows the right way round
    /// every bend (native's use_flowmap on wat_canal_clear_2, as RiverFlow does for the planes). A fall face is part of its
    /// chunk's mesh (the steep quad from a fall's top section to its foot), at full foam power -- which the native local water
    /// shader never draws (compute_water_foam is not called: NATIVE_FINDINGS.md "Local water draws no foam", R-133), so a fall
    /// face shows no white water of its own today; the value waits for our own river shader (R-133 step 5).
    ///
    /// Switch water_ribbons (default 0; R-50 owner, built 2026-11-14, not yet run). Hand-over to the War Sails look (S5's
    /// stage V2): <see cref="DrawnElsewhere"/>, when set, is asked at a chunk's centre before it is meshed; true = that water
    /// is drawn by V2, so no ribbon. Today nothing sets it (S5, 11-14): V2 draws one level per 8 m cell, so a sloped reach
    /// handed to it would show stairs; every ribbon cell carries palette flag 8 ("drawn by ribbons") and V2 leaves those cells
    /// alone. S5 says when V2 reads bilinear corners; then V2 sets this through WaterField.LevelAt's class (G), and only while
    /// WaterField.Active.
    /// </summary>
    public class WaterRibbons : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>S5's V2 sets this: (x, y) -> true where its own surface draws the water (class G), so the ribbon stays out.</summary>
        public static Func<float, float, bool> DrawnElsewhere;

        private const int Across = 5;              // vertices a section (water_field.ACROSS)
        private const int ChunkSections = 24;      // ~300 m of river a mesh
        private const float RemoveMargin = 300f, IdleMove = 50f;
        private const int FlowSlot = 14, Speeds = 4;

        // sections
        private float[] _x, _y, _w, _lx, _ly, _rx, _ry, _z, _s, _speed, _foam;
        private int[] _reach, _k;
        private uint[] _col;                       // per vertex (section x Across): the bake's colour (WaterFlowBake.Vertex)
        /// <summary>R-133 step 5: true while our river shader's entry is installed (water_river_shader=1 with the shared hooks):
        /// the vertex colours are given as baked (alpha = foam). If our compile then never comes, native's shader draws them and
        /// reads only the alpha, which shows nothing on this material (the D036 run). False: alpha 255, as always.</summary>
        public static volatile bool OwnShader;
        private byte[] _fall;
        // chunks: sections [_c0, _c1] (the last one shared with the next chunk), centre and reach radius
        private int[] _c0, _c1;
        private float[] _cx, _cy, _cr, _cspeed, _cfoam;
        private GameEntity[] _live;
        private Task<Geom>[] _pending;
        private int _cursor, _passLeft = int.MaxValue, _visible, _made, _removed, _skipped;
        private bool _passDone, _failed, _loaded;
        private Vec2 _passFrom;
        private float _radius, _uvM, _logIn = 30f;
        private static readonly Material[] Mats = new Material[Speeds];
        private static Material _base;
        private static bool _flagsLogged;   // (the materials are made once a process, as Mats)
        private static RiverFlowTexture.Result _flow;   // R-133 step 5: the world-space flow texture's placement (OwnShader only)
        private static Texture _flowTex;

        private sealed class Geom
        {
            public Vec3[] P, N;
            public Vec2[] UV;
            public uint[] C;
            public int[] T;
        }

        public override void AfterStart()
        {
            for (int i = 0; i < Speeds; i++) Mats[i] = null;
            _base = null;
        }

        public override void OnMissionTick(float dt)
        {
            if (_failed || Mission.Scene == null || !BattleSettings.WaterRibbons) return;
            long perfStart = Perf.Start();
            try
            {
                if (!_loaded) { _loaded = true; if (!Load()) { _failed = true; return; } }
                Tick(dt);
            }
            catch (Exception e)
            {
                _failed = true;
                WorldHealth.Fail(nameof(WaterRibbons), e);
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private bool Load()
        {
            string file = System.IO.Path.Combine(WorldData.Root, $"water_ribbons_{Mission.SceneName}.tsv");
            if (!System.IO.File.Exists(file)) { Log.Info($"water ribbons: no {System.IO.Path.GetFileName(file)} (a world built without --river-slope-reaches)"); return false; }
            var inv = CultureInfo.InvariantCulture;
            var rows = new List<string[]>();
            foreach (string line in System.IO.File.ReadAllLines(file))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] t = line.Split('\t');
                if (t.Length >= 12) rows.Add(t);
            }
            int n = rows.Count;
            if (n < 2) return false;
            _x = new float[n]; _y = new float[n]; _w = new float[n]; _lx = new float[n]; _ly = new float[n]; _rx = new float[n]; _ry = new float[n];
            _z = new float[n * Across]; _s = new float[n]; _speed = new float[n]; _foam = new float[n]; _reach = new int[n]; _fall = new byte[n];
            _k = new int[n];
            int withZ = 0;
            for (int k = 0; k < n; k++)
            {
                string[] t = rows[k];
                _reach[k] = int.Parse(t[0], inv);
                _k[k] = int.Parse(t[2], inv);
                _x[k] = float.Parse(t[3], inv); _y[k] = float.Parse(t[4], inv); _w[k] = float.Parse(t[5], inv);
                _lx[k] = float.Parse(t[6], inv); _ly[k] = float.Parse(t[7], inv); _rx[k] = float.Parse(t[8], inv); _ry[k] = float.Parse(t[9], inv);
                _fall[k] = (byte)(t[10].Trim() == "1" ? 1 : 0);
                _speed[k] = t.Length > 12 ? float.Parse(t[12], inv) : 0.5f;
                _foam[k] = t.Length > 13 ? float.Parse(t[13], inv) : 0f;
                bool z = t.Length >= 14 + Across;
                if (z) withZ++;
                for (int m = 0; m < Across; m++) _z[k * Across + m] = z ? float.Parse(t[14 + m], inv) : _w[k];
                // metres along the centre line from the reach's start (texture u)
                _s[k] = k > 0 && _reach[k - 1] == _reach[k] ? _s[k - 1] + (float)Math.Sqrt((_x[k] - _x[k - 1]) * (_x[k] - _x[k - 1]) + (_y[k] - _y[k - 1]) * (_y[k] - _y[k - 1])) : 0f;
            }
            // R-133 step 5, the square end caps (water_ribbons_end_taper): an end that meets no other water narrows to a point
            if (BattleSettings.WaterRibbonsEndTaper)
            {
                float[] ef = RibbonEnds.Factors(_reach, _lx, _ly, _rx, _ry);
                int tapered = 0;
                for (int k = 0; k < n; k++)
                {
                    if (ef[k] >= 1f) continue;
                    if (ef[k] <= RibbonEnds.EndWidth) tapered++;
                    float cx = (_lx[k] + _rx[k]) * 0.5f, cy = (_ly[k] + _ry[k]) * 0.5f;
                    _lx[k] = cx + (_lx[k] - cx) * ef[k]; _ly[k] = cy + (_ly[k] - cy) * ef[k];
                    _rx[k] = cx + (_rx[k] - cx) * ef[k]; _ry[k] = cy + (_ry[k] - cy) * ef[k];
                }
                Log.Info($"water ribbons: {tapered} open ends narrowed to a point (water_ribbons_end_taper)");
            }
            // R-133 step 5: our river shader's entry, before the colours (they depend on it)
            OwnShader = false;
            if (BattleSettings.WaterRiverShader)
            {
                if (WaterRiverShader.Install(out string why)) OwnShader = true;
                else Log.Info($"water ribbons: our river shader not installed ({why}): native's shader");
            }
            // R-133: the 2D bake (water_ribbons_flow): speeds and foam per section, colours per vertex
            _col = new uint[n * Across];
            WaterFlowBake bake = BattleSettings.WaterRibbonsFlow ? LoadBake() : null;
            if (bake != null && bake.OldKeys) { Log.Info("water ribbons: the water_flow file is v1 (joined by the line point, which sections share): not used; rebake it (water_bake.py)"); bake = null; }
            int baked = 0;
            int place = 0;      // (the section's place in its reach: the flow file's join key, v2)
            for (int k = 0; k < n; k++)
            {
                place = k > 0 && _reach[k - 1] == _reach[k] ? place + 1 : 0;
                WaterFlowBake.Row row = null;
                if (bake != null && bake.TryGet(_reach[k], place, out row))
                {
                    baked++;
                    _speed[k] = row.MeanWetSpeed;
                    _foam[k] = row.MaxFoam;
                }
                for (int m = 0; m < Across; m++) _col[k * Across + m] = WaterFlowBake.Vertex(row, m, OwnShader, _speed[k]);
            }
            if (bake != null) Log.Info($"water ribbons: the 2D bake covers {baked} of {n} sections ({bake.Bad} bad rows)");
            // chunks
            var c0 = new List<int>(); var c1 = new List<int>();
            int a = 0;
            while (a < n - 1)
            {
                int b = a;
                while (b + 1 < n && _reach[b + 1] == _reach[a] && b - a < ChunkSections) b++;
                if (b > a) { c0.Add(a); c1.Add(b); }
                a = (b + 1 < n && _reach[b + 1] == _reach[a]) ? b : b + 1;   // (share the last section with the next chunk: no gap)
            }
            int nc = c0.Count;
            _c0 = c0.ToArray(); _c1 = c1.ToArray();
            _cx = new float[nc]; _cy = new float[nc]; _cr = new float[nc]; _cspeed = new float[nc]; _cfoam = new float[nc];
            for (int c = 0; c < nc; c++)
            {
                float sx = 0f, sy = 0f, sp = 0f, fo = 0f;
                int cnt = _c1[c] - _c0[c] + 1;
                for (int k = _c0[c]; k <= _c1[c]; k++) { sx += _x[k]; sy += _y[k]; sp += _speed[k]; fo = Math.Max(fo, _foam[k]); }
                _cx[c] = sx / cnt; _cy[c] = sy / cnt; _cspeed[c] = sp / cnt; _cfoam[c] = fo;
                float r = 0f;
                for (int k = _c0[c]; k <= _c1[c]; k++)
                {
                    r = Math.Max(r, Dist(_lx[k], _ly[k], _cx[c], _cy[c]));
                    r = Math.Max(r, Dist(_rx[k], _ry[k], _cx[c], _cy[c]));
                }
                _cr[c] = r;
            }
            _live = new GameEntity[nc];
            _pending = new Task<Geom>[nc];
            _radius = BattleSettings.WaterDrawRadius > 0f ? BattleSettings.WaterDrawRadius : 1500f;
            _uvM = Math.Max(0.5f, BattleSettings.WaterRibbonsUvM);
            // R-133 step 5 (water_surface.rs): the bake's flow as one world-space texture our pixel shader reads (slot 14)
            _flow = null;
            _flowTex = null;
            if (OwnShader)
            {
                Array.Clear(Mats, 0, Mats.Length);   // (the materials hold the flow texture: this world's, not the last one's)
                var sw = System.Diagnostics.Stopwatch.StartNew();
                _flow = RiverFlowTexture.Build(_lx, _ly, _rx, _ry, _speed, _col, Across, _c0, _c1);
                _flowTex = Texture.CreateFromByteArray(_flow.Rgba, _flow.Size, _flow.Size);
                if (_flowTex != null) _flowTex.SetTextureAsAlwaysValid();
                Log.Info($"water ribbons: flow texture {_flow.Size}x{_flow.Size} over {1f / _flow.InvExtent:F0} m from ({_flow.OriginX:F0},{_flow.OriginY:F0}), " +
                         $"{_flow.Filled} texels of water, {sw.ElapsedMilliseconds} ms" + (_flowTex == null ? " -- NOT CREATED: native's look" : ""));
                _flow.Rgba = null;   // (the engine holds its copy)
                if (_flowTex != null) WaterRiverShader.Place(_flow.OriginX, _flow.OriginY, _flow.InvExtent);
            }
            Log.Info($"water ribbons: {n} sections in {nc} chunks from {System.IO.Path.GetFileName(file)}" +
                     (withZ == n ? " (vertex heights from the field)" : $" ({n - withZ} sections without field heights: drawn at their planned W -- run water_field.py v2)") +
                     $"; meshed within {_radius:F0} m");
            return nc > 0;
        }

        private WaterFlowBake LoadBake()
        {
            string file = System.IO.Path.Combine(WorldData.Root, $"water_flow_{Mission.SceneName}.tsv");
            if (!System.IO.File.Exists(file)) { Log.Info($"water ribbons: water_ribbons_flow=1 but no {System.IO.Path.GetFileName(file)} (run tools/world/water_bake.py): as before"); return null; }
            return WaterFlowBake.Parse(System.IO.File.ReadAllLines(file));
        }

        private static float Dist(float ax, float ay, float bx, float by) => (float)Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));

        private void Tick(float dt)
        {
            Agent me = Mission.MainAgent;
            if (me == null) return;
            Vec2 here = FrameGovernor.Anchor.IsValid ? FrameGovernor.Anchor : me.Position.AsVec2;
            int n = _live.Length;
            if ((_logIn -= dt) <= 0f)
            {
                _logIn = 120f;
                Log.Info($"water ribbons: {_visible} of {n} chunks live ({_made} made, {_removed} removed, {_skipped} drawn elsewhere so far)" +
                         (OwnShader ? $"; our river shader: {WaterRiverShader.Redirects} compiles ours, {WaterRiverShader.Failures} failed" : ""));
            }
            if (OwnShader) WaterRiverShader.Tick();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double budget = Math.Max(0.1, BattleSettings.WaterRibbonsBudgetMs);
            // Meshes whose vertices are ready: made on the main thread, at most one a frame past the first (each is ~a few
            // hundred vertices).
            for (int c = 0; c < n && clock.Elapsed.TotalMilliseconds < budget; c++)
            {
                Task<Geom> p = _pending[c];
                if (p == null || !p.IsCompleted) continue;
                _pending[c] = null;
                if (p.IsFaulted || p.Result == null) continue;
                if (Dist(_cx[c], _cy[c], here.x, here.y) - _cr[c] > _radius) continue;   // (walked away while it was computed)
                // (armed BEFORE the first mesh is made: the engine may create its pixel shader inside Make, at SetMaterial / the
                // entity's first add -- vc13 run 3 (20261130_225432) armed just after it and saw no create of the ribbons' sums)
                if (OwnShader) WaterRiverShader.ArmAtFirstMesh();
                _live[c] = Make(p.Result, _cspeed[c], _cfoam[c]);
                if (_live[c] != null) { _visible++; _made++; }
            }
            // Idle until the player has moved IdleMove from where the last full pass started (WaterStreamer's rule).
            if (_passLeft == int.MaxValue) { _passLeft = n; _passFrom = here; }
            if (_passDone && (here - _passFrom).Length < IdleMove) return;
            if (_passDone) { _passDone = false; _passFrom = here; _passLeft = n; }
            for (int i = 0; i < n && _passLeft > 0 && (i < 128 || clock.Elapsed.TotalMilliseconds < budget); i++)
            {
                _passLeft--;
                if (_passLeft == 0) _passDone = true;
                int c = _cursor;
                _cursor = (_cursor + 1) % n;
                float d = Dist(_cx[c], _cy[c], here.x, here.y) - _cr[c];
                if (_live[c] == null && _pending[c] == null && d < _radius)
                {
                    if (DrawnElsewhere != null && DrawnElsewhere(_cx[c], _cy[c])) { _skipped++; continue; }
                    int cc = c;
                    _pending[c] = Task.Run(() => Build(cc));
                }
                else if (_live[c] != null && d > _radius + RemoveMargin)
                {
                    _live[c].Remove(0);
                    _live[c] = null;
                    _visible--;
                    _removed++;
                }
            }
        }

        /// <summary>A chunk's vertices (worker thread: arithmetic on the loaded arrays only, no engine calls).</summary>
        private Geom Build(int c)
        {
            int a = _c0[c], b = _c1[c];
            int ns = b - a + 1;
            var g = new Geom { P = new Vec3[ns * Across], N = new Vec3[ns * Across], UV = new Vec2[ns * Across], C = new uint[ns * Across], T = new int[(ns - 1) * (Across - 1) * 6] };
            for (int k = a; k <= b; k++)
            {
                float width = Dist(_lx[k], _ly[k], _rx[k], _ry[k]);
                for (int m = 0; m < Across; m++)
                {
                    float f = m / (float)(Across - 1);
                    int v = (k - a) * Across + m;
                    g.P[v] = new Vec3(_lx[k] + (_rx[k] - _lx[k]) * f, _ly[k] + (_ry[k] - _ly[k]) * f, _z[k * Across + m]);
                    g.UV[v] = new Vec2(_s[k] / _uvM, f * width / _uvM);
                    g.N[v] = new Vec3(0f, 0f, 1f);
                    g.C[v] = _col[k * Across + m];
                }
            }
            int t = 0;
            for (int k = a; k < b; k++)
            {
                int r0 = (k - a) * Across, r1 = r0 + Across;
                for (int m = 0; m < Across - 1; m++)
                {
                    // (left to right across, downstream along: the winding that faces up for a section's l -> r on the left
                    // of the flow; both windings are written for a fall face, which may be seen from below)
                    g.T[t++] = r0 + m; g.T[t++] = r1 + m; g.T[t++] = r1 + m + 1;
                    g.T[t++] = r0 + m; g.T[t++] = r1 + m + 1; g.T[t++] = r0 + m + 1;
                }
                if (_fall[k] != 0)
                {
                    // the fall face's normal: across x down the face
                    Vec3 across = g.P[r0 + Across - 1] - g.P[r0];
                    Vec3 down = g.P[r1 + Across / 2] - g.P[r0 + Across / 2];
                    Vec3 nrm = Vec3.CrossProduct(down, across).NormalizedCopy();
                    if (nrm.z < 0f) nrm = -nrm;
                    for (int m = 0; m < Across; m++) g.N[r0 + m] = nrm;
                }
            }
            return g;
        }

        private GameEntity Make(Geom g, float speed, float foam)
        {
            Material mat = MaterialFor(speed);
            if (mat == null) { _failed = true; return null; }
            Mesh mesh = Mesh.CreateMesh(true);
            UIntPtr lk = mesh.LockEditDataWrite();
            var corner = new int[g.P.Length];
            for (int v = 0; v < g.P.Length; v++) corner[v] = mesh.AddFaceCorner(g.P[v], g.N[v], g.UV[v], g.C[v], lk);
            for (int t = 0; t < g.T.Length; t += 3)
            {
                // (the winding: the face's normal must point up; test it on the positions and flip if not)
                Vec3 p0 = g.P[g.T[t]], p1 = g.P[g.T[t + 1]], p2 = g.P[g.T[t + 2]];
                float nz = (p1.x - p0.x) * (p2.y - p0.y) - (p1.y - p0.y) * (p2.x - p0.x);
                if (nz >= 0f) mesh.AddFace(corner[g.T[t]], corner[g.T[t + 1]], corner[g.T[t + 2]], lk);
                else mesh.AddFace(corner[g.T[t]], corner[g.T[t + 2]], corner[g.T[t + 1]], lk);
            }
            mesh.SetMaterial(mat);
            mesh.ComputeTangents();
            mesh.RecomputeBoundingBox();
            mesh.UnlockEditDataWrite(lk);
            // (water_surface.rs reads argument .w only (its random texture's scale); our shader's placement is compile-time
            // (WaterRiverShader.Place): debug v5 run 20261201_083502 found the mesh argument never reaches this draw)
            mesh.SetVectorArgument(10f, 0.13f * (0.6f + 0.5f * speed), 0.42f, 0.9f);
            // (.w is foam power: no effect in the native local water shader, see the class comment)
            mesh.SetVectorArgument2(6f, 0.18f * (0.6f + 0.5f * speed), 0.14f, 0.09f + 0.51f * foam);
            GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
            e.SetGlobalFrame(MatrixFrame.Identity);
            e.AddMesh(mesh);
            return e;
        }

        /// <summary>wat_canal_clear_2 with use_flowmap and a constant "+u" flow map (downstream along the ribbon's u), one a
        /// speed band (RiverFlow's texture convention: r = 0.5 + 0.5 cos a, g = 0.5 + 0.5 sin a, b the strength).</summary>
        private static Material MaterialFor(float speed)
        {
            int spd = Math.Max(0, Math.Min(Speeds - 1, (int)(speed / 0.65f)));
            if (Mats[spd] != null) return Mats[spd];
            if (_base == null) _base = Material.GetFromResource("wat_canal_clear_2");
            if (_base == null) { Log.Info("water ribbons: material wat_canal_clear_2 not found; off"); return null; }
            // (water_ribbons_material: another water material's colours and textures, drawn with the canal's exact flags)
            string want = BattleSettings.WaterRibbonsMaterial;
            Material look = null;
            if (!string.IsNullOrEmpty(want) && !string.Equals(want, "wat_canal_clear_2", StringComparison.OrdinalIgnoreCase))
            {
                look = Material.GetFromResource(want);
                if (look == null && !_flagsLogged) Log.Info($"water ribbons: water_ribbons_material {want} not found: wat_canal_clear_2");
                else if (look != null && !string.Equals(look.GetShader()?.Name, _base.GetShader()?.Name, StringComparison.OrdinalIgnoreCase))
                {
                    // (the canal's flags are bits of ITS shader's list: another shader's material can't take them)
                    if (!_flagsLogged) Log.Info($"water ribbons: water_ribbons_material {want} is drawn by shader {look.GetShader()?.Name ?? "?"}, not {_base.GetShader()?.Name ?? "?"}: wat_canal_clear_2");
                    look = null;
                }
            }
            float strength = Math.Max(0.2f, Math.Min(1f, (0.35f + 0.25f * (spd * 0.65f + 0.3f)) * BattleSettings.RiverFlowStrength));
            byte r = 255, gch = 128, b = (byte)Math.Round(255 * strength);
            var px = new byte[4 * 4 * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = r; px[i + 1] = gch; px[i + 2] = b; px[i + 3] = 255; }
            Texture tex = Texture.CreateFromByteArray(px, 4, 4);
            if (tex == null) { Log.Info("water ribbons: flow texture not created; off"); return null; }
            tex.SetTextureAsAlwaysValid();
            Material m = (look ?? _base).CreateCopy();
            m.Name = $"cwe_ribbon_{spd}";
            ulong flags0 = m.GetShaderFlags();
            if (look != null) m.SetShaderFlags(_base.GetShaderFlags());   // (projected_grid, global reflection, tessellation: the sea's, off)
            m.AddMaterialShaderFlag("use_flowmap", false);
            // (the river shader's permutation needs USE_FLOWMAP: whether the flag took decides which pack shader the ribbons get,
            // vc13 runs 2-3 saw only the no-flowmap one created; logged once a world)
            if (!_flagsLogged)
            {
                _flagsLogged = true;
                ulong flags1 = m.GetShaderFlags();
                Log.Info($"water ribbons: material {m.Name} from {(look != null ? want : "wat_canal_clear_2")} (shader {m.GetShader()?.Name ?? "?"}): shader flags 0x{flags0:x} -> 0x{flags1:x} with use_flowmap" +
                         (flags1 == flags0 ? " -- UNCHANGED: the flag did not take (the ribbons draw native's no-flowmap shader)" : ""));
            }
            // R-133 step 5: our shader replaces water_surface.rs's pixel shader; a material drawn by any other shader would never
            // reach it (the first design's miss: three runs with water.rs as the target). Checked here, at the first material.
            string shader = m.GetShader()?.Name ?? "?";
            if (OwnShader && !string.Equals(shader, RiverShaderRules.RibbonShader, StringComparison.OrdinalIgnoreCase))
            {
                Log.Info($"water ribbons: material {m.Name} is drawn by shader {shader}, not {RiverShaderRules.RibbonShader}: our river shader " +
                         "can't reach it -- removed, native's look");
                WaterRiverShader.Remove();
                OwnShader = false;
            }
            // (with our shader: the bake's world-space flow texture; native's water_surface reads nothing at this slot)
            m.SetTextureAtSlot(FlowSlot, OwnShader && _flowTex != null ? _flowTex : tex);
            Mats[spd] = m;
            return m;
        }

        protected override void OnEndMission()
        {
            // (nothing removed here: no-removal-in-onendmission; the scene goes with the mission. The river shader's hook entry is
            // not a scene object: it goes now, as the sky's goes at its scene's end)
            _pending = null;
            if (OwnShader) { WaterRiverShader.Remove(); OwnShader = false; }
            base.OnEndMission();
        }
    }
}
