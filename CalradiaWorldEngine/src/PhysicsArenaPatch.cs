using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Big-scene load buffers (relay 12-07). Fixed 4 MB bump buffers in the engine's scene load that a whole-map scene
    /// (1.59 M entities) overflows; past the end each hands back null and the engine writes through it. Each group is found
    /// by unique byte patterns (any engine build), all its sites or none, and only raised for a scene.xscene of 10 MB or more (the shipped
    /// world keeps the engine's 4 MB). Addresses below are TaleWorlds.Native.dll 6af2ff4c.
    /// <list type="bullet">
    /// <item>physics_arena_mb: the physics set-up (0x276bb0) builds 0x180-byte records (constructor 0xe0670) in a local
    /// arena of 0x40000, or 0x400000 when 0x38b50 says so; crashed at Native+0xE0688 (run 20261207_101223). One site.</item>
    /// <item>scene_list_pool_mb: a scene pass (0x1c1e90) makes a pool {base, ?, used@+0x10} of 0x400000 (mi_malloc, 0x1c1fd9)
    /// whose growing int lists (0x1c801d, 0x1c9b43) check "used &lt;= 0x400000"; crashed at Native+0x1C8087 after the tree
    /// thinning (run 20261207_120256). Four sites: the allocation and three checks.</item>
    /// </list>
    /// </summary>
    internal static class PhysicsArenaPatch
    {
        [DllImport("kernel32", SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);

        [DllImport("kernel32")]
        private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);

        [DllImport("kernel32")]
        private static extern IntPtr GetCurrentProcess();

        private struct Site { public byte[] Bytes; public int Imm; public int Want; }

        // mov ecx,0x40000 ; mov edx,0x400000 ; test al,al ; cmovne ecx,edx   (imm at +6)
        private static readonly Site[] Arena =
        {
            new Site { Bytes = new byte[] { 0xB9, 0x00, 0x00, 0x04, 0x00, 0xBA, 0x00, 0x00, 0x40, 0x00, 0x84, 0xC0, 0x0F, 0x45, 0xCA }, Imm = 6, Want = 1 },
        };

        private static readonly Site[] ListPool =
        {
            // mov r8b,0x1f ; mov edx,0x400000   (the pool's allocation)
            new Site { Bytes = new byte[] { 0x41, 0xB0, 0x1F, 0xBA, 0x00, 0x00, 0x40, 0x00 }, Imm = 4, Want = 1 },
            // mov [rbx+0x10],ecx ; cmp ecx,0x400000
            new Site { Bytes = new byte[] { 0x89, 0x4B, 0x10, 0x81, 0xF9, 0x00, 0x00, 0x40, 0x00 }, Imm = 5, Want = 1 },
            // mov [rdx+0x10],eax ; cmp eax,0x400000   (two list growers)
            new Site { Bytes = new byte[] { 0x89, 0x42, 0x10, 0x3D, 0x00, 0x00, 0x40, 0x00 }, Imm = 4, Want = 2 },
        };

        public static string Status { get; private set; } = "not run";

        public static void Apply(long largestSceneBytes)
        {
            try
            {
                int arena = XmlPoolRules.ArenaMbFor(BattleSettings.PhysicsArenaMb, largestSceneBytes);
                int list = XmlPoolRules.ListPoolMbFor(BattleSettings.SceneListPoolMb, largestSceneBytes);
                if (arena <= 4 && list <= 4) { Status = "off (the engine's 4 MB buffers)"; Log.Info("big-scene buffers: " + Status); return; }
                IntPtr image = EngineMap.Image;
                if (image == IntPtr.Zero) { Status = "engine image not found"; Log.Info("big-scene buffers: " + Status); return; }
                var text = Sections(image);
                string a = arena > 4 ? Raise(image, text, Arena, arena, "physics set-up arena") : "physics arena 4 MB";
                string l = list > 4 ? Raise(image, text, ListPool, list, "scene list pool") : "scene list pool 4 MB";
                Status = $"{a}; {l} (largest scene {largestSceneBytes >> 20} MB)";
                Log.Info("big-scene buffers: " + Status);
            }
            catch (Exception e)
            {
                Status = "failed: " + e.Message;
                Log.Info("big-scene buffers: " + Status);
            }
        }

        private static List<(int Va, byte[] Buf)> Sections(IntPtr image)
        {
            var list = new List<(int, byte[])>();
            int pe = Marshal.ReadInt32(image + 0x3C);
            int nsec = Marshal.ReadInt16(image + pe + 6);
            int optSize = Marshal.ReadInt16(image + pe + 20);
            for (int i = 0; i < nsec; i++)
            {
                IntPtr s = image + pe + 24 + optSize + i * 40;
                uint flags = (uint)Marshal.ReadInt32(s + 36);
                if ((flags & 0x20000000) == 0) continue;   // executable sections only
                int vsize = Marshal.ReadInt32(s + 8), va = Marshal.ReadInt32(s + 12);
                var buf = new byte[vsize];
                Marshal.Copy(image + va, buf, 0, vsize);
                list.Add((va, buf));
            }
            return list;
        }

        /// <summary>All of a group's sites, each found exactly as often as expected, or nothing is written.</summary>
        private static string Raise(IntPtr image, List<(int Va, byte[] Buf)> text, Site[] sites, int mb, string what)
        {
            var at = new List<IntPtr>();
            foreach (Site site in sites)
            {
                int n = 0;
                foreach (var (va, buf) in text)
                {
                    byte[] p = site.Bytes;
                    for (int j = 0; j + p.Length <= buf.Length; j++)
                    {
                        if (buf[j] != p[0]) continue;
                        int k = 1;
                        while (k < p.Length && buf[j + k] == p[k]) k++;
                        if (k == p.Length) { n++; at.Add(image + va + j + site.Imm); }
                    }
                }
                if (n != site.Want) return $"{what}: a pattern found {n} times (want {site.Want}): not applied";
            }
            foreach (IntPtr p in at)
            {
                VirtualProtect(p, (UIntPtr)4, 0x40, out uint old);
                Marshal.WriteInt32(p, mb << 20);
                VirtualProtect(p, (UIntPtr)4, old, out _);
                FlushInstructionCache(GetCurrentProcess(), p, (UIntPtr)4);
            }
            return $"{what} {mb} MB (was 4; {at.Count} sites)";
        }
    }
}
