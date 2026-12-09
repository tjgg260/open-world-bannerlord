using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Native ground as projected plates (PLAN_LOOKS_FIDELITY_KCD2 section 2 (b); the builder side is the World session's
    /// ground_plates.py). Each settlement's ground, composited from its native layer textures by its own layer weights
    /// with a blend-ring alpha, is cut into 64 m plates that are projected onto the terrain as DEFERRED MESH DECALS --
    /// the route native's own ScenePropDecal script takes for a decal with a texture of its choosing (TaleWorlds.MountAndBlade
    /// .ScenePropDecal, decompiled), and the one the campaign map's ground decals use:
    /// - the entity carries the "decal_mesh_flipped" metamesh (the map's mainmap_decal_* and outermesh_blend_decal_* entities:
    ///   a cube drawn inside out, so it renders with the camera inside it) with a copy of "deferred_decal_material" whose
    ///   diffuse is the plate;
    /// - the projection (Shaders/Sources/deferred_decal.rsh): a pixel's G-buffer position is taken into the entity's object
    ///   space and clipped to [-1, 1] on every axis, so the entity frame's columns are the box's HALF extents; the texture
    ///   coordinate is object x,y mapped to 0..1, times the mesh vector argument (scale x, scale y, offset x, offset y);
    ///   alpha = diffuse alpha x the mesh factor colour's alpha (the entity alpha: the distance fade);
    /// - targets: terrain when the material has render_on_terrain; other objects only with render_on_objects and the decal
    ///   stencil bit on their own material; faces never. Here: terrain only (grass and props show through, as the plan wants).
    /// The previous runtime used a Decal component with a tiled-decal material (decal_leaking_d): those sample the scene's
    /// decal atlas, which a runtime texture is not in -- the market "under water" of 2026-10-24.
    /// Known limits, by the shader: the decal writes the box's up axis as the G-buffer normal (the ground under a plate
    /// shades as if level; Epicrotea's market slopes about 8 degrees); the mask texture shares the diffuse's coordinate,
    /// so the "masked layer" variant (a tiled native layer under an untiled mask) is not possible with this shader: the
    /// composite rows are used, the mask rows are ignored.
    ///
    /// Data, agreed with the World session: Modules/&lt;module&gt;/ground_plates_&lt;world&gt;.tsv, one row per plate image:
    ///   settlement  kind  file  centre_x  centre_y  z_min  z_max  yaw_deg  size_x  size_y  textures  tile_m
    /// file under ground_plates_&lt;world&gt;/; image row 0 = the plate's +y edge, column 0 its -x edge. A .dds next to a
    /// .png (same name) is preferred: the engine's own loader keeps its compression and mipmaps. A PNG is decoded on a
    /// worker thread, scaled down to ground_plates_max_px, and made a texture on the main thread.
    /// Plates come with their settlement (its props live, NativeSettlementLoader) and go with it (textures released);
    /// Ctrl+Shift+G hides and shows every plate (the GPU cost at a gate).
    /// </summary>
    public class GroundPlates : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private sealed class Plate
        {
            public string Settlement, Kind, Png;
            /// <summary>"masked" rows: the placement's own low-resolution alpha mask (the decal shader's use_mask_texture:
            /// Diffuse2Map's alpha at the same coordinate as the diffuse) over a composite shared by every placement of a
            /// battle scene (BATTLE_STAMP_PILOT step (c), the map-wide form); null for plain composites.</summary>
            public string Mask;
            /// <summary>A battle-tile plate ("tile:..." settlement ids): streamed by distance from the player, not with a
            /// settlement (ground_plates_tile_radius).</summary>
            public bool Tile;
            /// <summary>"masked" rows' sub-rectangle of the shared composite and mask (column 12 "sx,sy,ox,oy": texture
            /// u = ox + sx * plate u, v = oy + sy * plate v, before the flip), so a placement splits into ordinary
            /// 64 m plates that all sample one composite and one mask; (1, 1, 0, 0) = the whole texture.</summary>
            public float UvSx = 1f, UvSy = 1f, UvOx, UvOy;
            public string Key => Mask == null ? Png : Png + "|" + Mask;
            public Vec2 Centre;
            public float ZMin, ZMax, Width, Height, Yaw;
            public GameEntity Entity;
            public float Alpha = -1f;
            public float Reach => 0.5f * MathF.Sqrt(Width * Width + Height * Height);
        }

        private sealed class Decoded
        {
            public string Png;
            public byte[] Rgba;
            public int W, H;
            public string Error;
        }

        public static GroundPlates Current { get; private set; }

        private readonly List<Plate> _plates = new List<Plate>();
        private readonly Dictionary<string, Texture> _textures = new Dictionary<string, Texture>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _decoding = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentQueue<Decoded> _decoded = new ConcurrentQueue<Decoded>();
        private readonly HashSet<string> _failedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private Texture _flatNormal, _lowSpecular;
        private float _timer;
        private bool _hidden, _failed;
        private string _root;
        public static int Shown, Created, Removed, TexturesMade, TexturesReleased, MaskedRows, TileInWorld;
        public static string LastError = "";
        public static string Report => $"ground plates: {Created} created, {Removed} removed, {Shown} shown, {TexturesMade} textures made, {TexturesReleased} released{(LastError.Length > 0 ? ", last error " + LastError : "")}";

        public override void AfterStart()
        {
            Current = this;
            try { Load(); }
            catch (Exception e) { _failed = true; Log.Info($"ground plates: load failed: {e.GetType().Name}: {e.Message}"); }
        }

        private void Load()
        {
            if (!BattleSettings.GroundPlates) { _failed = true; return; }
            // The module's own folder first (a module copy's preview), then the world data folder.
            string file = null;
            string wanted = BattleSettings.GroundPlatesFile.Length > 0 ? BattleSettings.GroundPlatesFile : $"ground_plates_{Mission.SceneName}.tsv";
            foreach (string root in new[] { ModulePaths.Own, WorldData.Root })
            {
                string f = Path.Combine(root, wanted);
                if (File.Exists(f)) { file = f; _root = Path.Combine(root, Path.GetFileNameWithoutExtension(wanted)); break; }
            }
            if (file == null) { _failed = true; return; }
            var inv = CultureInfo.InvariantCulture;
            int masks = 0, composites = 0;
            foreach (string line in File.ReadAllLines(file))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split('\t');
                if (f.Length < 10) continue;
                if (f[1] == "mask") { masks++; continue; }   // the shader samples the mask at the diffuse's coordinate: see the class notes
                // "masked": a shared composite (the battle scene's ground over the placement's box) with this placement's
                // mask in the textures column (BATTLE_STAMP_PILOT (c), map-wide); "composite" as before.
                bool masked = f[1] == "masked" && f.Length > 10 && f[10].Length > 0;
                if (f[1] != "composite" && !masked) continue;
                composites++;
                if (masked) MaskedRows++;
                _plates.Add(new Plate
                {
                    Settlement = f[0], Kind = f[1], Png = f[2],
                    Mask = masked ? f[10] : null,
                    UvSx = masked && f.Length > 11 ? Uv(f[11], 0, 1f) : 1f, UvSy = masked && f.Length > 11 ? Uv(f[11], 1, 1f) : 1f,
                    UvOx = masked && f.Length > 11 ? Uv(f[11], 2, 0f) : 0f, UvOy = masked && f.Length > 11 ? Uv(f[11], 3, 0f) : 0f,
                    Tile = f[0].StartsWith("tile:", StringComparison.Ordinal),
                    Centre = new Vec2(float.Parse(f[3], inv), float.Parse(f[4], inv)),
                    ZMin = float.Parse(f[5], inv), ZMax = float.Parse(f[6], inv),
                    Yaw = float.Parse(f[7], inv),
                    Width = float.Parse(f[8], inv), Height = float.Parse(f[9], inv),
                });
            }
            Log.Info($"ground plates: {composites} composite plates for {_plates.Select(p => p.Settlement).Distinct().Count()} settlements ({masks} mask rows ignored) from {file}; " +
                     $"deferred mesh decals ({BattleSettings.GroundPlatesMesh} + {BattleSettings.GroundPlatesMaterial}), terrain only {BattleSettings.GroundPlatesTerrainOnly}, " +
                     $"fade {BattleSettings.GroundPlatesFadeMetres:F0} m, PNGs at most {BattleSettings.GroundPlatesMaxPx} px");
        }

        public override void OnMissionTick(float dt)
        {
            if (_failed || _plates.Count == 0) return;
            long perfStart = Perf.Start();
            try
            {
                if (Keys()) return;
                MakeDecodedTextures();
                if ((_timer -= dt) > 0f) return;
                _timer = 0.5f;
                Tick();
            }
            catch (Exception e)
            {
                _failed = true;
                LastError = $"{e.GetType().Name}: {e.Message}";
                Log.Info("ground plates: failed, off for this mission: " + LastError);
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private bool Keys()
        {
            bool mods = (TaleWorlds.InputSystem.Input.IsKeyDown(TaleWorlds.InputSystem.InputKey.LeftControl) || TaleWorlds.InputSystem.Input.IsKeyDown(TaleWorlds.InputSystem.InputKey.RightControl))
                        && (TaleWorlds.InputSystem.Input.IsKeyDown(TaleWorlds.InputSystem.InputKey.LeftShift) || TaleWorlds.InputSystem.Input.IsKeyDown(TaleWorlds.InputSystem.InputKey.RightShift));
            if (!mods || !TaleWorlds.InputSystem.Input.IsKeyPressed(TaleWorlds.InputSystem.InputKey.G)) return false;
            SetHidden(!_hidden);
            InformationManager.DisplayMessage(new InformationMessage($"ground plates {(_hidden ? "HIDDEN" : "shown")}: compare the frame ms"));
            return true;
        }

        /// <summary>Every plate hidden or shown (the A/B for the GPU cost; the tests and Ctrl+Shift+G).</summary>
        public void SetHidden(bool hidden)
        {
            _hidden = hidden;
            foreach (Plate p in _plates) p.Entity?.SetVisibilityExcludeParents(!hidden && p.Alpha > 0.01f);
            Log.Info($"ground plates: {(hidden ? "HIDDEN" : "shown")} ({InWorld} in the world, {Shown} within the fade)");
        }

        /// <summary>Spike: every plate removed and made again with the settings as they are now; textures kept.</summary>
        public void Recreate()
        {
            foreach (Plate p in _plates) if (p.Entity != null) Remove(p);
            _materials.Clear();
            _failed = false;
            _timer = 0f;
            Log.Info($"ground plates: recreated ({BattleSettings.GroundPlatesMesh} + {BattleSettings.GroundPlatesMaterial})");
        }

        public bool Hidden => _hidden;
        public int InWorld => _plates.Count(p => p.Entity != null);
        public int PlateCount => _plates.Count;

        /// <summary>Plates of settlements whose props are live come in (a few a tick, once their texture is ready); others
        /// go, and their textures with them; alpha by distance.</summary>
        private void Tick()
        {
            var live = new HashSet<string>(NativeSettlementLoader.LiveSettlementIds(), StringComparer.Ordinal);
            Vec2 at = Agent.Main?.Position.AsVec2 ?? Mission.Scene.LastFinalRenderCameraPosition.AsVec2;
            float fade = Math.Max(10f, BattleSettings.GroundPlatesFadeMetres);
            Shown = 0;
            int made = 0, budget = Math.Max(1, BattleSettings.GroundPlatesPerTick);
            var stillUsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            float tileIn = Math.Max(50f, BattleSettings.GroundPlatesTileRadius), tileOut = tileIn + Math.Max(20f, BattleSettings.GroundPlatesTileHysteresis);
            TileInWorld = 0;
            foreach (Plate p in _plates)
            {
                // Battle-tile plates by distance (with hysteresis), settlement plates with their settlement's props.
                bool want = p.Tile ? (p.Centre - at).Length - p.Reach < (p.Entity != null ? tileOut : tileIn) : live.Contains(p.Settlement);
                if (want) { stillUsed.Add(p.Png); if (p.Mask != null) stillUsed.Add(p.Mask); }
                // (Textures only for a plate about to be made: asking for every plate's texture each tick loaded the whole
                // map's DDS plates and released the unused ones again at the end of the tick -- 2.8 s a frame at Sargot,
                // 22 s worst, perf lane 2026-10-26.)
                if (want && p.Entity == null && made < budget && TextureFor(p.Png) != null && (p.Mask == null || TextureFor(p.Mask) != null)) { Create(p); made++; }
                else if (!want && p.Entity != null) Remove(p);
                if (p.Tile && p.Entity != null) TileInWorld++;
                if (p.Entity == null) continue;
                float d = (p.Centre - at).Length - p.Reach;
                float a = d <= fade * 0.7f ? 1f : MathF.Clamp(1f - (d - fade * 0.7f) / (fade * 0.3f), 0f, 1f);
                if (Math.Abs(a - p.Alpha) > 0.02f)
                {
                    p.Entity.SetAlpha(a);
                    p.Entity.SetVisibilityExcludeParents(a > 0.01f && !_hidden);
                    p.Alpha = a;
                }
                if (a > 0.01f) Shown++;
            }
            // Textures of settlements that went: released (a town's plates are 35-140 MB of textures).
            foreach (string png in _textures.Keys.Where(k => !stillUsed.Contains(k)).ToList())
            {
                _textures[png]?.ReleaseAfterNumberOfFrames(3);
                _textures.Remove(png);
                foreach (string k in _materials.Keys.Where(k => k == png || k.StartsWith(png + "|", StringComparison.OrdinalIgnoreCase) || k.EndsWith("|" + png, StringComparison.OrdinalIgnoreCase)).ToList())
                    _materials.Remove(k);
                TexturesReleased++;
            }
        }

        private static float Uv(string s, int i, float d)
        {
            string[] c = s.Split(',');
            return i < c.Length && float.TryParse(c[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : d;
        }

        private void Create(Plate p)
        {
            Material m = MaterialFor(p.Png, p.Mask);
            if (m == null) return;
            MetaMesh mesh = MetaMesh.GetCopy(BattleSettings.GroundPlatesMesh, false, true);
            if (mesh == null)
            {
                LastError = $"no metamesh {BattleSettings.GroundPlatesMesh}";
                Log.Info("ground plates: " + LastError + "; plates off");
                _failed = true;
                return;
            }
            Scene scene = Mission.Scene;
            GameEntity e = GameEntity.CreateEmpty(scene, false, false, false);
            e.Name = $"cwe_plate_{p.Settlement}";
            e.AddMultiMesh(mesh, true);
            // Per mesh: the material, and the texture coordinate (object x,y -> 0..1) with v flipped so image row 0 lies on
            // the plate's +y edge (ground_plates_flip_v).
            bool flip = BattleSettings.GroundPlatesFlipV;
            int n = mesh.MeshCount;
            for (int i = 0; i < n; i++)
            {
                Mesh mm = mesh.GetMeshAtIndex(i);
                if (mm == null) continue;
                mm.SetMaterial(m);
                // (plain plates: 1, +-1, 0, 0|1; masked sub-plates: their sub-rectangle, the flip applied after it)
                mm.SetVectorArgument(p.UvSx, flip ? -p.UvSy : p.UvSy, p.UvOx, flip ? 1f - p.UvOy : p.UvOy);
                mm.SetVectorArgument2(0f, 0f, 0f, 0f);
            }
            // The box: half extents on the frame's columns (the shader clips object space to [-1, 1]), the plate's own
            // yaw, its ground range from the builder plus a margin above and below.
            float margin = Math.Max(0f, BattleSettings.GroundPlatesDepthMargin);
            float half = Math.Max(0.5f, 0.5f * (p.ZMax - p.ZMin) + margin);
            float zc = 0.5f * (p.ZMin + p.ZMax);
            float yaw = p.Yaw * (MathF.PI / 180f);
            var f = MatrixFrame.Identity;
            f.rotation.s = new Vec3(MathF.Cos(yaw), MathF.Sin(yaw), 0f) * (0.5f * p.Width);
            f.rotation.f = new Vec3(-MathF.Sin(yaw), MathF.Cos(yaw), 0f) * (0.5f * p.Height);
            f.rotation.u = new Vec3(0f, 0f, half);
            f.origin = new Vec3(p.Centre.x, p.Centre.y, zc);
            e.SetGlobalFrame(in f);
            // A box the camera is often inside: never occlusion-culled.
            e.EntityFlags |= EntityFlags.NoOcclusionCulling;
            p.Entity = e;
            p.Alpha = -1f;
            if (Created == 0) Log.Info($"ground plates: first plate {p.Png} at ({p.Centre.x:F0},{p.Centre.y:F0}) z {zc:F1}, box {p.Width:F0} x {p.Height:F0} x {2f * half:F0} m, yaw {p.Yaw:F1}, {n} decal mesh(es)");
            Created++;
        }

        private void Remove(Plate p)
        {
            try { p.Entity?.Remove(0); } catch (Exception) { }
            p.Entity = null;
            p.Alpha = -1f;
            Removed++;
        }

        /// <summary>A copy of the deferred decal material with the plate as its diffuse, a flat normal and a low specular
        /// (the material's own defaults must not show through), terrain only.</summary>
        private Material MaterialFor(string png, string mask = null)
        {
            string key = mask == null ? png : png + "|" + mask;
            if (_materials.TryGetValue(key, out Material have)) return have;
            Texture t = TextureFor(png);
            if (t == null) return null;
            Texture mt = mask != null ? TextureFor(mask) : null;
            if (mask != null && mt == null) return null;
            Material m = null;
            try
            {
                Material baseMat = Material.GetFromResource(BattleSettings.GroundPlatesMaterial);
                if (baseMat == null)
                {
                    LastError = $"material {BattleSettings.GroundPlatesMaterial} not found";
                    Log.Info("ground plates: " + LastError + "; plates off");
                    _failed = true;
                    return null;
                }
                m = baseMat.CreateCopy();
                m.SetTexture(Material.MBTextureType.DiffuseMap, t);
                if (_flatNormal == null) _flatNormal = Solid(128, 128, 255, 128);   // (0,0,1) whether read as rgb, rg or ag
                if (_lowSpecular == null) _lowSpecular = Solid(24, 24, 24, 255);
                m.SetTexture(Material.MBTextureType.BumpMap, _flatNormal);
                m.SetTexture(Material.MBTextureType.SpecularMap, _lowSpecular);
                if (BattleSettings.GroundPlatesTerrainOnly)
                {
                    m.AddMaterialShaderFlag("render_on_terrain", false);
                    m.RemoveMaterialShaderFlag("render_on_objects");
                    m.RemoveMaterialShaderFlag("render_on_grass");
                }
                if (mt != null)
                {
                    // The placement's mask: Diffuse2Map's alpha, sampled at the diffuse's coordinate (deferred_decal.rsh,
                    // USE_MASK_TEXTURE) -- right here, where the composite is not tiled.
                    m.SetTexture(Material.MBTextureType.DiffuseMap2, mt);
                    m.AddMaterialShaderFlag("use_mask_texture", false);
                }
                if (_materials.Count == 0) LogFlags(m);
            }
            catch (Exception e) { LastError = $"{key}: {e.GetType().Name}: {e.Message}"; Log.Info("ground plates: " + LastError); m = null; }
            _materials[key] = m;
            return m;
        }

        private static void LogFlags(Material m)
        {
            try
            {
                Shader s = m.GetShader();
                string Mask(string name) { try { return $"{name} {(s?.GetMaterialShaderFlagMask(name, false) ?? 0):x}"; } catch (Exception) { return name + " ?"; } }
                Log.Info($"ground plates: material {BattleSettings.GroundPlatesMaterial} shader {s?.Name ?? "?"}, flags {m.GetShaderFlags():x}; " +
                         string.Join(", ", new[] { "render_on_terrain", "render_on_objects", "render_on_grass", "use_specular" }.Select(Mask)));
            }
            catch (Exception) { }
        }

        internal static Texture Solid(byte r, byte g, byte b, byte a)
        {
            var px = new byte[4 * 4 * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = r; px[i + 1] = g; px[i + 2] = b; px[i + 3] = a; }
            Texture t = Texture.CreateFromByteArray(px, 4, 4);
            t?.SetTextureAsAlwaysValid();
            return t;
        }

        /// <summary>The plate's texture if it is made; otherwise its making is started (a .dds through the engine's loader
        /// at once, a PNG decoded on a worker) and null comes back until it is ready.</summary>
        private Texture TextureFor(string png)
        {
            if (_textures.TryGetValue(png, out Texture have)) return have;
            if (_failedFiles.Contains(png) || _decoding.Contains(png)) return null;
            string file = Path.IsPathRooted(png) ? png : Path.Combine(_root ?? WorldData.Root, png);
            string dds = Path.ChangeExtension(file, ".dds");
            if (File.Exists(dds))
            {
                try
                {
                    Texture t = Texture.LoadTextureFromPath(Path.GetFileName(dds), Path.GetDirectoryName(dds));
                    if (t != null)
                    {
                        t.SetTextureAsAlwaysValid();
                        _textures[png] = t;
                        TexturesMade++;
                        return t;
                    }
                }
                catch (Exception e) { Log.Info($"ground plates: {Path.GetFileName(dds)}: {e.GetType().Name}: {e.Message}; trying the PNG"); }
            }
            if (!File.Exists(file)) { _failedFiles.Add(png); LastError = "missing " + file; Log.Info("ground plates: " + LastError); return null; }
            _decoding.Add(png);
            int maxPx = Math.Max(64, BattleSettings.GroundPlatesMaxPx);
            Task.Run(() => _decoded.Enqueue(Decode(png, file, maxPx)));
            return null;
        }

        /// <summary>Worker thread: the PNG as RGBA (alpha kept: the blend ring), box-filtered down to maxPx.</summary>
        private static Decoded Decode(string png, string file, int maxPx)
        {
            var d = new Decoded { Png = png };
            try
            {
                using (var bmp = new System.Drawing.Bitmap(file))
                {
                    int w = bmp.Width, h = bmp.Height;
                    var rect = new System.Drawing.Rectangle(0, 0, w, h);
                    var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    byte[] bgra = new byte[w * h * 4];
                    try { for (int y = 0; y < h; y++) System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, bgra, y * w * 4, w * 4); }
                    finally { bmp.UnlockBits(data); }
                    int step = 1;
                    while (w / step > maxPx || h / step > maxPx) step *= 2;
                    int ow = w / step, oh = h / step;
                    var rgba = new byte[ow * oh * 4];
                    int n = step * step;
                    for (int y = 0; y < oh; y++)
                    for (int x = 0; x < ow; x++)
                    {
                        int r = 0, g = 0, b = 0, a = 0;
                        for (int yy = 0; yy < step; yy++)
                        for (int xx = 0; xx < step; xx++)
                        {
                            int s = ((y * step + yy) * w + (x * step + xx)) * 4;
                            b += bgra[s]; g += bgra[s + 1]; r += bgra[s + 2]; a += bgra[s + 3];
                        }
                        int o = (y * ow + x) * 4;
                        rgba[o] = (byte)(r / n); rgba[o + 1] = (byte)(g / n); rgba[o + 2] = (byte)(b / n); rgba[o + 3] = (byte)(a / n);
                    }
                    d.Rgba = rgba; d.W = ow; d.H = oh;
                }
            }
            catch (Exception e) { d.Error = $"{Path.GetFileName(file)}: {e.GetType().Name}: {e.Message}"; }
            return d;
        }

        /// <summary>Main thread: decoded PNGs become textures (a couple a frame).</summary>
        private void MakeDecodedTextures()
        {
            for (int k = 0; k < 2 && _decoded.TryDequeue(out Decoded d); k++)
            {
                _decoding.Remove(d.Png);
                if (d.Error != null || d.Rgba == null) { _failedFiles.Add(d.Png); LastError = d.Error ?? "decode failed"; Log.Info("ground plates: " + LastError); continue; }
                Texture t = Texture.CreateFromByteArray(d.Rgba, d.W, d.H);
                if (t == null) { _failedFiles.Add(d.Png); continue; }
                t.SetTextureAsAlwaysValid();
                _textures[d.Png] = t;
                TexturesMade++;
            }
        }

        protected override void OnEndMission()
        {
            if (Current == this) Current = null;
            foreach (Plate p in _plates) if (p.Entity != null) Remove(p);
            foreach (Texture t in _textures.Values) t?.ReleaseAfterNumberOfFrames(3);
            _textures.Clear();
            _materials.Clear();
        }
    }
}
