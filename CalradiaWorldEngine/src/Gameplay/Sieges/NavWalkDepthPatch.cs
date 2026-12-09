using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Caps the recursion of the navmesh segment walks behind IMBAgent.HasPathThroughNavigationFacesIDFromDirection
    /// (0x6E73E0) and its single-id twin (0x6E7170). Each walks the faces a straight 2D segment of an agent's path crosses,
    /// recursing into the next face; it excludes only the edge it came in through and keeps no visited set, and the depth
    /// argument it passes down ([rsp+0x118] / [rsp+0x108]) is never compared. On the world navmesh a walk could cycle
    /// (a segment through a shared vertex) until the 4 MB worker stack overflowed (0xC00000FD, siege spike runs 13 and 15).
    /// LadderQueueManager runs these walks every tick for each agent within 30 m of a ladder (OnTickParallelAux,
    /// ShouldAgentUseTheLadder). At depth 1024 (~210 KB of stack) the walk returns false: that agent is treated as not
    /// heading for the ladder at this tick. Hooks: 0x6E75BF and 0x6E7330 (the depth load before the recursive call).
    /// RE notes: side-session notes siege-native-crashes.md.
    /// </summary>
    internal static class NavWalkDepthPatch
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x6e7330, 0x6e7337, 0x6e73af, 0x6e743d, 0x6e75bf, 0x6e75c6 };
        private const int MaxDepth = 1024;
        // (hook, original 7 bytes 'mov eax, [rsp+disp32]', resume after them, the function's 'return false')
        private static readonly (int Hook, byte[] Bytes, int Resume, int Fail)[] Hooks =
        {
            (0x6E75BF, new byte[] { 0x8B, 0x84, 0x24, 0x18, 0x01, 0x00, 0x00 }, 0x6E75C6, 0x6E743D),
            (0x6E7330, new byte[] { 0x8B, 0x84, 0x24, 0x08, 0x01, 0x00, 0x00 }, 0x6E7337, 0x6E73AF),
        };

        private static IntPtr _counter;

        /// <summary>Walks cut short at the depth cap since load (each such walk answered "no path through" -- a ladder
        /// queue then does not take that agent). Diagnostics: a count that grows fast means the cap bites real approaches.</summary>
        public static int CutShort => _counter == IntPtr.Zero ? -1 : Marshal.ReadInt32(_counter);

        public static void Apply()
        {
            try
            {
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) return;
                int pe = Marshal.ReadInt32(image + 0x3C);
                if (!EngineMap.All(out string engineWhy, CanonSites)) return;
                foreach (var h in Hooks)
                {
                    for (int i = 0; i < h.Bytes.Length; i++)
                    {
                        if (Marshal.ReadByte(EngineMap.Must(h.Hook) + i) != h.Bytes[i])
                        {
                            Log.Info("navmesh walk depth patch: unexpected bytes at the hooks; not applied");
                            return;
                        }
                    }
                }
                IntPtr cave = OcclusionLeakPatch.AllocNear(image, 192);
                if (cave == IntPtr.Zero) return;
                long img = image.ToInt64();
                long at = cave.ToInt64();
                long counter = at + 128;                                                  // walks cut short (dword)
                Marshal.WriteInt32(new IntPtr(counter), 0);
                _counter = new IntPtr(counter);
                foreach (var h in Hooks)
                {
                    var c = new List<byte>(h.Bytes);                                      // mov eax, [rsp+depth]
                    c.Add(0x3D); c.AddRange(BitConverter.GetBytes(MaxDepth));             // cmp eax, MaxDepth
                    c.AddRange(new byte[] { 0x72, 0x0C });                                // jb resume (over the next 12 bytes)
                    c.AddRange(new byte[] { 0xF0, 0xFF, 0x05 }); Rel(c, at, counter);     // lock inc dword [rip+counter]
                    c.Add(0xE9); Rel(c, at, EngineMap.Must(h.Fail).ToInt64());                                // jmp return_false
                    c.Add(0xE9); Rel(c, at, EngineMap.Must(h.Resume).ToInt64());                              // resume: jmp back
                    Marshal.Copy(c.ToArray(), 0, new IntPtr(at), c.Count);
                    var j = new List<byte> { 0xE9 }; Rel(j, EngineMap.Must(h.Hook).ToInt64(), at);
                    while (j.Count < h.Bytes.Length) j.Add(0x90);
                    Write(EngineMap.Must(h.Hook), j.ToArray());
                    at += 64;
                }
                Log.Info($"code patch: navmesh segment walks (ladder queues) give up below depth {MaxDepth} instead of overflowing the stack");
            }
            catch (Exception ex)
            {
                Log.Info($"navmesh walk depth patch failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Appends the rel32 from the end of this 4-byte field (code placed at codeBase) to target.</summary>
        private static void Rel(List<byte> code, long codeBase, long target)
        {
            long next = codeBase + code.Count + 4;
            code.AddRange(BitConverter.GetBytes(checked((int)(target - next))));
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
