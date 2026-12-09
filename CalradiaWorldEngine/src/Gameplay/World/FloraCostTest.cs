using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.Serialization;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Test (battle_settings flora_cost_test=N, 0 = off): what a placed tree costs in the engine's own flora system. Build 65's
    /// cell trees (plain meta-mesh components) blink past ~50 m; native draws the same instances through the flora renderer
    /// (dithered LOD fades). The engine has a runtime way in: TerrainEditContext.AddPlacedFlora(kind, frame) queues an entry
    /// (native 0x431A50, terrain+0x1EA0) and FinalizeFlora (0x431C10) rebuilds the map's flora once and files each entry as a
    /// 0x198-byte flora object (0x44A930, 0x3EB530). At the world's start this places N trees of flora_cost_test_kind
    /// (default tree_high_r_pine) on a square grid flora_cost_test_spacing m apart (default 10) centred on flora_cost_test_at
    /// "x,y" (scene metres), on the terrain, turned at random, then finalizes once, and logs the time and the process's private
    /// memory before and after. The GPU side comes from the run's gpu.csv. TerrainEditContext's constructor makes a terrain, so
    /// the context is made without it, on the mission's scene.
    /// </summary>
    internal static class FloraCostTest
    {
        public static void Run(Scene scene)
        {
            int n = BattleSettings.FloraCostTest;
            if (n <= 0 || scene == null) return;
            try
            {
                string kind = BattleSettings.FloraCostTestKind;
                float spacing = BattleSettings.FloraCostTestSpacing;
                string[] at = BattleSettings.FloraCostTestAt.Split(',');
                float cx = float.Parse(at[0], CultureInfo.InvariantCulture), cy = float.Parse(at[1], CultureInfo.InvariantCulture);
                var ctx = (TerrainEditContext)FormatterServices.GetUninitializedObject(typeof(TerrainEditContext));
                typeof(TerrainEditContext).GetField("_scene", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
                    .SetValue(ctx, scene);
                int side = (int)Math.Ceiling(Math.Sqrt(n));
                float half = (side - 1) * spacing * 0.5f;
                var rnd = new Random(12345);
                int before = scene.GetFloraInstanceCount();
                long mem0 = PrivateMb();
                var w = Stopwatch.StartNew();
                int placed = 0;
                for (int i = 0; i < side && placed < n; i++)
                    for (int j = 0; j < side && placed < n; j++)
                    {
                        float x = cx - half + i * spacing + (float)(rnd.NextDouble() - 0.5) * spacing * 0.6f;
                        float y = cy - half + j * spacing + (float)(rnd.NextDouble() - 0.5) * spacing * 0.6f;
                        float z = scene.GetTerrainHeight(new Vec2(x, y));
                        MatrixFrame f = MatrixFrame.Identity;
                        f.rotation.RotateAboutUp((float)(rnd.NextDouble() * Math.PI * 2));
                        f.origin = new Vec3(x, y, z);
                        ctx.AddPlacedFlora(kind, ref f);
                        placed++;
                    }
                double addMs = w.Elapsed.TotalMilliseconds;
                long mem1 = PrivateMb();
                w.Restart();
                ctx.FinalizeFlora();
                double finMs = w.Elapsed.TotalMilliseconds;
                long mem2 = PrivateMb();
                int after = scene.GetFloraInstanceCount();
                Log.Info($"flora cost test: {placed} x {kind} on a {side}x{side} grid {spacing:F0} m apart round ({cx:F0},{cy:F0}): queued in {addMs:F0} ms " +
                         $"(private {mem0} -> {mem1} MB), FinalizeFlora {finMs:F0} ms (private -> {mem2} MB, {(mem2 - mem0) * 1048576.0 / Math.Max(1, placed):F0} B a tree); " +
                         $"flora instances {before} -> {after}");
            }
            catch (Exception e) { Log.Info($"flora cost test failed: {e.GetType().Name}: {e.Message}"); }
        }

        private static long PrivateMb()
        {
            using (var p = Process.GetCurrentProcess()) return p.PrivateMemorySize64 / 1048576;
        }
    }
}
