using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The star that does not move (DAYNIGHT_SEASONS.md 2.6): the night skyboxes carry stars but they turn with the
    /// skybox, so there is no fixed point to steer by. The pole star is one small camera-facing quad kept straight north
    /// (+Y) at an elevation equal to the latitude, shown once the sun is well down and fading in with the darkness.
    ///
    /// Why the first sprite (E1 spike S1) was never seen: it hung 5 km out, where the night fog had fully swallowed it,
    /// and its material was the default LIT one, black under a night sky, so an additive black added nothing. Now:
    /// - it follows the camera every frame at <see cref="Distance"/> (400 m: little fog, and since it moves with the
    ///   camera the distance only sets its angular size, kept at about 0.4 degrees);
    /// - its material is self-illuminated (the "self_illumination" shader flag with the glow in DiffuseMap2, the route
    ///   the doorway stills take, Gameplay/Interiors/DoorwayLooks), with an additive blend, so it glows by itself;
    /// - its texture is made here: a soft white-blue point with a faint cross (no asset needed), unless pole_star_material
    ///   names a material of the user's choosing.
    /// battle_settings pole_star=1.
    /// </summary>
    internal static class SkyMarkers
    {
        private const float Distance = 400f, AngularDegrees = 0.45f;
        private static GameEntity _star;
        internal static readonly bool WorldStateStar = WorldStatics.Register("SkyMarkers._star", () => _star = null, () => _star != null ? 1 : 0);
        private static bool _failed;
        private static Scene _scene;
        private static float _alpha = -1f;

        /// <summary>Every frame (the director's Tier A): follow the camera, fade with the darkness.</summary>
        public static void Tick(Mission mission, WorldClock.Sky sky)
        {
            if (!BattleSettings.PoleStar || _failed || mission?.Scene == null) return;
            try
            {
                if (_scene != mission.Scene) { _star = null; _scene = mission.Scene; _alpha = -1f; }
                if (_star == null) _star = Create(mission.Scene);
                if (_star == null) { _failed = true; return; }
                float a = MathF.Clamp((sky.Darkness - 0.4f) / 0.4f, 0f, 1f);
                if (Math.Abs(a - _alpha) > 0.02f)
                {
                    _star.SetVisibilityExcludeParents(a > 0.01f);
                    _star.SetAlpha(a);
                    _alpha = a;
                }
                if (a <= 0.01f) return;
                Vec3 cam = mission.Scene.LastFinalRenderCameraPosition;
                float phi = WorldClock.Latitude * WorldClock.Deg;
                Vec3 dir = new Vec3(0f, MathF.Cos(phi), MathF.Sin(phi));
                MatrixFrame f = MatrixFrame.Identity;
                f.origin = cam + dir * Distance;
                f.rotation.f = dir;   // the quad lies in the s/u plane, its face toward -f: toward the camera
                f.rotation.u = Vec3.Up;
                f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
                _star.SetGlobalFrame(in f);
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Info($"pole star failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static GameEntity Create(Scene scene)
        {
            Material m = null;
            string name = BattleSettings.PoleStarMaterial;
            if (!string.IsNullOrEmpty(name)) m = Material.GetFromResource(name);
            bool selfLit = false;
            if (m == null)
            {
                Texture t = StarTexture();
                m = Material.GetDefaultMaterial().CreateCopy();
                m.SetTexture(Material.MBTextureType.DiffuseMap, t);
                try
                {
                    ulong mask = m.GetShader()?.GetMaterialShaderFlagMask("self_illumination", false) ?? 0;
                    if (mask != 0)
                    {
                        m.AddMaterialShaderFlag("self_illumination", false);
                        m.SetShaderFlags(m.GetShaderFlags() | mask);
                        m.SetTexture(Material.MBTextureType.DiffuseMap2, t);
                        selfLit = true;
                    }
                }
                catch (Exception) { }
                m.SetAlphaBlendMode(Material.MBAlphaBlendMode.Add);
            }
            float size = 2f * Distance * MathF.Tan(AngularDegrees * WorldClock.Deg * 0.5f) * 2f;   // the glow's halo spans the quad; the core is ~half
            Mesh mesh = Mesh.CreateMesh(true);
            UIntPtr lockHandle = mesh.LockEditDataWrite();
            float h = size * 0.5f;
            Vec3 n = new Vec3(0f, -1f, 0f);
            int a = mesh.AddFaceCorner(new Vec3(-h, 0f, -h), n, new Vec2(0f, 1f), 0xFFFFFFFFu, lockHandle);
            int b = mesh.AddFaceCorner(new Vec3(h, 0f, -h), n, new Vec2(1f, 1f), 0xFFFFFFFFu, lockHandle);
            int c = mesh.AddFaceCorner(new Vec3(h, 0f, h), n, new Vec2(1f, 0f), 0xFFFFFFFFu, lockHandle);
            int d = mesh.AddFaceCorner(new Vec3(-h, 0f, h), n, new Vec2(0f, 0f), 0xFFFFFFFFu, lockHandle);
            mesh.AddFace(a, c, b, lockHandle);
            mesh.AddFace(a, d, c, lockHandle);
            mesh.SetMaterial(m);
            mesh.RecomputeBoundingBox();
            mesh.UnlockEditDataWrite(lockHandle);
            GameEntity e = GameEntity.CreateEmpty(scene, false);
            e.AddMesh(mesh);
            e.EntityFlags |= EntityFlags.NoOcclusionCulling;
            e.SetVisibilityExcludeParents(false);
            Log.Info($"pole star: sprite made ({(string.IsNullOrEmpty(name) ? $"its own texture, default material {(selfLit ? "self-lit" : "LIT (no self_illumination flag)")}, additive" : name)}), " +
                     $"{size:F1} m at {Distance:F0} m");
            return e;
        }

        /// <summary>A soft point of light with a faint four-ray cross, white with a touch of blue; black outside (additive).</summary>
        private static Texture StarTexture()
        {
            const int N = 64;
            var px = new byte[N * N * 4];
            float c = (N - 1) * 0.5f;
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x - c) / c, dy = (y - c) / c;
                float r = MathF.Sqrt(dx * dx + dy * dy);
                float core = MathF.Clamp(1f - r / 0.18f, 0f, 1f);
                float halo = (float)Math.Exp(-r * r / 0.05);
                float rays = (float)(Math.Exp(-dx * dx / 0.0008) + Math.Exp(-dy * dy / 0.0008)) * MathF.Clamp(1f - r, 0f, 1f) * 0.35f;
                float v = MathF.Clamp(core + 0.55f * halo + rays, 0f, 1f);
                int o = (y * N + x) * 4;
                px[o] = (byte)(255 * v * 0.92f);
                px[o + 1] = (byte)(255 * v * 0.95f);
                px[o + 2] = (byte)(255 * v);
                px[o + 3] = (byte)(255 * v);
            }
            Texture t = Texture.CreateFromByteArray(px, N, N);
            t?.SetTextureAsAlwaysValid();
            return t;
        }
    }
}
