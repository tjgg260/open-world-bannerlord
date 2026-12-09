using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Route A with the vanilla shader pack present (OWN_SKY.md, 2026-11-12). The pack holds the skybox permutation our sky
    /// material asks for (use_cubemap + use_360_panaroma), so the engine never compiles it and <see cref="SkyShaderHook"/>
    /// never runs. Each shader stage hands the pack's bytecode to the device (0x1F5930 in build 6aeb01c6: ID3D11Device
    /// vtable +0x78 CreatePixelShader); a failed create logs "rglShader_manager: CreatePixelShader failed for cached
    /// bytecode, will fallback to runtime compile" and the stage compiles skybox.rs at run time -- the compile SkyShaderHook
    /// turns into ours. So: while sky_own=5 first applies its material, the device's CreatePixelShader slot points here for
    /// as short a time as possible; the ONE creation whose bytecode is the pack's skybox use_cubemap + use_360_panaroma pixel
    /// shader (its size, DXBC checksum and input signature) is failed, and the original slot goes back at once. Everything
    /// else passes through untouched. Also put back at world close, at a timeout and on any exception. The vertex shader
    /// stays native's: cwe_sky.rs uses native's vs_skybox.
    /// The coordinator's go, 2026-11-12: armed as briefly as possible, exactly one failure, logged arm / hit / restore.
    /// Only the first own-sky world on a given run-time cache takes the hit: the engine then lists our permutations in
    /// CoreShaders\D3D11\shader_mapping.bin and from the next world on looks there first (the .sacx is gone, so it compiles
    /// straight away). SkyShaderHook puts the slot back at that main-pass compile, before any create.
    /// </summary>
    internal static class SkyCreateHookV1
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int CreatePixelShaderFn(IntPtr device, IntPtr code, UIntPtr length, IntPtr linkage, IntPtr shader);

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protect, out uint old);

        private const int E_FAIL = unchecked((int)0x80004005);
        private const int SlotOffset = 0x78;   // ID3D11Device::CreatePixelShader (index 15)
        // The pixel-shader case of 0x1F5930: mov rax,[rip+disp32]; xor r9d,r9d; mov rcx,[rax+0x1D78]; mov rax,[rcx];
        // mov r10,[rax+0x78] -- unique in TaleWorlds.Native.dll 6aeb01c6; the global it reads holds the engine's device.
        private static readonly byte[] Head = { 0x48, 0x8B, 0x05 };
        private static readonly byte[] Tail = { 0x45, 0x33, 0xC9, 0x48, 0x8B, 0x88, 0x78, 0x1D, 0x00, 0x00, 0x48, 0x8B, 0x01, 0x4C, 0x8B, 0x50, 0x78 };

        private static readonly object Gate = new object();
        private static IntPtr _slot, _original;
        private static CreatePixelShaderFn _hook, _passOn;
        private static volatile bool _armed;
        private static long _armedAt;
        private static int _seen;
        private static (long Size, string Sum)[] _targets = Array.Empty<(long, string)>();
        public static int Arms, Hits, Restores;   // this world (ResetCounts at its start)
        public static bool Armed => _armed;

        public static void ResetCounts() { Arms = Hits = Restores = 0; }

        /// <summary>sky_own_pack_ps: "size:checksum" pairs (the DXBC checksum as 32 hex digits), ';'-separated.</summary>
        private static (long, string)[] Targets(string text)
        {
            var list = new System.Collections.Generic.List<(long, string)>();
            foreach (string part in (text ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] f = part.Split(':');
                if (f.Length == 2 && long.TryParse(f[0].Trim(), out long n) && f[1].Trim().Length == 32) list.Add((n, f[1].Trim().ToLowerInvariant()));
            }
            return list.ToArray();
        }

        private static IntPtr Device(out string why)
        {
            why = "";
            IntPtr native = GetModuleHandle("TaleWorlds.Native.dll");
            if (native == IntPtr.Zero) { why = "TaleWorlds.Native.dll not loaded"; return IntPtr.Zero; }
            // Only the .text section is read (the section table: 40-byte headers after the optional header).
            int pe = Marshal.ReadInt32(native + 0x3C);
            int sections = Marshal.ReadInt16(native + pe + 6), optSize = Marshal.ReadInt16(native + pe + 20);
            int textRva = 0, textSize = 0;
            for (int s = 0; s < sections; s++)
            {
                IntPtr h = native + pe + 24 + optSize + s * 40;
                if (Marshal.ReadByte(h) == '.' && Marshal.ReadByte(h + 1) == 't' && Marshal.ReadByte(h + 2) == 'e' && Marshal.ReadByte(h + 3) == 'x' && Marshal.ReadByte(h + 4) == 't')
                {
                    textSize = Marshal.ReadInt32(h + 8);
                    textRva = Marshal.ReadInt32(h + 12);
                    break;
                }
            }
            if (textSize <= 0) { why = "no .text section in TaleWorlds.Native.dll"; return IntPtr.Zero; }
            byte[] img = new byte[textSize];
            Marshal.Copy(native + textRva, img, 0, textSize);
            int at = -1, found = 0;
            for (int i = 0; i + 7 + Tail.Length < textSize; i++)
            {
                if (img[i] != Head[0] || img[i + 1] != Head[1] || img[i + 2] != Head[2]) continue;
                bool ok = true;
                for (int k = 0; k < Tail.Length && ok; k++) ok = img[i + 7 + k] == Tail[k];
                if (!ok) continue;
                at = i;
                found++;
            }
            if (found != 1) { why = $"the CreatePixelShader site of the shader manager found {found} times (want 1)"; return IntPtr.Zero; }
            IntPtr global = native + textRva + at + 7 + BitConverter.ToInt32(img, at + 3);
            IntPtr holder = Marshal.ReadIntPtr(global);
            if (holder == IntPtr.Zero) { why = "the render device holder is not set yet"; return IntPtr.Zero; }
            IntPtr device = Marshal.ReadIntPtr(holder + 0x1D78);
            if (device == IntPtr.Zero) { why = "no D3D11 device yet"; return IntPtr.Zero; }
            return device;
        }

        private static bool InModule(IntPtr p, string module)
        {
            IntPtr m = GetModuleHandle(module);
            if (m == IntPtr.Zero) return false;
            int pe = Marshal.ReadInt32(m + 0x3C);
            long size = (uint)Marshal.ReadInt32(m + pe + 24 + 56);
            long a = p.ToInt64(), b = m.ToInt64();
            return a >= b && a < b + size;
        }

        /// <summary>Points the device's CreatePixelShader slot here until the pack's skybox pixel shader is created once (then
        /// failed and the slot put back) or <see cref="Disarm"/>. False and why when anything does not check out.</summary>
        public static bool Arm(out string why)
        {
            lock (Gate)
            {
                why = "";
                if (_armed) return true;
                if (BattleSettings.SkyOwnFailsafeTest == 2) { why = "test: sky_own_failsafe_test=2 (the create hook not armed)"; return false; }
                _targets = Targets(BattleSettings.SkyOwnPackPs);
                if (_targets.Length == 0) { why = "no target (sky_own_pack_ps empty)"; return false; }
                IntPtr device = Device(out why);
                if (device == IntPtr.Zero) return false;
                IntPtr vtable = Marshal.ReadIntPtr(device);
                if (!InModule(vtable, "d3d11.dll")) { why = $"the device's vtable 0x{vtable.ToInt64():x} is not in d3d11.dll"; return false; }
                IntPtr slot = vtable + SlotOffset;
                IntPtr original = Marshal.ReadIntPtr(slot);
                if (original == IntPtr.Zero) { why = "empty CreatePixelShader slot"; return false; }
                _original = original;
                _passOn = Marshal.GetDelegateForFunctionPointer<CreatePixelShaderFn>(original);
                if (_hook == null) _hook = Hook;
                IntPtr mine = Marshal.GetFunctionPointerForDelegate(_hook);
                if (!VirtualProtect(slot, (UIntPtr)8, 0x04, out uint old)) { why = "VirtualProtect refused the vtable slot"; return false; }
                Marshal.WriteIntPtr(slot, mine);
                VirtualProtect(slot, (UIntPtr)8, old, out _);
                _slot = slot;
                _seen = 0;
                _armedAt = Stopwatch.GetTimestamp();
                _armed = true;
                Arms++;
                SkyShaderHook.Note($"sky create hook: ARMED on the device's CreatePixelShader (vtable slot 0x{slot.ToInt64():x}, original " +
                    $"0x{original.ToInt64():x}{(InModule(original, "d3d11.dll") ? " in d3d11.dll" : " NOT in d3d11.dll -- chained as found")}); " +
                    $"target {string.Join(", ", Array.ConvertAll(_targets, t => t.Size + " B " + t.Sum))}; loading screen {Loading()}");
                return true;
            }
        }

        /// <summary>The original slot back (idempotent): after the hit, at a timeout, at world close, on an exception.</summary>
        public static void Disarm(string why)
        {
            lock (Gate)
            {
                if (_slot == IntPtr.Zero) { _armed = false; return; }
                _armed = false;
                if (VirtualProtect(_slot, (UIntPtr)8, 0x04, out uint old))
                {
                    Marshal.WriteIntPtr(_slot, _original);
                    VirtualProtect(_slot, (UIntPtr)8, old, out _);
                }
                long ms = (Stopwatch.GetTimestamp() - _armedAt) * 1000 / Stopwatch.Frequency;
                SkyShaderHook.Note($"sky create hook: RESTORED ({why}) after {ms} ms armed, {_seen} pixel shaders seen; slot 0x{_slot.ToInt64():x} = 0x{_original.ToInt64():x} again");
                _slot = IntPtr.Zero;
                Restores++;
            }
        }

        /// <summary>Per frame from OwnSky: puts the slot back when nothing matched within sky_own_arm_ms.</summary>
        public static void Tick()
        {
            if (_armed && (Stopwatch.GetTimestamp() - _armedAt) * 1000 / Stopwatch.Frequency > BattleSettings.SkyOwnArmMs) Disarm("timeout, no match");
        }

        /// <summary>The DXBC input signature's semantics with their indices ("SV_Position0,TEXCOORD0,..."), or "?".</summary>
        private static string InputSignature(IntPtr code, long n)
        {
            try
            {
                if (n < 32 || n > 4 << 20) return "?";
                byte[] b = new byte[n];
                Marshal.Copy(code, b, 0, (int)n);
                int nch = BitConverter.ToInt32(b, 28);
                for (int c = 0; c < nch; c++)
                {
                    int o = BitConverter.ToInt32(b, 32 + c * 4);
                    if (b[o] != 'I' || b[o + 1] != 'S' || b[o + 2] != 'G' || b[o + 3] != 'N') continue;
                    int body = o + 8, count = BitConverter.ToInt32(b, body);
                    var names = new string[count];
                    for (int k = 0; k < count; k++)
                    {
                        int no = BitConverter.ToInt32(b, body + 8 + k * 24), idx = BitConverter.ToInt32(b, body + 8 + k * 24 + 4);
                        int e = body + no;
                        while (e < b.Length && b[e] != 0) e++;
                        names[k] = System.Text.Encoding.ASCII.GetString(b, body + no, e - body - no) + idx;
                    }
                    return string.Join(",", names);
                }
            }
            catch { }
            return "?";
        }

        private static string Loading()
        {
            try { return TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive ? "UP" : "down"; } catch { return "?"; }
        }

        private static int Hook(IntPtr device, IntPtr code, UIntPtr length, IntPtr linkage, IntPtr shader)
        {
            try
            {
                if (_armed && code != IntPtr.Zero)
                {
                    System.Threading.Interlocked.Increment(ref _seen);
                    long n = (long)length.ToUInt64();
                    foreach (var t in _targets)
                    {
                        if (t.Size != n) continue;
                        byte[] head = new byte[20];
                        Marshal.Copy(code, head, 0, 20);
                        if (head[0] != 'D' || head[1] != 'X' || head[2] != 'B' || head[3] != 'C') continue;
                        string sum = BitConverter.ToString(head, 4, 16).Replace("-", "").ToLowerInvariant();
                        if (sum != t.Sum) continue;
                        // The pack strips the resource names (RDEF) from its bytecode; the input signature (ISGN) is kept:
                        // the skybox's VS_OUTPUT_SKYBOX semantics, checked when sky_own_pack_ps_sig names them.
                        string sig = InputSignature(code, n);
                        string want = BattleSettings.SkyOwnPackPsSig;
                        if (want.Length > 0 && sig != want)
                        {
                            SkyShaderHook.Note($"sky create hook: size and checksum match but the input signature '{sig}' is not '{want}' -- passed through");
                            continue;
                        }
                        bool first;
                        lock (Gate) { first = _armed; if (first) Hits++; }
                        if (!first) break;
                        Disarm("the one hit");
                        SkyShaderHook.Note($"sky create hook: HIT -- failed CreatePixelShader once for the pack's skybox pixel shader ({n} B, DXBC {sum}) " +
                            $"on thread {System.Threading.Thread.CurrentThread.ManagedThreadId}, loading screen {Loading()}; the engine falls back to its run-time compile");
                        return E_FAIL;
                    }
                }
            }
            catch (Exception e)
            {
                SkyShaderHook.Note($"sky create hook: {e.GetType().Name}: {e.Message} -- restoring");
                try { Disarm("exception"); } catch { }
            }
            return _passOn(device, code, length, linkage, shader);
        }
    }
}
