using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Spike R4b (tools/world/RIVERS_DESIGN.md 2.4), behind ship_level_patch=1 (read at start-up): the engine's water level
    /// for a position comes from a level table, so ships float on a river plane above the sea. Two hooks where native
    /// loads the sea level ([scene+0x4314]), each an 8-byte movss replaced by a jmp to a cave (tools/re/r4b_build.py):
    /// <list type="bullet">
    /// <item>A, 0x1B1EDA in 0x1B1EA0 (Scene.GetWaterLevelAtPosition's native side, and the managed callers behind it): the
    /// level at the asked point; on a table hit the sea's waves are not added.</item>
    /// <item>B, 0x1B2309 in 0x1B22F0 (Scene.GetBulkWaterLevelAtVolumes, NavalPhysics' buoyancy): one level per ship, at its
    /// frame's origin; on a hit the flat branch runs, not the wave job.</item>
    /// </list>
    /// The table is empty until <see cref="SetTable"/> fills it, and a point outside it or on a NaN cell runs native's own
    /// load, so with nothing set this changes nothing. Read from worker threads: the table is written before its width.
    /// Not covered: about 8 other native copies of the same load (swim checks, underwater camera; RIVERS_DESIGN 2.4).
    /// One exact DLL build: the image stamp and both hooks' original bytes must match.
    /// </summary>
    internal static class ShipLevelPatch
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        private const int CaveBuiltAt = 0xEE0000;   // r4b_build.py's fake base: the exits' rel32 are from there
        private const int DataOffset = 0x100;       // in our page: +0 ox, +4 oy, +8 1/cell, +12 nx, +16 ny, +24 table, +32/+36 hits
        // (hook, its original bytes, the cave, the movabs placeholder's offset, the exits)
        private static readonly (int Hook, string Old, string Cave, int Placeholder, int[] Exits)[] Hooks =
        {
            (0x1B1EDA, "f30f10b114430000",
             "515248b88877665544332211f30f1002f30f5c00f30f594008f30f2cc83b480c733af30f104204f30f5c4004f30f594008f30f2cd03b501073220faf500c01ca488b4818f30f1034910f2ef67a0ef0ff40205a594531c0e9861e2dff5a59f30f10b114430000e9771e2dff",
             4, new[] { 0x57, 0x66 }),
            (0x1B2309, "f30f109914430000",
             "515248b88877665544332211f3410f104130f30f5c00f30f594008f30f2cc83b480c7338f3410f104134f30f5c4004f30f594008f30f2cd03b5010731f0faf500c01ca488b4818f30f101c910f2edb7a0bf0ff40245a59e971232dff5a59f30f109914430000e9a6222dff",
             4, new[] { 0x57, 0x66 }),
        };

        private static IntPtr _data;

        public static bool Active => _data != IntPtr.Zero;
        public static string Status { get; private set; } = "not asked for";
        /// <summary>Table hits since start-up: position queries (A) and ships' buoyancy (B).</summary>
        public static int QueryHits => Active ? Marshal.ReadInt32(_data + 32) : -1;
        public static int ShipHits => Active ? Marshal.ReadInt32(_data + 36) : -1;

        public static void Apply()
        {
            try
            {
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) { Skip("the native module is not loaded"); return; }
                // Canon hooks (0x6ac88eb2) and the caves' exit targets, resolved for the running build (EngineMap).
                var canon = new System.Collections.Generic.List<int>();
                foreach (var h in Hooks) { canon.Add(h.Hook); canon.Add(h.Hook + 5); foreach (int exit in h.Exits) canon.Add(CaveBuiltAt + exit + 5 + BitConverter.ToInt32(Hex(h.Cave), exit + 1)); }
                if (!EngineMap.All(out string engineWhy, canon.ToArray())) { Skip("engine build: " + engineWhy); return; }
                foreach (var h in Hooks)
                {
                    byte[] old = Hex(h.Old);
                    for (int i = 0; i < old.Length; i++)
                        if (Marshal.ReadByte(EngineMap.Must(h.Hook) + i) != old[i]) { Skip($"0x{h.Hook:X} does not hold its original bytes"); return; }
                }
                IntPtr page = OcclusionLeakPatch.AllocNear(image, 0x1000);   // RWX: the data's counters are written by the caves
                if (page == IntPtr.Zero) { Skip("no memory within 2 GB of the engine"); return; }
                long img = image.ToInt64(), data = page.ToInt64() + DataOffset;
                for (int i = 0; i < 40; i += 4) Marshal.WriteInt32(new IntPtr(data + i), 0);   // nx = ny = 0: every lookup misses
                for (int k = 0; k < Hooks.Length; k++)
                {
                    var h = Hooks[k];
                    byte[] cave = Hex(h.Cave);
                    long at = page.ToInt64() + 0x80 * k;
                    Array.Copy(BitConverter.GetBytes(data), 0, cave, h.Placeholder, 8);
                    foreach (int exit in h.Exits)
                    {
                        if (cave[exit] != 0xE9) { Skip($"cave {k}'s exit at +0x{exit:X} is not a jmp rel32"); return; }
                        long target = EngineMap.Must(CaveBuiltAt + exit + 5 + BitConverter.ToInt32(cave, exit + 1)).ToInt64();
                        Array.Copy(BitConverter.GetBytes(checked((int)(target - (at + exit + 5)))), 0, cave, exit + 1, 4);
                    }
                    Marshal.Copy(cave, 0, new IntPtr(at), cave.Length);
                }
                _data = new IntPtr(data);
                for (int k = 0; k < Hooks.Length; k++)
                {
                    long at = page.ToInt64() + 0x80 * k, hook = EngineMap.Must(Hooks[k].Hook).ToInt64();
                    var j = new byte[8];
                    j[0] = 0xE9;
                    Array.Copy(BitConverter.GetBytes(checked((int)(at - (hook + 5)))), 0, j, 1, 4);
                    j[5] = j[6] = j[7] = 0x90;
                    Write(new IntPtr(hook), j);
                }
                Status = "patched";
                Log.Info($"code patch: water level table (R4b) at 0x1B1EDA and 0x1B2309, caves at 0x{page.ToInt64():X}; empty until a table is set");
            }
            catch (Exception ex)
            {
                Skip($"{ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Levels by cell, row by row from (ox, oy), <paramref name="cell"/> metres a side; NaN = native's level there.</summary>
        public static void SetTable(float ox, float oy, float cell, int nx, int ny, float[] levels)
        {
            if (!Active || levels.Length < nx * ny) return;
            Marshal.WriteInt32(_data + 12, 0);   // readers miss while it changes
            IntPtr table = Marshal.AllocHGlobal(levels.Length * 4);   // the old one is kept: a worker may still be reading it
            Marshal.Copy(levels, 0, table, levels.Length);
            Marshal.WriteInt64(_data + 24, table.ToInt64());
            Marshal.Copy(new[] { ox, oy, 1f / cell }, 0, _data, 3);
            Marshal.WriteInt32(_data + 16, ny);
            Marshal.WriteInt32(_data + 12, nx);
            Log.Info($"water level table: {nx} x {ny} cells of {cell:F0} m from ({ox:F0},{oy:F0})");
        }

        /// <summary>--river-upland's levels into the table (ShipLevels): the builder's ship_levels_&lt;scene&gt;.bin (rivers.write_ship_levels:
        /// 'CWSL', int 1, float ox oy cell, int nx ny, then nx * ny floats). The reason it was not loaded, or null.</summary>
        public static string LoadWorld(string path)
        {
            if (!Active) return "the patch is not applied (" + Status + ")";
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
                SetTable(ox, oy, cell, nx, ny, levels);
            }
            return null;
        }

        /// <summary>Every lookup misses again (native's level everywhere): the mission that set the table has ended.</summary>
        public static void ClearTable()
        {
            if (Active) Marshal.WriteInt32(_data + 12, 0);
        }

        private static void Skip(string why)
        {
            Status = why;
            Log.Info($"water level table (R4b) not applied: {why}");
        }

        private static byte[] Hex(string s)
        {
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = byte.Parse(s.Substring(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return b;
        }

        private static void Write(IntPtr at, byte[] bytes)
        {
            VirtualProtect(at, (UIntPtr)bytes.Length, 0x40, out uint old);
            Marshal.Copy(bytes, 0, at, bytes.Length);
            VirtualProtect(at, (UIntPtr)bytes.Length, old, out _);
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)bytes.Length);
        }
    }
}
