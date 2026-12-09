using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Route A with the vanilla shader pack present, shared (OWN_SKY.md 2026-11-12; s5_region1/OWF_VISIBLE_PLAN.md). The
    /// pack holds the permutations our materials ask for, so the engine never compiles them and <see cref="ShaderCompileHook"/>
    /// never sees them. Each shader stage hands the pack's bytecode to the device (the shader manager's create sites in build
    /// 6aeb01c6: ID3D11Device vtable +0x60 CreateVertexShader at 0x1F4D79, +0x78 CreatePixelShader at 0x1F4DC2, +0x80
    /// CreateHullShader at 0x1F4E59, +0x88 CreateDomainShader at 0x1F4E0C, file offsets); a failed create logs
    /// "rglShader_manager: Create&lt;Stage&gt;Shader failed for cached bytecode, will fallback to runtime compile" (the binary
    /// holds that line for every stage) and the stage compiles its source at run time -- the compile an entry of
    /// ShaderCompileHook turns into ours.
    /// One registry of targets (the own sky, the water field's sea), each with its own pack bytecode list:
    /// - each stage's create slot (d3d11.dll's own device vtable, process-wide) is taken once, recording what it held and
    ///   chaining to it, and kept while ANY armed target needs that stage; it goes back only when the last such target disarms,
    ///   and only if it still holds ours (an overlay that hooked after us is left alone, and said so);
    /// - a target fails each of its listed creates (stage + size + DXBC checksum [+ the pixel stage's input signature]) once,
    ///   then disarms; it also disarms at its timeout, at world close and on any exception -- a disarm touches that target only;
    /// - a probe target (no list) fails nothing and logs every create of its probe stages while armed (to find the list);
    /// - everything under one lock: creates come from loader threads.
    /// A list with pixel-stage sums only (every list before V2: "size:checksum") takes the pixel slot only, as before.
    /// </summary>
    internal static class ShaderCreateFail
    {
        internal enum Stage { Vertex = 0, Pixel = 1, Hull = 2, Domain = 3 }

        private static readonly int[] SlotOffsets = { 0x60, 0x78, 0x80, 0x88 };   // ID3D11Device indices 12, 15, 16, 17
        private static readonly string[] Api = { "CreateVertexShader", "CreatePixelShader", "CreateHullShader", "CreateDomainShader" };
        private static readonly string[] Tags = { "vs", "ps", "hs", "ds" };
        private static readonly Stage[] PixelOnly = { Stage.Pixel };

        internal sealed class Target
        {
            public string Name;                    // "sky", "water"
            public string Prefix;                  // "sky create hook"
            public string What;                    // "the pack's skybox pixel shader"
            public (Stage Stage, long Size, string Sum)[] Sums = Array.Empty<(Stage, long, string)>();
            public string Signature = "";          // the wanted pixel-stage input signature (all its pixel sums), or "" (not checked)
            /// <summary>S5 12-01 (water): also fail, once per checksum, every pixel create with exactly this input signature whose
            /// checksum no entry compiled (WaterDryPackRules.IsSeaPack); "" = off. Such a target never disarms on its hits: it
            /// stops 5 s after the loading screen goes down, or at its timeout.</summary>
            public string PixelSignature = "";
            public long TimeoutMs = 20000;
            public bool Probe;                     // fail nothing, log every create of ProbeStages while armed
            public Stage[] ProbeStages = PixelOnly;
            internal volatile bool Armed;           // (read without the lock by OwnSky, the gate and the compile thread)
            /// <summary>Disarm at the first hit of any listed sum (the sky: sky_own_pack_ps lists one sum per game build and a
            /// build creates only its own); false (water): only after every listed sum has hit.</summary>
            public bool DisarmAtFirstHit;
            /// <summary>0 (every target before the river's): each listed sum fails once. N: every create of a listed sum fails, up to N
            /// in all, and the owner disarms the target when its own compile has come (R-133: a canal and the ribbons share one pack
            /// bytecode, and the first create may be the canal's).</summary>
            public int MaxHits;
            internal long ArmedAt;
            internal int Seen;
            internal HashSet<string> HitSums = new HashSet<string>();
            internal List<string> SigHits = new List<string>(), ListHits = new List<string>();   // (S5 12-01) the pick line
            internal int SigPassed;                 // creates with the wanted signature passed through (run-time compiles)
            internal long LoadingDownAt;            // probe: when the loading screen was first seen down while armed
            internal Stage[] Holds = PixelOnly;     // the stages this arm took (fixed at Arm)
            public int ProbeLines = 2000;           // probe: at most this many create lines, then it disarms
            public int Arms, Hits, Restores;       // this world (ResetCounts at its start)
            public bool IsArmed => Armed;
            public void ResetCounts() { Arms = Hits = Restores = 0; }

            internal Stage[] Stages()
            {
                if (Probe) return ProbeStages != null && ProbeStages.Length > 0 ? ProbeStages : PixelOnly;
                var list = new List<Stage>();
                foreach (var s in Sums) if (!list.Contains(s.Stage)) list.Add(s.Stage);
                if (PixelSignature.Length > 0 && !list.Contains(Stage.Pixel)) list.Add(Stage.Pixel);
                list.Sort();
                return list.ToArray();
            }
        }

        // Every Create*Shader of ID3D11Device has this shape: (this, bytecode, length, class linkage, out shader).
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int CreateShaderFn(IntPtr device, IntPtr code, UIntPtr length, IntPtr linkage, IntPtr shader);

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protect, out uint old);

        private const int E_FAIL = unchecked((int)0x80004005);
        // The pixel-shader case of the shader manager: mov rax,[rip+disp32]; xor r9d,r9d; mov rcx,[rax+0x1D78]; mov rax,[rcx];
        // mov r10,[rax+0x78] -- unique in TaleWorlds.Native.dll 6aeb01c6; the global it reads holds the engine's device (the
        // device's vtable then gives every stage's slot).
        private static readonly byte[] Head = { 0x48, 0x8B, 0x05 };
        private static readonly byte[] Tail = { 0x45, 0x33, 0xC9, 0x48, 0x8B, 0x88, 0x78, 0x1D, 0x00, 0x00, 0x48, 0x8B, 0x01, 0x4C, 0x8B, 0x50, 0x78 };

        /// <summary>One stage's vtable slot and where our hook stands in it (the hybrid lane's review 12-12: it must never
        /// recurse). InSlot: the slot holds Mine, written by us. InChain: someone hooked the slot after us, so Mine sits in their
        /// chain and their saved original is Mine; then Original / PassOn are never re-read (re-taking the slot would chain us to
        /// them and them back to us: a stack overflow at a world load), nothing is written, and our hook stays live through them,
        /// passing straight on while nothing of this stage is armed.</summary>
        private sealed class Slot
        {
            public Stage Stage;
            public IntPtr At, Original, Mine;      // At found once a process
            public CreateShaderFn Hook, PassOn;    // Hook kept alive here (its pointer is in the vtable)
            public bool InSlot, InChain;
        }

        private static readonly object Gate = new object();
        private static readonly List<Target> Targets = new List<Target>();   // armed targets (under Gate)
        private static volatile Target[] _armed = new Target[0];             // the hooks' snapshot
        private static readonly Slot[] Slots = { new Slot { Stage = Stage.Vertex }, new Slot { Stage = Stage.Pixel }, new Slot { Stage = Stage.Hull }, new Slot { Stage = Stage.Domain } };

        /// <summary>"[stage:]size:checksum" entries (the DXBC checksum as 32 hex digits; stage vs / ps / hs / ds, ps when left out),
        /// ';'-separated.</summary>
        public static (Stage, long, string)[] ParseSums(string text)
        {
            var list = new List<(Stage, long, string)>();
            foreach (string part in (text ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] f = part.Split(':');
                Stage st = Stage.Pixel;
                int k = 0;
                if (f.Length == 3)
                {
                    int i = Array.IndexOf(Tags, f[0].Trim().ToLowerInvariant());
                    if (i < 0) continue;
                    st = (Stage)i;
                    k = 1;
                }
                else if (f.Length != 2) continue;
                if (long.TryParse(f[k].Trim(), out long n) && f[k + 1].Trim().Length == 32) list.Add((st, n, f[k + 1].Trim().ToLowerInvariant()));
            }
            return list.ToArray();
        }

        /// <summary>"vs,ps,ds" -> the stages (unknown names skipped; none -> the pixel stage).</summary>
        public static Stage[] ParseStages(string text)
        {
            var list = new List<Stage>();
            foreach (string part in (text ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int i = Array.IndexOf(Tags, part.Trim().ToLowerInvariant());
                if (i >= 0 && !list.Contains((Stage)i)) list.Add((Stage)i);
            }
            list.Sort();
            return list.Count > 0 ? list.ToArray() : PixelOnly;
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

        private static bool Needed(Stage st)
        {
            foreach (Target t in Targets) if (Array.IndexOf(t.Holds, st) >= 0) return true;
            return false;
        }

        /// <summary>Takes one stage's slot if no armed target holds it (under Gate). took: written now. note: how it stood.</summary>
        private static bool Take(Slot s, ref IntPtr device, out bool took, out string note, out string why)
        {
            took = false; note = ""; why = "";
            if (s.At == IntPtr.Zero)
            {
                if (device == IntPtr.Zero) { device = Device(out why); if (device == IntPtr.Zero) return false; }
                IntPtr vtable = Marshal.ReadIntPtr(device);
                if (!InModule(vtable, "d3d11.dll")) { why = $"the device's vtable 0x{vtable.ToInt64():x} is not in d3d11.dll"; return false; }
                IntPtr slot = vtable + SlotOffsets[(int)s.Stage];
                IntPtr original = Marshal.ReadIntPtr(slot);
                if (original == IntPtr.Zero) { why = $"empty {Api[(int)s.Stage]} slot"; return false; }
                if (s.Hook == null)
                {
                    Slot me = s;
                    s.Hook = (d, c, l, k, sh) => Hook(me, d, c, l, k, sh);
                    s.Mine = Marshal.GetFunctionPointerForDelegate(s.Hook);
                }
                s.PassOn = Marshal.GetDelegateForFunctionPointer<CreateShaderFn>(original);
                if (!VirtualProtect(slot, (UIntPtr)8, 0x04, out uint old)) { why = "VirtualProtect refused the vtable slot"; return false; }
                Marshal.WriteIntPtr(slot, s.Mine);
                VirtualProtect(slot, (UIntPtr)8, old, out _);
                s.At = slot;
                s.Original = original;
                s.InSlot = true;
                took = true;
            }
            else if (s.InChain)
            {
                // Left in someone's chain at the last disarm: never re-read the original (theirs calls Mine).
                if (Marshal.ReadIntPtr(s.At) == s.Mine) { s.InChain = false; s.InSlot = true; note = ", the slot holds ours again (the later hook went)"; }
                else note = $", in the chain of 0x{Marshal.ReadIntPtr(s.At).ToInt64():x} (hooked after us): nothing written";
            }
            else if (!s.InSlot)
            {
                // Put back cleanly last time: the slot held Original. If someone hooked it since, they hold the original, not
                // Mine (we were out), so chaining to them can't recurse.
                IntPtr now = Marshal.ReadIntPtr(s.At);
                if (now == s.Mine) { s.InSlot = true; note = ", the slot already held ours"; }   // (defensive: ours never becomes Original / PassOn)
                else
                {
                    if (now != s.Original) { note = $", chained to 0x{now.ToInt64():x} (hooked while we were out)"; s.Original = now; s.PassOn = Marshal.GetDelegateForFunctionPointer<CreateShaderFn>(now); }
                    if (!VirtualProtect(s.At, (UIntPtr)8, 0x04, out uint old)) { why = "VirtualProtect refused the vtable slot"; return false; }
                    Marshal.WriteIntPtr(s.At, s.Mine);
                    VirtualProtect(s.At, (UIntPtr)8, old, out _);
                    s.InSlot = true;
                    took = true;
                }
            }
            return true;
        }

        /// <summary>Puts one stage's slot back when no armed target needs it (under Gate); returns how it stands.</summary>
        private static string Release(Slot s)
        {
            if (s.At == IntPtr.Zero) return "";
            if (Needed(s.Stage))
            {
                var names = new List<string>();
                foreach (Target x in Targets) if (Array.IndexOf(x.Holds, s.Stage) >= 0) names.Add(x.Name);
                return $"slot 0x{s.At.ToInt64():x} kept for {string.Join(", ", names)}";
            }
            IntPtr now = Marshal.ReadIntPtr(s.At);
            if (s.InChain) return $"slot 0x{s.At.ToInt64():x} holds 0x{now.ToInt64():x}: still in its chain, passing straight on";
            if (!s.InSlot) return $"slot 0x{s.At.ToInt64():x} not ours (already put back)";
            if (now == s.Mine && VirtualProtect(s.At, (UIntPtr)8, 0x04, out uint old))
            {
                Marshal.WriteIntPtr(s.At, s.Original);
                VirtualProtect(s.At, (UIntPtr)8, old, out _);
                s.InSlot = false;
                return $"slot 0x{s.At.ToInt64():x} = 0x{s.Original.ToInt64():x} again";
            }
            s.InSlot = false;
            s.InChain = true;   // their saved original is Mine: never re-take the slot, never re-read the original
            return $"slot 0x{s.At.ToInt64():x} holds 0x{now.ToInt64():x}, not ours: left as found (someone hooked after us; our hook stays in their chain, passing straight on)";
        }

        private static string SlotLine(Slot s) =>
            $"vtable slot 0x{s.At.ToInt64():x}, original 0x{s.Original.ToInt64():x}" +
            (InModule(s.Original, "d3d11.dll") ? " in d3d11.dll" : " NOT in d3d11.dll -- chained as found");

        /// <summary>Arms a target: its stages' slots are taken now where no target holds them. False and why when anything does not
        /// check out (nothing changed then: slots this call took go back).</summary>
        public static bool Arm(Target t, out string why)
        {
            lock (Gate)
            {
                why = "";
                if (t.Armed) return true;
                if (!t.Probe && t.Sums.Length == 0 && t.PixelSignature.Length == 0) { why = "no target"; return false; }
                Stage[] stages = t.Stages();
                IntPtr device = IntPtr.Zero;
                var took = new List<Slot>();
                var parts = new List<string>();
                bool anyTook = false;
                foreach (Stage st in stages)
                {
                    Slot s = Slots[(int)st];
                    bool wasHeld = s.InSlot && Needed(st);
                    if (!Take(s, ref device, out bool tookNow, out string note, out why))
                    {
                        foreach (Slot back in took) Release(back);   // no armed target needs them (this one is not armed yet)
                        if (stages.Length > 1) why = $"{Api[(int)st]}: {why}";   // (one stage: the why as main had it)
                        return false;
                    }
                    if (tookNow) { took.Add(s); anyTook = true; }
                    string held = "";
                    if (!tookNow && wasHeld)
                    {
                        var names = new List<string>();
                        foreach (Target x in Targets) if (Array.IndexOf(x.Holds, st) >= 0) names.Add(x.Name);
                        held = $", already held for {string.Join(", ", names)}";
                    }
                    parts.Add((stages.Length > 1 ? Api[(int)st] + ": " : "") + SlotLine(s) + held + note);
                }
                t.Holds = stages;
                t.Seen = 0;
                t.LoadingDownAt = 0;
                t.HitSums.Clear();
                t.SigHits.Clear(); t.ListHits.Clear(); t.SigPassed = 0;
                t.ArmedAt = Stopwatch.GetTimestamp();
                t.Armed = true;
                t.Arms++;
                Targets.Add(t);
                _armed = Targets.ToArray();
                _ = anyTook;
                string apis = string.Join(" + ", Array.ConvertAll(stages, st => Api[(int)st]));
                ShaderCompileHook.Note($"{t.Prefix}: ARMED on the device's {apis} ({string.Join("; ", parts)}); " +
                    (t.Probe ? "probe: every create logged, none failed" :
                        $"target {string.Join(", ", Array.ConvertAll(t.Sums, s => (s.Stage == Stage.Pixel ? "" : Tags[(int)s.Stage] + " ") + s.Size + " B " + s.Sum))}" +
                        (t.PixelSignature.Length > 0 ? $"{(t.Sums.Length > 0 ? " + " : "")}pixel signature '{t.PixelSignature}' (not ours)" : "")) +
                    $"; loading screen {Loading()}");
                return true;
            }
        }

        /// <summary>Disarms one target (idempotent): after its hits, at its timeout, at world close, on an exception. A stage's slot
        /// goes back when no armed target is left on it, and only if it still holds ours.</summary>
        public static void Disarm(Target t, string why)
        {
            lock (Gate)
            {
                if (!t.Armed) return;
                t.Armed = false;
                t.Restores++;
                Targets.Remove(t);
                _armed = Targets.ToArray();
                long ms = (Stopwatch.GetTimestamp() - t.ArmedAt) * 1000 / Stopwatch.Frequency;
                var parts = new List<string>();
                foreach (Stage st in t.Holds) parts.Add((t.Holds.Length > 1 ? Api[(int)st] + ": " : "") + Release(Slots[(int)st]));
                string what = t.Holds.Length == 1 && t.Holds[0] == Stage.Pixel ? "pixel shaders" : "shaders";
                ShaderCompileHook.Note($"{t.Prefix}: RESTORED ({why}) after {ms} ms armed, {t.Seen} {what} seen; {string.Join("; ", parts)}");
                if (!t.Probe && (t.PixelSignature.Length > 0 || t.Name == "water"))   // (the sky's proof lines stay as they were)
                    // (S5 12-01, Relay) which path made the sea compile: the pack's creates failed (by signature / by list), or none
                    // failed and the engine compiled from source (the cache clean-up) -- "pick:" is what vc14's check reads
                    ShaderCompileHook.Note($"{t.Prefix}: pick: {t.SigHits.Count + t.ListHits.Count} failed -- by signature {t.SigHits.Count} [{string.Join(";", t.SigHits)}], " +
                        $"by list {t.ListHits.Count} [{string.Join(";", t.ListHits)}]; {t.SigPassed} with the signature passed through as run-time compiles; " +
                        (t.SigHits.Count + t.ListHits.Count == 0 ? "none failed: any of ours compiled is the engine's own run-time compile" : "the engine compiled those at run time"));
            }
        }

        /// <summary>Per frame: disarms the target when nothing matched within its timeout.</summary>
        public static void Tick(Target t)
        {
            if (!t.Armed) return;
            if ((Stopwatch.GetTimestamp() - t.ArmedAt) * 1000 / Stopwatch.Frequency > t.TimeoutMs) { Disarm(t, "timeout, no match"); return; }
            if (!t.Probe && t.PixelSignature.Length == 0) return;
            // The probe (and a signature target) stops 5 s after the loading screen goes down (native's own first-sight creates in play are not ours to
            // slow) or after ProbeLines lines.
            if (t.Probe && t.Seen >= t.ProbeLines) { Disarm(t, $"probe: {t.ProbeLines} creates logged"); return; }
            if (Loading() != "down") return;
            long nowTs = Stopwatch.GetTimestamp();
            if (t.LoadingDownAt == 0) t.LoadingDownAt = nowTs;
            else if ((nowTs - t.LoadingDownAt) * 1000 / Stopwatch.Frequency > 5000) Disarm(t, "probe: loading screen down + 5 s");
        }

        /// <summary>The DXBC input signature's semantics with their indices ("SV_Position0,TEXCOORD0,..."), or "?". Reads the
        /// container's chunk table and the ISGN chunk in place (no copy of the whole bytecode). Hull and domain stages keep
        /// their control-point input in ISGN too (patch constants are PCSG).</summary>
        internal static string InputSignature(IntPtr code, long n) => SignatureChunk(code, n, 'I', 'S', 'G', 'N', 24);

        /// <summary>The DXBC output signature (OSGN, or OSG5 with its stream field), as <see cref="InputSignature"/>: what tells
        /// the sea's vertex shaders apart (their input is the generic vertex layout, their output VS_OUTPUT_PLANE).</summary>
        internal static string OutputSignature(IntPtr code, long n)
        {
            string s = SignatureChunk(code, n, 'O', 'S', 'G', 'N', 24);
            return s != "?" ? s : SignatureChunk(code, n, 'O', 'S', 'G', '5', 28);
        }

        private static string SignatureChunk(IntPtr code, long n, char a, char b, char c3, char d, int stride)
        {
            try
            {
                if (n < 32 || n > 4 << 20) return "?";
                int nch = Marshal.ReadInt32(code, 28);
                if (nch <= 0 || nch > 64 || 32 + nch * 4 > n) return "?";
                for (int c = 0; c < nch; c++)
                {
                    int o = Marshal.ReadInt32(code, 32 + c * 4);
                    if (o < 0 || o + 16 > n) return "?";
                    if (Marshal.ReadByte(code, o) != a || Marshal.ReadByte(code, o + 1) != b || Marshal.ReadByte(code, o + 2) != c3 || Marshal.ReadByte(code, o + 3) != d) continue;
                    int body = o + 8, count = Marshal.ReadInt32(code, body);
                    // (OSG5 entries start with a 4-byte stream index, then the same fields as ISGN / OSGN.)
                    int lead = stride - 24;
                    if (count < 0 || count > 64 || body + 8 + count * stride > n) return "?";
                    var names = new string[count];
                    for (int k = 0; k < count; k++)
                    {
                        int no = Marshal.ReadInt32(code, body + 8 + k * stride + lead), idx = Marshal.ReadInt32(code, body + 8 + k * stride + lead + 4);
                        if (body + no >= n) return "?";
                        names[k] = Marshal.PtrToStringAnsi(code + body + no) + idx;
                    }
                    return string.Join(",", names);
                }
            }
            catch { }
            return "?";
        }
        internal static string Loading()
        {
            try { return TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive ? "UP" : "down"; } catch { return "?"; }
        }

        private static int Hook(Slot slot, IntPtr device, IntPtr code, UIntPtr length, IntPtr linkage, IntPtr shader)
        {
            Target[] armed = _armed;
            Stage st = slot.Stage;
            if (armed.Length > 0 && code != IntPtr.Zero)
            {
                Target current = null;
                try
                {
                    long n = (long)length.ToUInt64();
                    string sum = null;
                    // Probes first, so a create a failing target takes is still logged (the hybrid lane's review).
                    foreach (Target t in armed)
                    {
                        if (!t.Probe || Array.IndexOf(t.Holds, st) < 0) continue;
                        current = t;
                        try
                        {
                            if (sum == null) sum = Checksum(code, n);
                            int seen = System.Threading.Interlocked.Increment(ref t.Seen);
                            if (seen <= t.ProbeLines)
                                ShaderCompileHook.Note($"{t.Prefix}: probe -- {Api[(int)st]} {n} B DXBC {sum} sig '{InputSignature(code, n)}'" +
                                    (st == Stage.Pixel ? "" : $" out '{OutputSignature(code, n)}'") + $", loading screen {Loading()}");
                        }
                        catch (Exception e)
                        {
                            // (one probe's fault never skips another target's check of this create: the sky's hit)
                            ShaderCompileHook.Note($"{t.Prefix}: {e.GetType().Name}: {e.Message} -- restoring");
                            try { Disarm(t, "exception"); } catch { }
                        }
                    }
                    foreach (Target t in armed)
                    {
                        if (t.Probe || Array.IndexOf(t.Holds, st) < 0) continue;
                        current = t;
                        try
                        {
                            System.Threading.Interlocked.Increment(ref t.Seen);
                            foreach (var s in t.Sums)
                            {
                                // (size first: a target armed into play, the river's, costs one compare per other create)
                                if (s.Stage != st || s.Size != n) continue;
                                if (sum == null) sum = Checksum(code, n);
                                if (s.Sum != sum) continue;
                                // The pack strips the resource names (RDEF) from its bytecode; the input signature (ISGN) is kept.
                                if (st == Stage.Pixel && t.Signature.Length > 0)
                                {
                                    string sig = InputSignature(code, n);
                                    if (sig != t.Signature)
                                    {
                                        ShaderCompileHook.Note($"{t.Prefix}: size and checksum match but the input signature '{sig}' is not '{t.Signature}' -- passed through");
                                        continue;
                                    }
                                }
                                string key = Tags[(int)st] + ":" + sum;
                                bool fail, last;
                                lock (Gate)
                                {
                                    if (t.MaxHits > 0)
                                    {
                                        // (the river's: several permutations share one pack bytecode -- a canal and the ribbons -- so
                                        // each create of it fails, up to MaxHits; its owner disarms once its own compile came)
                                        fail = t.Armed && t.Hits < t.MaxHits;
                                        if (fail) { t.HitSums.Add(key); t.Hits++; t.ListHits.Add($"{n}:{sum}"); }
                                        last = fail && t.Hits >= t.MaxHits;
                                    }
                                    else
                                    {
                                        fail = t.Armed && t.HitSums.Add(key);
                                        if (fail) { t.Hits++; t.ListHits.Add($"{n}:{sum}"); }
                                        last = fail && t.PixelSignature.Length == 0 && (t.DisarmAtFirstHit || t.HitSums.Count >= t.Sums.Length);
                                    }
                                }
                                if (!fail) break;
                                if (last) Disarm(t, t.MaxHits > 0 ? $"{t.MaxHits} hits (its cap)" : t.DisarmAtFirstHit || t.Sums.Length == 1 ? "the one hit" : $"the one hits ({t.Sums.Length})");
                                ShaderCompileHook.Note($"{t.Prefix}: HIT -- failed {Api[(int)st]} once for {t.What} ({n} B, DXBC {sum}) " +
                                    $"on thread {System.Threading.Thread.CurrentThread.ManagedThreadId}, loading screen {Loading()}; the engine falls back to its run-time compile");
                                return E_FAIL;
                            }
                            if (st == Stage.Pixel && t.PixelSignature.Length > 0)
                            {
                                // (S5 12-01) the sea's pack shaders by their input signature, whatever this build's checksums are
                                string sig = InputSignature(code, n);
                                if (WaterDryPackRules.IsSeaPack(sig, sum, t.PixelSignature, ShaderCompileHook.Ours))
                                {
                                    string key = Tags[(int)st] + ":" + sum;
                                    bool fail;
                                    lock (Gate)
                                    {
                                        fail = t.Armed && t.HitSums.Add(key);
                                        if (fail) { t.Hits++; t.SigHits.Add($"{n}:{sum}"); }
                                    }
                                    if (fail)
                                    {
                                        ShaderCompileHook.Note($"{t.Prefix}: HIT -- failed {Api[(int)st]} once for {t.What} by its signature ({n} B, DXBC {sum}, sig '{sig}') " +
                                            $"on thread {System.Threading.Thread.CurrentThread.ManagedThreadId}, loading screen {Loading()}; the engine falls back to its run-time compile");
                                        return E_FAIL;
                                    }
                                }
                                else if (sig == t.PixelSignature)
                                {
                                    lock (Gate) t.SigPassed++;
                                    ShaderCompileHook.Note($"{t.Prefix}: a create with the sea's signature passed through ({n} B, DXBC {sum}: a run-time compile)");
                                }
                            }
                        }
                        catch (Exception e)
                        {
                            // (one target's fault never skips another target's check of this create)
                            ShaderCompileHook.Note($"{t.Prefix}: {e.GetType().Name}: {e.Message} -- restoring");
                            try { Disarm(t, "exception"); } catch { }
                        }
                    }
                }
                catch (Exception e)
                {
                    ShaderCompileHook.Note($"{current?.Prefix ?? "shader create hook"}: {e.GetType().Name}: {e.Message} -- restoring");
                    try { if (current != null) Disarm(current, "exception"); } catch { }
                }
            }
            return slot.PassOn(device, code, length, linkage, shader);
        }

        private static string Checksum(IntPtr code, long n)
        {
            if (n >= 20 && Marshal.ReadByte(code) == 'D' && Marshal.ReadByte(code, 1) == 'X' && Marshal.ReadByte(code, 2) == 'B' && Marshal.ReadByte(code, 3) == 'C')
            {
                byte[] head = new byte[16];
                Marshal.Copy(code + 4, head, 0, 16);
                return BitConverter.ToString(head).Replace("-", "").ToLowerInvariant();
            }
            return "";
        }
    }
}
