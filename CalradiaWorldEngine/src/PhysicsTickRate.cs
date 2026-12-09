using System;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The engine's PhysX step rate, read every frame from the engine config (TaleWorlds.Native 0x6ac88eb2:
    /// 0x365E0B / 0x365B4F load the config at [0xD9E1F0], float "physics_tick_rate" at +0x2680). 1.0 means 30 Hz,
    /// 0 means 20 Hz, anything else is taken literally as Hz; 0x370730 then owes floor(accumulated / step) substeps,
    /// at most 4 (2 with our 0x3707A1 patch). The field is adaptive, not a setting that holds: every mission tick moves it toward
    /// the frame rate, 20-90 Hz (see <see cref="Current"/>), so a value written here is only where that drift starts from, and
    /// below the 20 Hz floor it does not stay. Only the config value in memory is written (data, not code); the original is
    /// kept for Restore.
    /// </summary>
    internal static class PhysicsTickRate
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x365e0b, 0xd9e1f0 };
        private const int Site = 0x365E0B, ConfigGlobal = 0xD9E1F0, Field = 0x2680;
        // mov rax,[rip+0xa383de] ; movaps [rsp+0x30],xmm6 ; movss xmm6,[rip+..] ; movss xmm1,[rax+0x2680]
        private static readonly byte[] SiteBytes =
        {
            0x48, 0x8B, 0x05, 0xDE, 0x83, 0xA3, 0x00, 0x0F, 0x29, 0x74, 0x24, 0x30, 0xF3, 0x0F, 0x10, 0x35,
            0x85, 0x7E, 0x7C, 0x00, 0xF3, 0x0F, 0x10, 0x88, 0x80, 0x26, 0x00, 0x00,
        };

        private static IntPtr _field;
        private static float? _original;

        /// <summary>Why the field is not reachable (null when it is), for the callers' log lines.</summary>
        public static string Why { get; private set; }

        private static IntPtr FieldAddress()
        {
            if (_field != IntPtr.Zero) return _field;
            IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
            if (image == IntPtr.Zero) { Why = "no TaleWorlds.Native"; return IntPtr.Zero; }
            IntPtr site = EngineMap.At(Site);
            if (site == IntPtr.Zero) { Why = EngineMap.Why(Site); return IntPtr.Zero; }
            // The rip displacements (bytes 3-6 and 16-19) differ per build (v1.5.6: the exact-bytes check failed, so the rate
            // was never settable -- hp30 2026-11-08); the rest is checked, and the config global is taken from the site's own
            // mov rax,[rip+disp] instead of a mapped data address.
            for (int i = 0; i < SiteBytes.Length; i++)
            {
                if ((i >= 3 && i <= 6) || (i >= 16 && i <= 19)) continue;
                if (Marshal.ReadByte(site + i) != SiteBytes[i]) { Why = $"bytes at 0x{EngineMap.Rva(Site):x} differ (+{i})"; return IntPtr.Zero; }
            }
            IntPtr global = site + 7 + Marshal.ReadInt32(site + 3);
            IntPtr config = Marshal.ReadIntPtr(global);
            if (config == IntPtr.Zero) { Why = "engine config not loaded"; return IntPtr.Zero; }
            Why = null;
            _field = config + Field;
            return _field;
        }

        /// <summary>The configured value (the one found before any Set), or null when the engine is not the one RE'd.</summary>
        public static float? Configured
        {
            get
            {
                if (_original != null) return _original;
                IntPtr f = FieldAddress();
                return f == IntPtr.Zero ? (float?)null : BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(f)), 0);
            }
        }

        /// <summary>The value in the field now (null when not reachable). Not a constant: the mission tick (0x5B0497-0x5B0512)
        /// moves the step period 1 % a tick toward the frame time whenever they differ by more than -1/+2 %, and sets the rate
        /// through 0x4A8460 held to 20-90 Hz -- so PhysX steps about once a frame, and at battle frames of 50 ms or more the
        /// rate already sits at the 20 Hz floor (2026-11-08).</summary>
        public static float? Current
        {
            get
            {
                IntPtr f = FieldAddress();
                return f == IntPtr.Zero ? (float?)null : BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(f)), 0);
            }
        }

        /// <summary>The step rate in Hz the engine uses for a config value.</summary>
        public static float Hz(float configured) => configured == 1f ? 30f : configured == 0f ? 20f : configured;

        /// <summary>Sets the step rate in Hz (null = the configured value back). False when not applied.</summary>
        public static bool Set(float? hz)
        {
            IntPtr f = FieldAddress();
            if (f == IntPtr.Zero) return false;
            if (_original == null) _original = Configured;
            float value = hz ?? _original.Value;
            if (value <= 0f || value > 240f) return false;
            Marshal.WriteInt32(f, BitConverter.ToInt32(BitConverter.GetBytes(value), 0));
            return true;
        }
    }
}
