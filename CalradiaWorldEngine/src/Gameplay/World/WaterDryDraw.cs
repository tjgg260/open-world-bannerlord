using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// One Water Field V1, "dry hollows look dry" (s5_region1/OWF_VISIBLE_PLAN.md; WATER_SYSTEM_REPORT.md S6). The War Sails
    /// sea is one surface at the scene's water level, drawn by water_surface_macro.rs in two passes (depth-only, then shaded
    /// with depth EQUAL and no write), so it covers every field below the sea level. With the field published
    /// (water_field_query), this draws it only where the field is not DRY:
    /// - our copy of water_surface_macro.rs (made here from the game's own Shaders/Sources file by one anchored insert at the
    ///   top of main_ps) discards a pixel when the wet mask in material slot 4 (t4: never read by the native shader, never
    ///   rewritten by the engine -- slots 3, 4, 5, 8, 15 [V 0x1a5ed0]) says dry, within water_dry_draw_m of the camera;
    /// - the mask is a toroidal window: 1024² texels of 8 m (the field's lattice) addressed by frac(world xy / 8192) with
    ///   the wrapping linear sampler, so the shader needs no constant of ours; texel = 255 wet, 0 DRY. An unbound or
    ///   default slot reads as wet (nothing discarded), so a failed bind leaves the sea as native;
    /// - our copy reaches the GPU through the shared route A (<see cref="ShaderCompileHook"/>, entry "water"): the engine
    ///   compiles water_surface_macro.rs at run time where the pack misses the permutation or its pack bytecode failed to
    ///   create (water_dry_pack_ps; the create-fail arm is the next step, see TODO below).
    /// Off unless water_dry_draw=1 (and water_field_query=1). Nothing is drawn differently until the field is published.
    /// </summary>
    public class WaterDryDraw : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private const int Texels = 1024;
        private const float Window = 8192f, Cell = Window / Texels;   // 8 m: the field's lattice
        private const int SceneMaterial = 0x640, SceneDepthMaterial = 0x648, MaterialSlots = 0xB8, MaskSlot = 4;

        private static readonly ShaderCompileHook.Entry Entry = new ShaderCompileHook.Entry
        {
            Name = "water",
            Prefix = "water shader hook",
            Noun = "our water",
            Match = (file, defines) => file.EndsWith("water_surface_macro.rs", StringComparison.OrdinalIgnoreCase),
            // (S5 16-11: a V1-off world after a V1-on one caches the NATIVE water compiled from source; the next V1-on world
            // loaded it and nothing was ours -- WaterShaderCache)
            AlsoForget = WaterShaderCache.IsWaterPixelShaderFile,
            ForgetFileText = "a cached water pixel shader (not on our list)",
            ForgetCountText = "by the water's constants",
        };

        private static readonly ShaderCreateFail.Target Create = new ShaderCreateFail.Target
        {
            Name = "water",
            Prefix = "water create hook",
            What = "a pack water_surface_macro pixel shader",
        };

        private bool _failed, _registered, _cavesArmed;
        private Material _shaded, _depth;            // wrappers of the scene's own two sea materials (never finalized: see _held)
        private static readonly System.Collections.Generic.List<Material> _held = new System.Collections.Generic.List<Material>();
        private Texture _mask, _maskOld;
        private int _maskOldFrames;
        private Vec2 _centre = new Vec2(float.NaN, float.NaN);
        private Task<byte[]> _building;
        private Task _finishing;                     // V2 on rivers: the mask's edge, after the ground was asked
        private byte[] _finishPx;
        private bool _builtRivers;
        private byte[] _kind;                        // V2 on rivers: WaterMaskRivers' kinds of the mask being built
        private System.Collections.Generic.List<int> _edge;
        private const float RiverEase = 200f, SeaGround = 0.3f;
        private static volatile bool _vsOurs, _dsOurs;

        /// <summary>V2 draws the rivers round the camera now (our vertex and domain stages compiled, a river mask bound): the
        /// ribbons inside its grid step aside.</summary>
        public static bool RiversDrawn { get; private set; }
        private Vec2 _buildingCentre;
        private int _builds, _binds;

        /// <summary>water_dry_probe_only without water_dry_draw: the probe alone (the off arm of V1's pair).</summary>
        private static bool ProbeOnly => !BattleSettings.WaterDryDraw && BattleSettings.WaterDryProbeOnly;

        public static string ShaderPath =>Path.Combine(ModulePaths.Own, "Shaders", "cwe_water.rs");
        private static string ChecksumList => Path.Combine(ModulePaths.Own, "water_shader_cache.txt");
        private static T[] Concat<T>(T[] a, T[] b) { var r = new T[a.Length + b.Length]; a.CopyTo(r, 0); b.CopyTo(r, a.Length); return r; }
        /// <summary>The game's own shader source (Modules\&lt;ours&gt; is two levels under the game folder).</summary>
        private static string GameSource => Path.GetFullPath(Path.Combine(ModulePaths.Own, "..", "..", "Shaders", "Sources", "water_surface_macro.rs"));

        /// <summary>As early as the mission lets us (the sea's shaders are created while the scene loads): our source registered,
        /// then the create-fail target armed -- water_dry_pack_ps's list, or with none a probe that logs every pixel-shader
        /// create while armed and fails none (to find the list: the sky did the same).</summary>
        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            try
            {
                if (ProbeOnly)
                {
                    // (S5 11-30, V1's on/off pair: the off arm names the pack's sea pixel shaders for the on arm and draws native:
                    // nothing registered, compiled, failed or bound; the caves untouched)
                    Create.Sums = Array.Empty<(ShaderCreateFail.Stage, long, string)>();
                    Create.PixelSignature = "";
                    Create.Probe = true;
                    Create.ProbeStages = new[] { ShaderCreateFail.Stage.Pixel };
                    Create.TimeoutMs = 60000;
                    Create.ResetCounts();
                    Log.Info("water dry draw: probe only (water_dry_probe_only=1, water_dry_draw=0) -- pixel creates logged, nothing compiled, failed or bound");
                    if (!ShaderCreateFail.Arm(Create, out string pwhy)) Log.Info("water create hook: not armed -- " + pwhy);
                    return;
                }
                if (!Register()) { _failed = true; return; }
                Create.Sums = ShaderCreateFail.ParseSums(BattleSettings.WaterDryPackPs);
                // (S5 12-01) the sea's pack shaders found at run time by their input signature (water_dry_pack_sig, on by default):
                // their checksums change with the build; water_dry_pack_ps stays as a fixed-list fallback alongside
                Create.PixelSignature = WaterDryPackRules.Wanted(BattleSettings.WaterDryPackSig);
                Create.Probe = Create.Sums.Length == 0 && Create.PixelSignature.Length == 0;
                Create.ProbeStages = new[] { ShaderCreateFail.Stage.Pixel };
                if (BattleSettings.WaterGlobalHeight)
                {
                    // V2: our vertex / hull / domain stages too. With no list yet, one probe over all four stages (fails nothing).
                    var height = ShaderCreateFail.ParseSums(BattleSettings.WaterHeightPack == "probe" ? "" : BattleSettings.WaterHeightPack);
                    if (height.Length == 0) { Create.Probe = true; Create.ProbeStages = ShaderCreateFail.ParseStages("vs,ps,hs,ds"); }
                    else { Create.Sums = Concat(Create.Sums, height); Create.Probe = false; }   // (an empty pixel list alone left it a probe)
                }
                else if (BattleSettings.WaterHeightPack == "probe") { Create.Probe = true; Create.ProbeStages = ShaderCreateFail.ParseStages("vs,ps,hs,ds"); }
                Create.TimeoutMs = 60000;
                Create.ResetCounts();
                if (!ShaderCreateFail.Arm(Create, out string why)) Log.Info("water create hook: not armed -- " + why);
            }
            catch (Exception e)
            {
                _failed = true;
                WorldHealth.Fail(nameof(WaterDryDraw), e);
            }
        }

        private float _caveCLogAt;

        public override void OnMissionTick(float dt)
        {
            if (_failed || Mission.Scene == null) return;
            try
            {
                if (ProbeOnly)
                {
                    while (ShaderCompileHook.Messages.TryDequeue(out string pline)) Log.Info(pline);
                    ShaderCreateFail.Tick(Create);
                    return;
                }
                {
                    // (cave C's camera: 1.5.7's render context reads (0, 0) at the old offset -- chain4i)
                    Vec3 camXy = Mission.Scene.LastFinalRenderCameraPosition;
                    WaterFieldPatch.SetCameraXy(camXy.x, camXy.y);
                }
                if (_cavesArmed && (_caveCLogAt -= dt) <= 0f)
                {
                    // (S5 16-11: the underwater gate never skipped on 1.5.7 -- chain4h; what cave C reads, every 5 s while armed)
                    _caveCLogAt = 5f;
                    Vec3 camNow = Mission.Scene.LastFinalRenderCameraPosition;
                    Log.Info($"water field: cave C {WaterFieldPatch.CaveCRecord()}; the camera now ({camNow.x:F1},{camNow.y:F1},{camNow.z:F1})");
                }
                while (ShaderCompileHook.Messages.TryDequeue(out string line)) Log.Info(line);
                ShaderCreateFail.Tick(Create);
                if (!WaterField.Active) return;                 // the mask waits for the field to be published
                Vec2 cam = Mission.Scene.LastFinalRenderCameraPosition.AsVec2;
                if (cam.x == 0f && cam.y == 0f) return;
                float reach = BattleSettings.WaterDryDrawM;
                float rebuildAt = Window / 2f - reach - 100f;   // the window still covers cam ± reach
                if (_building == null && _finishing == null && (float.IsNaN(_centre.x) || Rivers != _builtRivers || (cam - _centre).Length > rebuildAt * 0.8f))
                {
                    _buildingCentre = cam;
                    _builtRivers = Rivers;      // (a pair's per-shot setting: the rivers on and off in one run)
                    Vec2 c = cam;
                    float sea = Mission.Scene.GetWaterLevel();
                    _building = Task.Run(() => BuildMask(c, sea));
                }
                if (_building != null && _building.IsCompleted)
                {
                    byte[] px = _building.Result;
                    _building = null;
                    if (Rivers && _edge != null && _edge.Count > 0) AskGround(px);
                    else Bind(px, _buildingCentre);
                }
                if (_finishing != null && _finishing.IsCompleted)
                {
                    if (_finishing.IsFaulted) throw _finishing.Exception;
                    _finishing = null;
                    byte[] px = _finishPx;
                    _finishPx = null;
                    Bind(px, _buildingCentre);
                }
                RiversDrawn = Rivers && _builtRivers && _building == null && _finishing == null && _vsOurs && _dsOurs && _binds > 0;
                if (_maskOld != null && ++_maskOldFrames > 4) { _maskOld = null; }   // the old texture let go a few frames after the swap
                if (!_cavesArmed && _binds > 0 && Entry.Redirects > 0 && BattleSettings.WaterDryGate)
                {
                    // Our sea is drawn (compiled) and its mask bound: the sea no longer shows over DRY, so the caves follow --
                    // no underwater view there, and a hull over DRY has no water (WaterFieldPatch cave C / cave B).
                    _cavesArmed = true;
                    WaterFieldPatch.SetDryDraw(true);
                }
            }
            catch (Exception e)
            {
                _failed = true;
                WorldHealth.Fail(nameof(WaterDryDraw), e);
            }
        }

        private static bool Rivers => BattleSettings.WaterGlobalHeight && BattleSettings.WaterGlobalHeightRivers;

        /// <summary>V2 on rivers: the ground under the rivers' edge texels (main thread, once a mask), then the edge and the waves'
        /// easing on a worker.</summary>
        private void AskGround(byte[] px)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            System.Collections.Generic.List<int> edge = _edge;
            byte[] kind = _kind;
            float sea = Mission.Scene.GetWaterLevel();
            var inSea = new bool[edge.Count];
            int n = 0;
            for (int k = 0; k < edge.Count; k++)
            {
                var at = new Vec2(Unwrap((edge[k] % Texels + 0.5f) * Cell, _buildingCentre.x), Unwrap((edge[k] / Texels + 0.5f) * Cell, _buildingCentre.y));
                inSea[k] = Mission.Scene.GetTerrainHeight(at) < sea - SeaGround;
                if (inSea[k]) n++;
            }
            Log.Info($"water dry draw: rivers -- {edge.Count} edge texels, {n} of them in the sea, {clock.Elapsed.TotalMilliseconds:F1} ms on the main thread");
            _finishPx = px;
            _finishing = Task.Run(() => WaterMaskRivers.Finish(px, kind, Texels, Cell, edge, inSea, RiverEase));
        }

        /// <summary>The world coordinate congruent to v (mod the window) that lies in [centre - 4096, centre + 4096).</summary>
        private static float Unwrap(float v, float centre)
        {
            double b = Math.Floor((centre - Window / 2) / Window) * Window + v;
            if (b < centre - Window / 2) b += Window;
            return (float)b;
        }

        private bool Register()
        {
            // (vc13 port, 11-30: only on the shared route, as R-133's river entry. At shader_hooks_shared=0 the sky's V1 hook
            // holds D3DCompileFromFile's import slot alone, and a second hook on that slot is the chain trap.)
            if (!SkyShaderHook.Shared) { Log.Info("water dry draw: off -- shader_hooks_shared=0 (the sky's V1 hook holds the import slot alone)"); return false; }
            _registered = true;
            _vsOurs = _dsOurs = false;
            RiversDrawn = false;
            Entry.BeforeOurCompile = defines =>
            {
                if (defines.TryGetValue("VERTEX_SHADER", out string d_vsOurs) && d_vsOurs != "0") _vsOurs = true;
                if (defines.TryGetValue("DOMAIN_SHADER", out string d_dsOurs) && d_dsOurs != "0") _dsOurs = true;
            };
            string why = MakeShader();
            if (why != null) { Log.Info("water dry draw: off -- " + why); return false; }
            Entry.SourcePath = ShaderPath;
            Entry.ChecksumList = ChecksumList;
            if (!ShaderCompileHook.Register(Entry, out why)) { Log.Info("water dry draw: off -- " + why); return false; }
            // (Open [?]: whether the sea's pixel shaders are created after this point. The probe's log answers it: creates
            // seen while armed, with the loading screen state. If none come, a re-resolve has to be triggered here.)
            Log.Info($"water dry draw: on, reach {BattleSettings.WaterDryDrawM:F0} m, window {Window:F0} m at {Cell:F0} m; " +
                     $"pack targets '{BattleSettings.WaterDryPackPs}', signature '{WaterDryPackRules.Wanted(BattleSettings.WaterDryPackSig)}'" +
                     (BattleSettings.WaterDryPackPs.Length == 0 && WaterDryPackRules.Wanted(BattleSettings.WaterDryPackSig).Length == 0 ? " (none: probe)" : ""));
            return true;
        }

        /// <summary>The scene's two sea materials wrapped (once, when the first mask is bound: the scene is loaded by then).</summary>
        private bool Materials()
        {
            if (_shaded != null) return true;
            IntPtr sp = TerrainLod.ScenePointer(Mission.Scene);
            IntPtr ms = sp == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(sp + SceneMaterial);
            IntPtr md = sp == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(sp + SceneDepthMaterial);
            if (ms == IntPtr.Zero || md == IntPtr.Zero) { Log.Info("water dry draw: off -- the scene has no sea material pair (wave sim off?)"); _failed = true; return false; }
            _shaded = Wrap(ms);
            _depth = Wrap(md);
            Log.Info($"water dry draw: sea materials {_shaded.Name} / {_depth.Name}");
            return true;
        }

        private static Material Wrap(IntPtr native)
        {
            ConstructorInfo ctor = typeof(Material).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(UIntPtr) }, null);
            var m = (Material)ctor.Invoke(new object[] { (UIntPtr)(ulong)native.ToInt64() });
            lock (_held) _held.Add(m);
            return m;
        }

        /// <summary>cwe_water.rs from the game's own water_surface_macro.rs: one block after the first '{' that follows the
        /// "PS_OUTPUT_WATER main_ps(" signature (both the depth-only and the shaded permutation share that body; checked offline
        /// 11-10 with the game's d3dcompiler_47, no warnings). Null when written, else why not.</summary>
        internal static string MakeShader()
        {
            if (!File.Exists(GameSource)) return "no " + GameSource;
            string text = File.ReadAllText(GameSource);
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            string[] lines = text.Split(new[] { nl }, StringSplitOptions.None);
            int sig = Array.FindIndex(lines, l => l.StartsWith("PS_OUTPUT_WATER main_ps(", StringComparison.Ordinal));
            if (sig < 0) return "water_surface_macro.rs has no 'PS_OUTPUT_WATER main_ps(' line (a game update?)";
            int open = Array.FindIndex(lines, sig, l => l.Trim() == "{");
            if (open < 0 || open > sig + 8) return "no '{' within 8 lines of main_ps (a game update?)";
            if (Array.FindIndex(lines, l => l.Contains("CWE_WATER_FIELD")) >= 0) return "the game's source already holds our block";
            var inv = System.Globalization.CultureInfo.InvariantCulture;   // HLSL wants "2500.0f" whatever the machine's culture
            string reach = BattleSettings.WaterDryDrawM.ToString("F1", inv) + "f";
            string lift = BattleSettings.WaterGlobalHeightLift.ToString("F3", inv) + "f";
            string[] block =
            {
                "\t// CWE_WATER_FIELD (One Water Field V1, CalradiaWorldEngine): no sea where the field is DRY. t4 is a toroidal wet",
                "\t// mask, 8 m texels over 8192 m, wrapped round the camera: valid within the reach only; past it, native.",
                "\t{",
                "\t\tconst float2 cwe_d = In.OriginalWorldPos.xy - g_camera_position.xy;",
                $"\t\tif (max(abs(cwe_d.x), abs(cwe_d.y)) < {reach})",
                "\t\t{",
                "\t\t\tconst float cwe_wet = texture4.SampleLevel(linear_sampler, In.OriginalWorldPos.xy * (1.0f / 8192.0f), 0).r;",
                "\t\t\tif (cwe_wet < 0.5f)",
                "\t\t\t{",
                "\t\t\t\tdiscard;",
                "\t\t\t}",
                "\t\t}",
                "\t}",
            };
            var outLines = new System.Collections.Generic.List<string>(lines);
            if (!BattleSettings.WaterGlobalHeight)
            {
                outLines.InsertRange(open + 1, block);
                Directory.CreateDirectory(Path.GetDirectoryName(ShaderPath));
                File.WriteAllText(ShaderPath, string.Join(nl, outLines));
                Log.Info($"water dry draw: {ShaderPath} written from the game's water_surface_macro.rs ({block.Length} lines after line {open + 1})");
                return null;
            }
            // V2 (water_global_height): three more anchored inserts, each anchor unique, applied bottom-up so the indices hold.
            int vsAt = Array.FindIndex(lines, l => l.Trim() == "Out.OriginalWorldPos.w = distance_factor;");
            int dsAt = Array.FindIndex(lines, l => l.Trim() == "float3 world_position = output.OriginalWorldPos.xyz;");
            int helpAt = Array.FindIndex(lines, l => l.Trim() == "#if VERTEX_SHADER");
            string why = Unique(lines, vsAt, l => l.Trim() == "Out.OriginalWorldPos.w = distance_factor;", "the vertex stage's wave-scale line")
                      ?? Unique(lines, dsAt, l => l.Trim() == "float3 world_position = output.OriginalWorldPos.xyz;", "the domain stage's base position line")
                      ?? Unique(lines, helpAt, l => l.Trim() == "#if VERTEX_SHADER", "'#if VERTEX_SHADER'");
            if (why != null) return why + " (a game update?)";
            if (!(helpAt < vsAt && vsAt < dsAt && dsAt < sig)) return "the sea shader's stages are not in the order vertex, domain, pixel (a game update?)";
            var ps = new System.Collections.Generic.List<string>(block);
            ps.InsertRange(ps.Count - 2, new[]
            {
                "#if PROJECTED_GRID",
                "\t\t{",
                "\t\t\t// CWE_WATER_HEIGHT (V2): no curtain -- a pixel draws only at its own cell's level on perched water, and on a sea",
                "\t\t\t// cell not above the sea + 0.5 m, so the triangles between a sea vertex and a perched one leave no sheet.",
                "\t\t\tconst float4 cwe_c = cwe_cell(In.OriginalWorldPos.xy, int2(0, 0));",
                "\t\t\tconst float cwe_own = cwe_z(cwe_code(cwe_c));",
                "\t\t\tif (cwe_perched(cwe_c) ? abs(In.OriginalWorldPos.z - cwe_own) > 0.3f : (cwe_code(cwe_c) > 0.5f && In.OriginalWorldPos.z > cwe_own + 0.5f))",
                "\t\t\t{",
                "\t\t\t\tdiscard;",
                "\t\t\t}",
                "\t\t}",
                "#endif",
            });
            if (BattleSettings.WaterGlobalHeightRivers)
            {
                // V2 on rivers: the level between cells is bilinear (a slope, not 8 m stairs), and the waves with it.
                int own = ps.FindIndex(l => l.Contains("const float cwe_own = cwe_z(cwe_code(cwe_c));"));
                if (own < 0) return "V2's pixel block has no level line";
                ps[own] = "\t\t\tfloat cwe_wv; const float cwe_own = cwe_perched(cwe_c) ? cwe_level(In.OriginalWorldPos.xy, cwe_c, cwe_wv) : cwe_z(cwe_code(cwe_c));";
            }
            string[] ds =
            {
                "#if PROJECTED_GRID",
                "\t// CWE_WATER_HEIGHT (V2): a tessellated vertex on perched water sits at its own cell's level (pools smaller than the",
                "\t// grid), with the cell's waves (none on L).",
                $"\tif (cwe_reach(world_position.xy) < {reach})",
                "\t{",
                "\t\tconst float4 cwe_c = cwe_cell(world_position.xy, int2(0, 0));",
                "\t\tif (cwe_perched(cwe_c))",
                "\t\t{",
                "\t\t\tworld_position.z = cwe_z(cwe_code(cwe_c));",
                "\t\t\toutput.OriginalWorldPos.z = world_position.z;",
                "\t\t\toutput.OriginalWorldPos.w = (1 - smoothstep(1800, 2000, distance(world_position.xy, g_camera_position.xy))) * cwe_waves(cwe_c);",
                "\t\t}",
                "\t}",
                "#endif",
            };
            string[] vs =
            {
                "#if PROJECTED_GRID",
                "\t// CWE_WATER_HEIGHT (V2): a grid vertex near perched water (its 3 x 3 cells) moves to the highest perched level there,",
                "\t// so the hull stage's cull box and the domain stage see it; its waves scaled by that cell's S (none on L).",
                $"\tif (In.tex_coord.x > 0 && In.tex_coord.x < 1 && In.tex_coord.y > 0 && In.tex_coord.y < 1 && cwe_reach(final_pos.xy) < {reach})",
                "\t{",
                "\t\tfloat cwe_best = 0, cwe_w = 0;",
                "\t\t[unroll] for (int cwe_j = -1; cwe_j <= 1; cwe_j++)",
                "\t\t[unroll] for (int cwe_i = -1; cwe_i <= 1; cwe_i++)",
                "\t\t{",
                "\t\t\tconst float4 cwe_c = cwe_cell(final_pos.xy, int2(cwe_i, cwe_j));",
                "\t\t\tif (cwe_perched(cwe_c) && cwe_code(cwe_c) > cwe_best) { cwe_best = cwe_code(cwe_c); cwe_w = cwe_waves(cwe_c); }",
                "\t\t}",
                "\t\tif (cwe_best > 0.5f)",
                "\t\t{",
                "\t\t\tfinal_pos.z = cwe_z(cwe_best);",
                "\t\t\tOut.OriginalWorldPos.z = final_pos.z;",
                "\t\t\tOut.OriginalWorldPos.w = distance_factor * cwe_w;",
                "\t\t}",
                "\t}",
                "#endif",
            };
            if (BattleSettings.WaterGlobalHeightRivers)
            {
                int z = Array.FindIndex(ds, l => l.Contains("world_position.z = cwe_z(cwe_code(cwe_c));"));
                int wv = Array.FindIndex(ds, l => l.Contains("* cwe_waves(cwe_c);"));
                if (z < 0 || wv < 0) return "V2's domain block has no level or wave line";
                ds[z] = "\t\t\tfloat cwe_wv; world_position.z = cwe_level(world_position.xy, cwe_c, cwe_wv);";
                ds[wv] = ds[wv].Replace("cwe_waves(cwe_c)", "cwe_wv");
            }
            string[] help =
            {
                "// CWE_WATER_HEIGHT (One Water Field V2, CalradiaWorldEngine): t4 = R wet, G / B the cell's level ((z + 512) x 32 in 16",
                "// bits, high byte in G; 0 = no water), A = 0 on the sea, 1 + 254 x the wave scale on perched water. Point loads,",
                "// toroidal 8 m texels over 8192 m round the camera: valid within the reach only.",
                "float4 cwe_cell(float2 xy, int2 off)",
                "{",
                "\tconst int2 t = (int2(floor(frac(xy * (1.0f / 8192.0f)) * 1024.0f)) + off) & 1023;",
                "\treturn texture4.Load(int3(t, 0));",
                "}",
                "float cwe_code(float4 c) { return round(c.g * 255.0f) * 256.0f + round(c.b * 255.0f); }",
                "// (+ water_global_height_lift: our surface just above today's land-water plane at the same level, so it wins inside",
                "// the grid and the plane still shows beyond it.)",
                $"float cwe_z(float code) {{ return code * (1.0f / 32.0f) - 512.0f + {lift}; }}",
                "bool cwe_perched(float4 c) { return round(c.a * 255.0f) >= 1.0f && cwe_code(c) > 0.5f; }",
                "float cwe_waves(float4 c) { return saturate((round(c.a * 255.0f) - 1.0f) / 254.0f); }",
                "float cwe_reach(float2 xy) { const float2 d = xy - g_camera_position.xy; return max(abs(d.x), abs(d.y)); }",
                "// (V2 on rivers: the level and the waves between the four nearest cells, those with water within 1 m of the own cell's;",
                "// the lift fades out over the cells of the sea, so the river meets it at its level.)",
                "float cwe_level(float2 xy, float4 own, out float waves)",
                "{",
                "\tconst float2 g = frac(xy * (1.0f / 8192.0f)) * 1024.0f - 0.5f;",
                "\tconst int2 b = int2(floor(g));",
                "\tconst float2 f = g - floor(g);",
                "\tconst float k0 = cwe_code(own);",
                "\tfloat sw = 0, sl = 0, sv = 0, sp = 0;",
                "\t[unroll] for (int j = 0; j < 2; j++)",
                "\t[unroll] for (int i = 0; i < 2; i++)",
                "\t{",
                "\t\tconst float4 c = texture4.Load(int3((b + int2(i, j)) & 1023, 0));",
                "\t\tconst float k = cwe_code(c);",
                "\t\tconst bool p = cwe_perched(c);",
                "\t\tconst float w = (i == 1 ? f.x : 1 - f.x) * (j == 1 ? f.y : 1 - f.y) * ((k > 0.5f && abs(k - k0) < 32.0f) ? 1.0f : 0.0f);",
                "\t\tsw += w; sl += w * k; sv += w * (p ? cwe_waves(c) : 1.0f); sp += w * (p ? 1.0f : 0.0f);",
                "\t}",
                "\tconst bool any_cell = sw > 0.0001f;",
                "\twaves = any_cell ? sv / sw : cwe_waves(own);",
                $"\treturn (any_cell ? sl / sw : k0) * (1.0f / 32.0f) - 512.0f + {lift} * (any_cell ? sp / sw : 1.0f);",
                "}",
                "",
            };
            outLines.InsertRange(open + 1, ps);
            outLines.InsertRange(dsAt + 1, ds);
            outLines.InsertRange(vsAt + 1, vs);
            outLines.InsertRange(helpAt, help);
            Directory.CreateDirectory(Path.GetDirectoryName(ShaderPath));
            File.WriteAllText(ShaderPath, string.Join(nl, outLines));
            Log.Info($"water dry draw: {ShaderPath} written from the game's water_surface_macro.rs with V2 (water_global_height): " +
                     $"helpers before line {helpAt + 1}, vertex lift after {vsAt + 1}, domain level after {dsAt + 1}, pixel block after {open + 1}");
            return null;
        }

        private static string Unique(string[] lines, int first, Predicate<string> match, string what)
        {
            if (first < 0) return "water_surface_macro.rs has no " + what;
            if (Array.FindIndex(lines, first + 1, match) >= 0) return "water_surface_macro.rs has more than one " + what;
            return null;
        }

        /// <summary>The level code of the mask's G / B bytes: (z + 512) x 32 in 16 bits (1/32 m from -512 to 1536 m), at least 1
        /// (0 = no water).</summary>
        internal static int LevelCode(float z) => WaterMaskCode.LevelCode(z);

        /// <summary>The mask round <paramref name="centre"/>, RGBA8, on a worker. Texel (i, j) holds the world cell congruent to
        /// it mod 8192 m that lies in [centre - 4096, centre + 4096):
        /// R = wet 255 / DRY 0 (V1); G / B = the cell's water level code (<see cref="LevelCode"/>; high byte in G): its own level
        /// on perched water (G, L, VISUAL), <paramref name="sea"/> on the sea, 0 on DRY; A = 0 on the sea and DRY, 1 + 254 x the
        /// cell's wave scale S on perched water (L and VISUAL: no waves). V1's shader reads R only; V2's (water_global_height)
        /// reads all four, so the encoding is the same either way.</summary>
        /// <summary>water_dry_mask_test's L (test only): x..x+200 by y..y+400, and x+200..x+400 by y..y+100.</summary>
        private static bool InTestL(float x, float y, float tx, float ty) =>
            (x >= tx && x < tx + 200f && y >= ty && y < ty + 400f) || (x >= tx + 200f && x < tx + 400f && y >= ty && y < ty + 100f);

        private byte[] BuildMask(Vec2 centre, float sea)
        {
            int seaCode = LevelCode(sea);
            float tx = 0f, ty = 0f;
            string[] tp = BattleSettings.WaterDryMaskTest.Split(',');
            bool testL = tp.Length == 2 && float.TryParse(tp[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out tx) &&
                         float.TryParse(tp[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ty);
            var px = new byte[Texels * Texels * 4];
            bool rivers = Rivers;
            byte[] kind = rivers ? new byte[Texels * Texels] : null;
            double x0 = Math.Floor((centre.x - Window / 2) / Window) * Window, y0 = Math.Floor((centre.y - Window / 2) / Window) * Window;
            var xs = new float[Texels];
            for (int j = 0; j < Texels; j++)
            {
                double x = x0 + (j + 0.5) * Cell;
                if (x < centre.x - Window / 2) x += Window;
                xs[j] = (float)x;
            }
            for (int i = 0; i < Texels; i++)
            {
                double y = y0 + (i + 0.5) * Cell;
                if (y < centre.y - Window / 2) y += Window;
                int row = i * Texels * 4;
                for (int j = 0; j < Texels; j++)
                {
                    float level = WaterField.LevelAt(xs[j], (float)y, out int cls, out int s, out int flags);
                    if (testL) { level = float.NaN; cls = InTestL(xs[j], (float)y, tx, ty) ? WaterFieldReader.Dry : WaterFieldReader.Sea; s = 0; flags = 0; }
                    // (WaterMaskCode: a ribbon cell, R-50's sloped rivers, is written as the sea -- WaterRibbons draws it, so V2
                    // never draws a flat, stepped sea over the slope and V1 behaves as before; tested offline in tools/tests)
                    bool perched = WaterMaskCode.Write(px, row + j * 4, level, cls, s, flags, seaCode, rivers);
                    if (rivers)
                        kind[i * Texels + j] = perched && (flags & WaterFieldReader.FlagRibbon) != 0 ? WaterMaskRivers.River
                            : perched || cls == WaterFieldReader.Dry ? WaterMaskRivers.Other : WaterMaskRivers.None;
                }
            }
            _kind = kind;
            _edge = rivers ? WaterMaskRivers.Edge(kind, Texels) : null;
            return px;
        }

        private void Bind(byte[] px, Vec2 centre)
        {
            if (!Materials()) return;
            Texture t = Texture.CreateFromByteArray(px, Texels, Texels);
            if (t == null) { Log.Info("water dry draw: the mask texture was not created; the sea stays native"); return; }
            t.SetTextureAsAlwaysValid();
            _shaded.SetTexture(Material.MBTextureType.SpecularMap, t);
            _depth.SetTexture(Material.MBTextureType.SpecularMap, t);
            _maskOld = _mask;
            _maskOldFrames = 0;
            _mask = t;
            _centre = centre;
            _builds++;
            // Read back: the managed SpecularMap must be native slot 4 (the slot our shader reads) -- else say so, once.
            IntPtr sp = TerrainLod.ScenePointer(Mission.Scene);
            IntPtr ms = Marshal.ReadIntPtr(sp + SceneMaterial);
            IntPtr slot4 = Marshal.ReadIntPtr(ms + MaterialSlots + MaskSlot * 8);
            bool ok = slot4 == (IntPtr)(long)(ulong)t.Pointer;
            if (_builds <= 3 || !ok)
                Log.Info($"water dry draw: mask {_builds} bound round ({centre.x:F0},{centre.y:F0}); slot 4 holds it: {ok}" +
                         (ok ? "" : $" (slot 4 = 0x{slot4.ToInt64():x}, ours 0x{((ulong)t.Pointer):x}: SpecularMap is not slot 4)"));
            if (ok) _binds++;
        }

        protected override void OnEndMission()
        {
            Log.Info($"water dry draw: {_builds} masks built, {_binds} bound to slot 4; our water compiles {Entry.Redirects}, failed {Entry.Failures}; " +
                     $"water create hook this world {Create.Arms} arms, {Create.Hits} hits, {Create.Restores} restores");
            base.OnEndMission();
        }

        public override void OnRemoveBehavior()
        {
            RiversDrawn = false;
            try { if (_cavesArmed) WaterFieldPatch.SetDryDraw(false); } catch (Exception e) { Log.Info("water dry draw: caves: " + e.Message); }
            try { ShaderCreateFail.Disarm(Create, "world close"); } catch (Exception e) { Log.Info("water dry draw: disarm: " + e.Message); }
            try { if (_registered) ShaderCompileHook.Unregister(Entry.Name); } catch (Exception e) { Log.Info("water dry draw: unregister: " + e.Message); }
            while (ShaderCompileHook.Messages.TryDequeue(out string line)) Log.Info(line);
            base.OnRemoveBehavior();
        }
    }
}
