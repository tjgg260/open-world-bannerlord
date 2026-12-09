using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// Skips a static PhysX actor's setGlobalPose when it would store the pose the actor already has (battle_settings
    /// physx_static_pose_skip, default 0; G3's big-battle lane, 2026-11-08).
    /// <list type="bullet">
    /// <item>Why: in a fight the stepped world (630k statics, 1.1 M shapes) gets 24-37 static pose sets a frame, 47-91 % of them
    /// the pose the actor already had (physxchurn, runs 20261108_201701 / _205146). Each one flags the static's bounds for an
    /// update, and any static update makes ABP's static box manager merge all 1.1 M boxes on one thread that frame
    /// (BoxManager::prepareData, ~16 ms).</item>
    /// <item>How: NpRigidStatic's vtable slot 19 (PhysX_64 4.1.2, stamp 0x68710503: vtable 0x174EC8, +0x98 =
    /// setGlobalPose 0x34040) points at a cave. The cave reads the stored pose through slot 18 (getGlobalPose 0x33BA0, a leaf
    /// copy of the core or buffered pose), normalises the incoming quaternion exactly as setGlobalPose does (0x34064..0x340D2:
    /// ((x*x + y*y) + z*z) + w*w, s = 1 / sqrt, q * s, in that order), and compares all seven floats bit for bit. Equal: it
    /// returns (the original would have stored the identical numbers). Otherwise it jumps to the original with the original
    /// arguments.</item>
    /// <item>What a skipped call would have done besides storing the same pose: flag the actor's bounds and scene-query entry
    /// for a refresh, with identical numbers. Nothing else changes; PhysX may still re-derive a contact against that static
    /// from scratch when the flag is set, which the skip avoids (the same pose, the same collision).</item>
    /// <item>Global: every static actor of every scene goes through the slot. Removed at the mission's end. Counts of calls and
    /// skips are logged then. The cave has unwind data.</item>
    /// </list>
    /// </summary>
    internal static class PhysxPoseSkip
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32")] private static extern bool RtlAddFunctionTable(IntPtr functionTable, uint entryCount, ulong baseAddress);

        private const uint PhysxStamp = 0x68710503, PhysxSizeOfImage = 0x1BB000;
        private const int StaticVt = 0x174EC8, GetPose = 0x33BA0, SetPose = 0x34040;
        // setGlobalPose's normalisation, as compiled (0x34088..0x340D2): checked before the cave copies it
        private const int NormAt = 0x34088;
        private static readonly byte[] NormBytes =
        {
            0xF3, 0x0F, 0x59, 0xC3,                         // mulss xmm0, xmm3      y*y
            0xC1, 0xE8, 0x1E,                               // shr eax, 0x1e
            0xF3, 0x0F, 0x59, 0xCC,                         // mulss xmm1, xmm4      z*z
            0xF3, 0x0F, 0x59, 0xD6,                         // mulss xmm2, xmm6      x*x
            0xF3, 0x0F, 0x58, 0xD0,                         // addss xmm2, xmm0      x*x + y*y
            0x0F, 0x28, 0xC5,                               // movaps xmm0, xmm5
            0xF3, 0x0F, 0x59, 0xC5,                         // mulss xmm0, xmm5      w*w
            0xF3, 0x0F, 0x58, 0xD1,                         // addss xmm2, xmm1      + z*z
        };

        private static IntPtr _px, _cave, _slot;
        private static long _original;

        public static bool Active => _slot != IntPtr.Zero;
        public static string Status { get; private set; } = "not asked for";

        /// <summary>The ring of actors whose pose really changed (record on): 4096 actor pointers, the index counts every one.</summary>
        public const int RingEntries = 4096;
        public static IntPtr Ring => _cave == IntPtr.Zero ? IntPtr.Zero : _cave + RingAt;
        /// <summary>The cave's entry while installed (PhysxChurn chains onto it), else zero.</summary>
        public static long CaveEntry => Active ? _cave.ToInt64() : 0;
        public static uint RingIndex => _cave == IntPtr.Zero ? 0 : (uint)Marshal.ReadInt32(_cave + 0x21C);
        public static bool Skipping { get; private set; }
        public static bool Recording { get; private set; }
        private const int RingAt = 0x1000, CaveBytes = 0x10000;

        /// <summary>Installs the cave once; skip and record can each be asked for (a second call turns more on).</summary>
        public static void Install(bool skip, bool record)
        {
            if (Active)
            {
                if (skip && !Skipping) { Marshal.WriteInt32(_cave + 0x20C, 1); Skipping = true; }
                if (record && !Recording) { Marshal.WriteInt32(_cave + 0x218, 1); Recording = true; }
                return;
            }
            try
            {
                _px = GetModuleHandle("PhysX_64.dll");
                if (_px == IntPtr.Zero) { Status = "PhysX_64.dll not loaded"; return; }
                int pe = Marshal.ReadInt32(_px + 0x3C);
                uint stamp = (uint)Marshal.ReadInt32(_px + pe + 8), size = (uint)Marshal.ReadInt32(_px + pe + 0x50);
                if (stamp != PhysxStamp || size != PhysxSizeOfImage) { Status = $"PhysX_64.dll stamp {stamp:x8} / {size:x}, not the build read"; return; }
                IntPtr slot = _px + StaticVt + 0x98;
                if (Marshal.ReadInt64(slot) != _px.ToInt64() + SetPose) { Status = "setGlobalPose slot does not hold 0x34040 (another hook on it?)"; return; }
                if (Marshal.ReadInt64(_px + StaticVt + 0x90) != _px.ToInt64() + GetPose) { Status = "getGlobalPose slot does not hold 0x33BA0"; return; }
                for (int i = 0; i < NormBytes.Length; i++)
                    if (Marshal.ReadByte(_px + NormAt + i) != NormBytes[i]) { Status = $"setGlobalPose's normalisation differs at +{i}"; return; }
                // the stored normalisation constant must be 1.0f (movss xmm1, [rip+...] at 0x340A6)
                int rel = Marshal.ReadInt32(_px + 0x340A6 + 4);
                if (Marshal.ReadInt32(_px + 0x340A6 + 8 + rel) != BitConverter.ToInt32(BitConverter.GetBytes(1f), 0)) { Status = "normalisation constant is not 1.0"; return; }

                _cave = VirtualAlloc(IntPtr.Zero, (UIntPtr)CaveBytes, 0x3000, 0x40);
                if (_cave == IntPtr.Zero) { Status = "no memory"; return; }
                long at = _cave.ToInt64();
                long calls = at + 0x200, skips = at + 0x204, one = at + 0x208, skipOn = at + 0x20C, orig = at + 0x210, recOn = at + 0x218, recIdx = at + 0x21C;
                Marshal.WriteInt32(new IntPtr(calls), 0);
                Marshal.WriteInt32(new IntPtr(skips), 0);
                Marshal.WriteInt32(new IntPtr(one), BitConverter.ToInt32(BitConverter.GetBytes(1f), 0));
                Marshal.WriteInt32(new IntPtr(skipOn), skip ? 1 : 0);
                Marshal.WriteInt32(new IntPtr(recOn), record ? 1 : 0);
                Marshal.WriteInt32(new IntPtr(recIdx), 0);
                Marshal.WriteInt64(new IntPtr(orig), Marshal.ReadInt64(slot));
                Skipping = skip; Recording = record;
                byte[] code = Cave(at, calls, skips, one, orig, skipOn, recOn, recIdx, at + RingAt, out int prolog);
                if (code.Length > 0x180) { Status = "cave too long"; return; }
                Marshal.Copy(code, 0, _cave, code.Length);
                // unwind: push rbx (+1), push rsi (+2), push rdi (+3), sub rsp,0x50 (+7)
                long ui = at + 0x180;
                Marshal.Copy(new byte[] { 0x01, (byte)prolog, 0x04, 0x00, (byte)prolog, 0x92, 0x03, 0x70, 0x02, 0x60, 0x01, 0x30 }, 0, new IntPtr(ui), 12);
                long rf = at + 0x1A0;
                Marshal.WriteInt32(new IntPtr(rf), 0);
                Marshal.WriteInt32(new IntPtr(rf + 4), code.Length);
                Marshal.WriteInt32(new IntPtr(rf + 8), (int)(ui - at));
                if (!RtlAddFunctionTable(new IntPtr(rf), 1, (ulong)at)) { Status = "RtlAddFunctionTable failed"; return; }
                _original = Marshal.ReadInt64(slot);
                Swap(slot, at);
                _slot = slot;
                Status = $"on: {(skip ? "static setGlobalPose skipped when it would store the pose the actor has" : "no skipping")}" +
                         $"{(record ? "; real static moves recorded for the movers' census" : "")}";
            }
            catch (Exception e) { Status = $"failed: {e.GetType().Name}: {e.Message}"; }
        }

        /// <summary>(calls, skipped) since Install.</summary>
        public static (int Calls, int Skipped) Counts => _cave == IntPtr.Zero ? (0, 0) : (Marshal.ReadInt32(_cave + 0x200), Marshal.ReadInt32(_cave + 0x204));

        public static void Remove()
        {
            if (!Active) return;
            Swap(_slot, _original);
            _slot = IntPtr.Zero;
            Skipping = Recording = false;
            // (the cave stays: a thread may still be inside it)
        }

        private static void Swap(IntPtr slot, long value)
        {
            VirtualProtect(slot, (UIntPtr)8, 0x04, out uint old);
            Marshal.WriteInt64(slot, value);
            VirtualProtect(slot, (UIntPtr)8, old, out _);
        }

        private static byte[] Cave(long at, long calls, long skips, long one, long orig, long skipOn, long recOn, long recIdx, long ring, out int prolog)
        {
            var c = new List<byte>();
            void B(params byte[] b) => c.AddRange(b);
            void Rel(long target) => c.AddRange(BitConverter.GetBytes(checked((int)(target - (at + c.Count + 4)))));
            B(0x53, 0x56, 0x57);                            // push rbx; push rsi; push rdi
            B(0x48, 0x83, 0xEC, 0x50);                      // sub rsp, 0x50
            prolog = c.Count;                               // 7
            B(0xF0, 0xFF, 0x05); Rel(calls);                // lock inc dword [calls]
            B(0x48, 0x89, 0xCB);                            // mov rbx, rcx      (the actor)
            B(0x48, 0x89, 0xD6);                            // mov rsi, rdx      (the new pose)
            B(0x44, 0x89, 0xC7);                            // mov edi, r8d      (autowake)
            B(0x48, 0x8D, 0x54, 0x24, 0x20);                // lea rdx, [rsp+0x20]
            B(0x48, 0x8B, 0x03);                            // mov rax, [rbx]
            B(0xFF, 0x90, 0x90, 0x00, 0x00, 0x00);          // call [rax+0x90]   getGlobalPose -> [rsp+0x20..0x3C)
            B(0xF3, 0x0F, 0x10, 0x06);                      // movss xmm0, [rsi]      x
            B(0xF3, 0x0F, 0x10, 0x4E, 0x04);                // movss xmm1, [rsi+4]    y
            B(0xF3, 0x0F, 0x10, 0x56, 0x08);                // movss xmm2, [rsi+8]    z
            B(0xF3, 0x0F, 0x10, 0x5E, 0x0C);                // movss xmm3, [rsi+12]   w
            B(0x0F, 0x28, 0xE0, 0xF3, 0x0F, 0x59, 0xE0);    // xmm4 = x*x
            B(0x0F, 0x28, 0xE9, 0xF3, 0x0F, 0x59, 0xE9);    // xmm5 = y*y
            B(0xF3, 0x0F, 0x58, 0xE5);                      // xmm4 = x*x + y*y
            B(0x0F, 0x28, 0xEA, 0xF3, 0x0F, 0x59, 0xEA);    // xmm5 = z*z
            B(0xF3, 0x0F, 0x58, 0xE5);                      // xmm4 += z*z
            B(0x0F, 0x28, 0xEB, 0xF3, 0x0F, 0x59, 0xEB);    // xmm5 = w*w
            B(0xF3, 0x0F, 0x58, 0xE5);                      // xmm4 += w*w
            B(0xF3, 0x0F, 0x51, 0xE4);                      // sqrtss xmm4, xmm4
            B(0xF3, 0x0F, 0x10, 0x2D); Rel(one);            // movss xmm5, [one]
            B(0xF3, 0x0F, 0x5E, 0xEC);                      // divss xmm5, xmm4      s = 1 / sqrt
            B(0xF3, 0x0F, 0x59, 0xC5, 0xF3, 0x0F, 0x59, 0xCD, 0xF3, 0x0F, 0x59, 0xD5, 0xF3, 0x0F, 0x59, 0xDD);   // q *= s
            var jumps = new List<int>();
            void Cmp(byte[] load, byte disp)
            {
                B(load);
                B(0x3B, 0x44, 0x24, disp);                  // cmp eax, [rsp+disp]
                B(0x75, 0x00); jumps.Add(c.Count - 1);      // jne differ
            }
            Cmp(new byte[] { 0x66, 0x0F, 0x7E, 0xC0 }, 0x20);   // movd eax, xmm0
            Cmp(new byte[] { 0x66, 0x0F, 0x7E, 0xC8 }, 0x24);   // movd eax, xmm1
            Cmp(new byte[] { 0x66, 0x0F, 0x7E, 0xD0 }, 0x28);   // movd eax, xmm2
            Cmp(new byte[] { 0x66, 0x0F, 0x7E, 0xD8 }, 0x2C);   // movd eax, xmm3
            Cmp(new byte[] { 0x8B, 0x46, 0x10 }, 0x30);         // mov eax, [rsi+16]  p.x
            Cmp(new byte[] { 0x8B, 0x46, 0x14 }, 0x34);         // p.y
            Cmp(new byte[] { 0x8B, 0x46, 0x18 }, 0x38);         // p.z
            // the same pose: skipped if skipping is on, else passed on unrecorded
            B(0x83, 0x3D); Rel4(skipOn, 1); B(0x00);        // cmp dword [skipOn], 0
            B(0x74, 0x00); int toPass1 = c.Count - 1;       // je pass
            B(0xF0, 0xFF, 0x05); Rel(skips);                // lock inc dword [skips]
            B(0x48, 0x83, 0xC4, 0x50, 0x5F, 0x5E, 0x5B, 0xC3);   // add rsp,0x50; pop rdi; pop rsi; pop rbx; ret
            int differ = c.Count;
            foreach (int j in jumps) c[j] = (byte)checked((sbyte)(differ - (j + 1)));
            // a real move: the actor into the ring if recording is on (MoverBodies' census of statics that keep moving)
            B(0x83, 0x3D); Rel4(recOn, 1); B(0x00);         // cmp dword [recOn], 0
            B(0x74, 0x00); int toPass2 = c.Count - 1;       // je pass
            B(0xB8, 0x01, 0x00, 0x00, 0x00);                // mov eax, 1
            B(0xF0, 0x0F, 0xC1, 0x05); Rel(recIdx);         // lock xadd [recIdx], eax
            B(0x25); c.AddRange(BitConverter.GetBytes(RingEntries - 1));   // and eax, mask
            B(0x4C, 0x8D, 0x15); Rel(ring);                 // lea r10, [ring]
            B(0x49, 0x89, 0x1C, 0xC2);                      // mov [r10+rax*8], rbx
            int pass = c.Count;
            c[toPass1] = (byte)checked((sbyte)(pass - (toPass1 + 1)));
            c[toPass2] = (byte)checked((sbyte)(pass - (toPass2 + 1)));
            B(0x48, 0x89, 0xD9);                            // mov rcx, rbx
            B(0x48, 0x89, 0xF2);                            // mov rdx, rsi
            B(0x41, 0x89, 0xF8);                            // mov r8d, edi
            B(0x48, 0x83, 0xC4, 0x50, 0x5F, 0x5E, 0x5B);    // add rsp,0x50; pop rdi; pop rsi; pop rbx
            B(0xFF, 0x25); Rel(orig);                       // jmp [orig]
            return c.ToArray();

            // rip-relative disp32 for an instruction with `extra` immediate bytes after the displacement
            void Rel4(long target, int extra) => c.AddRange(BitConverter.GetBytes(checked((int)(target - (at + c.Count + 4 + extra)))));
        }
    }
}
