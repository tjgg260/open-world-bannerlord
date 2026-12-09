using System;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Dry land under the sea level, step 1 (s5_region1/DRY_LAND_ENGINE_ROUTE.md; the user 2026-11-10: "In reality there are
    /// parts of the world on land under sea level"), behind dry_land_query=1 (off by default; it also applies ShipLevelPatch).
    /// The world has one global water level (26.9 m), so every point under it -- a village hollow, Mareiven's fields -- reads
    /// as under water. The builder's dry_land_&lt;scene&gt;.bin (tools/world/dry_land.py: 'CWSL' v1, -10000 on campaign land
    /// under the sea, NaN elsewhere) goes into ShipLevelPatch's table, where the engine's central water query (0x1B1EA0:
    /// Scene.GetWaterLevelAtPosition, the agents' movement mode, footsteps, swim splashes, missiles in water, the underwater
    /// sound) reads it: -10000 = no global water there (local water-body planes still count). The same table is kept here
    /// for our own code (<see cref="DryAt"/>, Naval.WorldWater.SeaLevelAt). Not covered here: the ~14 native sites that read
    /// the level directly (the wading slow-down first: step 2), the drawn water (step 4) and the underwater camera (step 5).
    /// </summary>
    public class DryLand : MissionBehavior
    {
        public const float DryLevel = -10000f;
        private static float _ox, _oy, _inv;
        private static int _nx, _ny;
        private static float[] _levels;
        private bool _done;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>True where the table marks the point dry (campaign land under the sea); false with no table.</summary>
        public static bool DryAt(float x, float y)
        {
            float[] t = _levels;
            int nx = _nx, ny = _ny;
            if (t == null || nx == 0) return false;
            int i = (int)Math.Floor((x - _ox) * _inv), j = (int)Math.Floor((y - _oy) * _inv);
            if (i < 0 || j < 0 || i >= nx || j >= ny || j * nx + i >= t.Length) return false;
            return t[j * nx + i] <= DryLevel + 1f;
        }

        public static int DryCells { get; private set; }

        public override void OnMissionTick(float dt)
        {
            if (_done || Mission.Scene == null) return;
            _done = true;
            try
            {
                string file = System.IO.Path.Combine(WorldData.Root, $"dry_land_{Mission.SceneName}.bin");
                string why = Load(file);
                Log.Info(why == null
                    ? $"dry land: {DryCells} dry cells from {System.IO.Path.GetFileName(file)}; engine table {(ShipLevelPatch.Active ? "set" : "not applied (" + ShipLevelPatch.Status + ")")}"
                    : $"dry land: none ({why})");
            }
            catch (Exception e)
            {
                WorldHealth.Fail(nameof(DryLand), e);
            }
        }

        public override void OnRemoveBehavior()
        {
            _nx = 0;
            _levels = null;
            ShipLevelPatch.ClearTable();
            base.OnRemoveBehavior();
        }

        /// <summary>The builder's dry_land file into our copy and the engine's table. The reason it was not loaded, or null.</summary>
        public static string Load(string path)
        {
            if (!System.IO.File.Exists(path)) return "no " + System.IO.Path.GetFileName(path);
            using (var r = new System.IO.BinaryReader(System.IO.File.OpenRead(path)))
            {
                if (new string(r.ReadChars(4)) != "CWSL" || r.ReadInt32() != 1) return "not a version 1 level file";
                float ox = r.ReadSingle(), oy = r.ReadSingle(), cell = r.ReadSingle();
                int nx = r.ReadInt32(), ny = r.ReadInt32();
                if (nx <= 0 || ny <= 0 || cell <= 0f || (long)nx * ny > 16L << 20) return $"bad header ({nx} x {ny}, {cell} m)";
                byte[] raw = r.ReadBytes(nx * ny * 4);
                if (raw.Length != nx * ny * 4) return "short file";
                var levels = new float[nx * ny];
                Buffer.BlockCopy(raw, 0, levels, 0, raw.Length);
                int dry = 0;
                foreach (float v in levels) if (v <= DryLevel + 1f) dry++;
                _nx = 0;   // (readers miss while it changes; the width goes in last)
                _levels = levels;
                _ox = ox; _oy = oy; _inv = 1f / cell; _ny = ny; _nx = nx;
                DryCells = dry;
                ShipLevelPatch.SetTable(ox, oy, cell, nx, ny, levels);
            }
            return null;
        }
    }
}
