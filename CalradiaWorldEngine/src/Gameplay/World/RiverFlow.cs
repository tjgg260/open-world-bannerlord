using System;
using System.Collections.Generic;
using System.Globalization;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// River flow and foam (tools/design/LOOKS_AT_60.md row 15; battle_settings river_flow). The builder names every water
    /// plane over a river channel cwe_rflow_&lt;angle deg&gt;_&lt;speed cm/s&gt;_&lt;foam %&gt; (tools/world/rivers.py plane_flow,
    /// water_fill.xml) and bakes its speed and foam into its mesh arguments; streamed planes carry the same three values as
    /// extra columns of water_planes_&lt;scene&gt;.tsv (WaterStreamer).
    ///
    /// FOAM IS NOT DRAWN (R-133, read 2026-11-29): the local water shader (watermap.rsh, used by wat_canal_clear_2) defines
    /// compute_water_foam() but never calls it, and its foam_amount is computed and unused, so argument2.w ("foam power")
    /// changes nothing on screen. The foam value is kept (it is the builder's white-water estimate, and our own river shader,
    /// R-133 step 5, will read it); the only foam a river shows today is water_fill's prt_shore_foam particles at falls.
    /// See NATIVE_FINDINGS.md "Local water draws no foam".
    ///
    /// The planes' material, wat_canal_clear_2, has no flow: its two normal layers scroll against each other. Native's own
    /// flow is a flow map: the plane water shader (Shaders/Sources/water_shared_functions.rsh) reads texture slot 14 at the
    /// mesh's texture coordinate when the material has use_flowmap -- rg the direction (x negated), b the strength (x4) --
    /// and moves the detail normals along it (War Sails' river scenes do the same on the global water with a scene-wide
    /// flowmap.dds). No shipped plane material has the flag, so here each plane gets a copy of its material with
    /// use_flowmap added and a 4 x 4 flow texture of its direction and speed: one material per 16 directions x 4 speeds,
    /// shared. The plane's meta mesh is replaced by a copy first, so the shared editor_plane_high resource is never changed.
    ///
    /// Direction: the shader moves the pattern along (r * 2 - 1, -(g * 2 - 1)) in texture space. With u along the plane's
    /// x and v along its -y (the usual mesh convention, not yet seen in game) a world direction (cos a, sin a) is
    /// r = 0.5 + 0.5 cos a, g = 0.5 + 0.5 sin a; river_flow_flip_v flips g if the water runs upstream. If the plane's
    /// texture coordinate spans 0..1 over it (river_flow_uv_per_plane), the direction is corrected for its non-square size.
    /// </summary>
    public class RiverFlow : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public const string Prefix = "cwe_rflow_";
        private const int FlowSlot = 14, Directions = 16, Speeds = 4;
        private static readonly Dictionary<int, Material> Materials = new Dictionary<int, Material>();
        private static Material _base;
        private static bool _failed;
        private float _t;
        private bool _scanned;
        public static int Applied, Failed;

        public override void AfterStart()
        {
            Materials.Clear();
            _base = null;
            _failed = !BattleSettings.RiverFlow;
            Applied = Failed = 0;
        }

        public override void OnMissionTick(float dt)
        {
            if (_scanned || _failed) return;
            if ((_t += dt) < 3f) return;
            _scanned = true;
            int found = 0;
            foreach (string root in new[] { "cwe_water", "cwe_rivers" })
            {
                GameEntity r = Mission.Scene.FindEntityWithName(root);
                if (r == null) continue;
                foreach (GameEntity c in r.GetChildren())
                {
                    if (!TryParse(c.Name, out float a, out float v, out float foam)) continue;
                    found++;
                    Apply(c, a, v, foam);
                    if (_failed) break;
                }
            }
            Log.Info($"river flow: {Applied} of {found} baked river planes given flow ({Materials.Count} materials)" + (Failed > 0 ? $", {Failed} failed" : "") +
                     (_failed && BattleSettings.RiverFlow ? " -- off for this mission" : ""));
        }

        public static bool TryParse(string name, out float angle, out float speed, out float foam)
        {
            angle = speed = foam = 0f;
            if (name == null || !name.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            string[] f = name.Substring(Prefix.Length).Split('_');
            if (f.Length < 3) return false;
            var inv = CultureInfo.InvariantCulture;
            if (!int.TryParse(f[0], NumberStyles.Integer, inv, out int a) || !int.TryParse(f[1], NumberStyles.Integer, inv, out int s) ||
                !int.TryParse(f[2], NumberStyles.Integer, inv, out int fo)) return false;
            angle = a; speed = s / 100f; foam = fo / 100f;
            return true;
        }

        /// <summary>A plane's flow: its meta mesh replaced by a copy with the flow material and the speed and foam arguments
        /// (the builder's rivers.flow_arguments, repeated here for streamed planes).</summary>
        public static void Apply(GameEntity e, float angleDeg, float speed, float foam)
        {
            if (_failed || e == null || !BattleSettings.RiverFlow) return;
            try
            {
                MetaMesh mm = e.GetMetaMesh(0);
                if (mm == null) return;
                MatrixFrame f = e.GetGlobalFrame();
                float sx = Math.Max(0.01f, f.rotation.s.Length), sy = Math.Max(0.01f, f.rotation.f.Length);
                Material m = MaterialFor(angleDeg, speed, sx, sy);
                if (m == null) return;
                float tile = Tile;
                MetaMesh copy = mm.CreateCopy();
                for (int i = 0; i < copy.MeshCount; i++)
                {
                    Mesh mesh = copy.GetMeshAtIndex(i);
                    if (mesh == null) continue;
                    mesh.SetMaterial(m);
                    mesh.SetVectorArgument(10f * tile, 0.13f * (0.6f + 0.5f * speed), 0.42f, 0.9f);
                    // (.w is foam power: no effect in the native local water shader, see the class comment)
                    mesh.SetVectorArgument2(6f * tile, 0.18f * (0.6f + 0.5f * speed), 0.14f, 0.09f + 0.51f * foam);
                }
                e.RemoveMultiMesh(mm);
                e.AddMultiMesh(copy, true);
                Applied++;
            }
            catch (Exception ex)
            {
                Failed++;
                if (Failed >= 3)
                {
                    _failed = true;
                    Log.Info($"river flow: failed three times, off for this mission: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        private static Material MaterialFor(float angleDeg, float speed, float sx, float sy)
        {
            // Directions in texture space: the world direction, corrected for a plane whose texture spans it once.
            double a = angleDeg * Math.PI / 180.0;
            double u = Math.Cos(a), v = Math.Sin(a);
            if (BattleSettings.RiverFlowUvPerPlane && !BattleSettings.WaterWorldUv) { u /= sx; v /= sy; }   // (world UVs: no plane's size in them)
            double n = Math.Sqrt(u * u + v * v);
            if (n < 1e-6) return null;
            u /= n; v /= n;
            if (BattleSettings.RiverFlowFlipV) v = -v;
            int dir = ((int)Math.Round(Math.Atan2(v, u) / (2 * Math.PI) * Directions) % Directions + Directions) % Directions;
            int spd = Math.Max(0, Math.Min(Speeds - 1, (int)(speed / 0.65f)));
            int key = dir * Speeds + spd;
            if (Materials.TryGetValue(key, out Material have)) return have;
            if (_base == null) _base = Material.GetFromResource("wat_canal_clear_2");
            if (_base == null) { _failed = true; Log.Info("river flow: material wat_canal_clear_2 not found; off"); return null; }
            double qa = dir * 2 * Math.PI / Directions;
            float strength = Math.Max(0.2f, Math.Min(1f, (0.35f + 0.25f * (spd * 0.65f + 0.3f)) * BattleSettings.RiverFlowStrength));
            byte r = (byte)Math.Round(255 * (0.5 + 0.5 * Math.Cos(qa))), g = (byte)Math.Round(255 * (0.5 + 0.5 * Math.Sin(qa))), b = (byte)Math.Round(255 * strength);
            var px = new byte[4 * 4 * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = r; px[i + 1] = g; px[i + 2] = b; px[i + 3] = 0; }   // (a = white water for our river shader, R-133 step 5: none on a plane; native water_surface reads no slot 14)
            Texture t = Texture.CreateFromByteArray(px, 4, 4);
            if (t == null) { _failed = true; Log.Info("river flow: flow texture not created; off"); return null; }
            t.SetTextureAsAlwaysValid();
            Material m = _base.CreateCopy();
            m.Name = $"cwe_rflow_{dir}_{spd}";
            m.AddMaterialShaderFlag("use_flowmap", false);
            if (BattleSettings.WaterWorldUv) m.AddMaterialShaderFlag("use_world_space_uv", false);
            m.SetTextureAtSlot(FlowSlot, t);
            Materials[key] = m;
            return m;
        }

        public static string Report => $"river flow: {Applied} planes, {Materials.Count} materials" + (Failed > 0 ? $", {Failed} failed" : "")
                                      + (BattleSettings.WaterWorldUv ? $"; {StillApplied} still planes with world-metre waves" : "");

        /// <summary>water_world_uv: the planes' arguments scale texture coordinates (water_shared_functions.rsh: texture_scale =
        /// argument.x, the detail normals' = argument2.x). In a plane's own coordinates 0..1 they tiled 10 and 6 times over the
        /// plane, whatever its size; in world metres they tile that often over water_world_uv_m.</summary>
        private static float Tile => BattleSettings.WaterWorldUv ? 1f / BattleSettings.WaterWorldUvMetres : 1f;

        private static Material _still;
        public static int StillApplied;

        /// <summary>water_world_uv: a plane with no flow gets the world-metre copy of its material and the arguments for it (the
        /// prefab's, rescaled); a copy of its meta mesh, so the shared editor_plane_high resource is never changed.</summary>
        public static void ApplyStill(GameEntity e)
        {
            if (_failed || e == null || !BattleSettings.WaterWorldUv) return;
            try
            {
                MetaMesh mm = e.GetMetaMesh(0);
                if (mm == null) return;
                if (_still == null)
                {
                    if (_base == null) _base = Material.GetFromResource("wat_canal_clear_2");
                    if (_base == null) { _failed = true; Log.Info("water world uv: material wat_canal_clear_2 not found; off"); return; }
                    _still = _base.CreateCopy();
                    _still.Name = "cwe_water_world_uv";
                    _still.AddMaterialShaderFlag("use_world_space_uv", false);
                }
                float tile = Tile;
                MetaMesh copy = mm.CreateCopy();
                for (int i = 0; i < copy.MeshCount; i++)
                {
                    Mesh mesh = copy.GetMeshAtIndex(i);
                    if (mesh == null) continue;
                    mesh.SetMaterial(_still);
                    mesh.SetVectorArgument(10f * tile, 0.13f, 0.42f, 0.9f);       // (cwe_water_plane's arguments, rescaled)
                    mesh.SetVectorArgument2(6f * tile, 0.18f, 0.14f, 0.09f);
                }
                e.RemoveMultiMesh(mm);
                e.AddMultiMesh(copy, true);
                StillApplied++;
            }
            catch (Exception ex)
            {
                Failed++;
                if (Failed >= 3)
                {
                    _failed = true;
                    Log.Info($"water world uv: failed three times, off for this mission: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
    }
}
