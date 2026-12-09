using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using TaleWorlds.Engine;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// baked_gi: a settlement's own baked probe grid (PRT) in the open world (B4.4, the Sargot pilot;
    /// tools/re/PRT_BAKED_GI.md). The builder's stage (build_native_scene.py --prt-pilot, tools/world/prt_regrid.py) writes
    /// the grid re-gridded into world axes as SceneObj/&lt;world&gt;/prt_data.bin, one copy under every variant name the
    /// loader can look for, prt_pilot.txt (the fallback probe and prt_multiplier), and gi_data_exists=false.
    /// - scene+0x790 (gi_data_exists) is read only by the load (0x1B6790). With it false the engine never loads the
    ///   grid at scene load, so baked_gi=0 is the pilot-less world exactly: nothing to do but log.
    /// - baked_gi=1: once the scene's load state machine (0x1C4920, stage scene+0x2AA8) is past its PRT step (stage 6),
    ///   the engine's own reload runs: release 0x384B50, load 0x1B6790, finalize 0x3862B0, as the options menu does
    ///   mid-mission (scene tick 0x1B71F0) after the atmosphere version bump. The probes' visibility is then rendered
    ///   over the next frames (scene render 0x1A4380, any stage from 2).
    /// - Gates the load checks: scene+0x790, the player's lighting_quality &gt; 0 (config at Native+0xD9E1F0, +0xC40),
    ///   scene+0x2C50 == 0. The variant: the active levels' names (scene+0x98BE8 mask over the scene's level table),
    ///   sorted, "base" left out, each followed by a space; the first variant with exactly that name loads.
    /// - Inside the grid's box the shader lights shadows with the probes' baked sky visibility and sun bounce. Outside it
    ///   every pixel takes the probes around the fallback cell, not the envmap (prt_functions.rsh; with no active
    ///   neighbour, the fallback cell's colour index, 0 for an inactive cell: probe 0). So prt_pilot.txt names an open-sky
    ///   corner of 8 active probes (prt_regrid.open_sky_fallback); LIGHTING_OWN_BAKER.md question 4.
    /// - An older world built with gi_data_exists true and a matching name loads the grid itself. baked_gi=0 then releases
    ///   it through the engine's disable (0x386200) once seen.
    /// </summary>
    internal static class BakedGi
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void PtrFn(IntPtr p);

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x1b6790, 0x384b50, 0x386200, 0x3862b0, 0xd9e1f0 };
        private const int DisableRva = 0x386200, ReleaseRva = 0x384B50, LoadRva = 0x1B6790, FinalizeRva = 0x3862B0;
        private static readonly byte[] DisableBytes = { 0x40, 0x57, 0x48, 0x83, 0xEC, 0x30, 0x48, 0xC7, 0x44, 0x24, 0x20, 0xFE, 0xFF, 0xFF, 0xFF };
        // mov rax, [rip+disp] (the config slot), mov rdx, rcx; cmp dword [rax+0xC40], 0. Bytes 3-6 are the displacement, which
        // differs per build (v1.5.6: e9 ae a1 00): checked by where it points, not by value (see ReleaseMatches).
        private static readonly byte[] ReleaseBytes = { 0x48, 0x8B, 0x05, 0x99, 0x96, 0xA1, 0x00, 0x48, 0x8B, 0xD1, 0x83, 0xB8, 0x40, 0x0C, 0x00 };
        private static readonly byte[] LoadBytes = { 0x48, 0x8B, 0xC4, 0x55, 0x57, 0x41, 0x54, 0x41, 0x56, 0x41, 0x57, 0x48, 0x8D, 0x68, 0xC8 };
        private static readonly byte[] FinalizeBytes = { 0x48, 0x8B, 0xC4, 0x56, 0x57, 0x41, 0x56, 0x48, 0x81, 0xEC, 0xF0, 0x00, 0x00, 0x00, 0x48 };
        private const int ConfigSlot = 0xD9E1F0, LightingQuality = 0xC40;
        private const int PrtObject = 0x5A8, GiDataExists = 0x790, GateFlag = 0x2C50, Multiplier = 0x77C, Fallback = 0x784;
        private const int LoadStage = 0x2AA8, LevelMask = 0x98BE8, ScenePath = 0x994B8, VisibilityPass = 0x99501;

        public static string Report { get; private set; } = "not started";
        public static bool GridLoaded { get; private set; }
        private static bool _resolved, _ourLoad;
        private static float _waited, _ourLoadAt, _visAt = -1f;
        private static double _ourLoadMs;
        private static IntPtr _seen1, _seen2, _seen3;
        private const float WaitSeconds = 120f, StageWaitSeconds = 60f, AfterLoadSeconds = 10f;

        /// <summary>At the director's start, then at its 2 Hz slow tick until resolved.</summary>
        public static void Start(Scene scene)
        {
            _resolved = _ourLoad = false; _waited = _ourLoadAt = 0f; _visAt = -1f; _ourLoadMs = 0; _seen1 = _seen2 = _seen3 = IntPtr.Zero;
            _pilotOn = _pilotFailed = false; _engineFallback = null; _heldMultiplier = 0f;
            Check(scene, true);
        }

        public static void Tick(Scene scene, float dt)
        {
            if (scene == null) return;
            _waited += dt;
            if (!_resolved) Check(scene, false);
            else if (_visAt >= 0f && VisibilityQueue(scene) == 0)
            {
                Log.Info($"baked gi: the probes' visibility rendered in {_waited - _visAt:F1} s after the grid loaded");
                _visAt = -1f;
            }
            if (_resolved) { PilotTick(scene); MultiplierTick(scene); }
        }

        private static float _heldMultiplier, _ownMultiplier;

        /// <summary>baked_gi_multiplier (live, a test lever): the scene's prt_multiplier held at this value while it is above 0
        /// (0.7 = the window worlds' dimmed light of 2026-11-22), the light window's colours rebuilt; back to the grid's own at 0.</summary>
        private static void MultiplierTick(Scene scene)
        {
            float want = Math.Max(0f, BattleSettings.BakedGiMultiplier);
            if (want == _heldMultiplier || !GridLoaded) return;
            IntPtr s = AtmosphereBlock.Ptr(scene);
            if (s == IntPtr.Zero) return;
            if (_heldMultiplier <= 0f) _ownMultiplier = AtmosphereBlock.ReadFloat(s + Multiplier);
            float now = want > 0f ? want : _ownMultiplier;
            AtmosphereBlock.WriteFloat(s + Multiplier, now);
            Marshal.WriteInt32(s + AtmosphereBlock.Version, Marshal.ReadInt32(s + AtmosphereBlock.Version) + 1);
            PrtWindow.Recolour();
            _heldMultiplier = want;
            Log.Info($"baked gi: baked_gi_multiplier {(want > 0f ? "holds" : "off, back to")} {now:F2} (the grid's own {_ownMultiplier:F2})");
        }

        private static bool _pilotOn, _pilotFailed;
        private static float _engineMultiplier;
        private static int[] _engineFallback;

        /// <summary>baked_gi_pilot (live): a grid the ENGINE loaded at scene load (a window world built without
        /// gi_data_exists=false: rm89c, c2, c3, w1 of 2026-11-22) runs with the scene's own prt_multiplier and fallback
        /// probe (the template's 0.70) instead of prt_pilot.txt's, which our own load sets. On: the pilot's are put in and the
        /// light window's colours rebuilt; off again: the engine's back. Nothing happens for a grid our load brought in.</summary>
        private static void PilotTick(Scene scene)
        {
            bool want = BattleSettings.BakedGiPilot;
            if (want == _pilotOn || _pilotFailed || !GridLoaded || _ourLoad) return;
            IntPtr s = AtmosphereBlock.Ptr(scene);
            if (s == IntPtr.Zero) return;
            float multiplier;
            int[] fallback;
            if (want)
            {
                if (!Pilot(SceneFolder(s), out fallback, out multiplier) || multiplier <= 0f || fallback == null)
                {
                    _pilotFailed = true;
                    Log.Info("baked gi: baked_gi_pilot: no prt_pilot.txt to take the multiplier and fallback from");
                    return;
                }
                _engineMultiplier = AtmosphereBlock.ReadFloat(s + Multiplier);
                _engineFallback = new[] { Marshal.ReadInt32(s + Fallback), Marshal.ReadInt32(s + Fallback + 4), Marshal.ReadInt32(s + Fallback + 8) };
            }
            else { multiplier = _engineMultiplier; fallback = _engineFallback; }
            for (int k = 0; k < 3; k++) Marshal.WriteInt32(s + Fallback + 4 * k, fallback[k]);
            AtmosphereBlock.WriteFloat(s + Multiplier, multiplier);
            Marshal.WriteInt32(s + AtmosphereBlock.Version, Marshal.ReadInt32(s + AtmosphereBlock.Version) + 1);
            PrtWindow.Recolour();
            _pilotOn = want;
            Log.Info($"baked gi: baked_gi_pilot {(want ? "ON" : "off")}: prt_multiplier {multiplier:F2}, fallback ({fallback[0]}, {fallback[1]}, {fallback[2]})" +
                     (want ? $" from prt_pilot.txt (the engine's load had {_engineMultiplier:F2}, ({_engineFallback[0]}, {_engineFallback[1]}, {_engineFallback[2]}))" : ", the engine's load's own"));
        }

        /// <summary>baked_gi=1 only: true until the load resolves, then while the probes' visibility is still being rendered
        /// (the pair harness waits on it before a shot).</summary>
        public static bool Busy(Scene scene, out string why)
        {
            why = "";
            if (!BattleSettings.BakedGi || scene == null) return false;
            if (!_resolved) { why = "baked GI loading"; return true; }
            long n = GridLoaded ? VisibilityQueue(scene) : 0;
            if (n > 0) { why = $"baked GI visibility: {n} probes to render"; return true; }
            return false;
        }

        /// <summary>The probes still waiting for their visibility render: the PRT CPU object's queue (prt+0x3C8 -> +0x18 ..
        /// +0x20, 16-byte entries), which the scene render (0x1A4380, 0x517D20) works down a batch a frame and the scene
        /// load's stage 6 waits on. 0 when there is no grid.</summary>
        private static long VisibilityQueue(Scene scene)
        {
            IntPtr s = AtmosphereBlock.Ptr(scene);
            IntPtr prt = s == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(s + PrtObject);
            IntPtr cpu = prt == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(prt + 0x3C8);
            return cpu == IntPtr.Zero ? 0 : Math.Max(0, (Marshal.ReadInt64(cpu + 0x20) - Marshal.ReadInt64(cpu + 0x18)) >> 4);
        }

        private static void Check(Scene scene, bool first)
        {
            try
            {
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                IntPtr s = AtmosphereBlock.Ptr(scene);
                if (image == IntPtr.Zero || s == IntPtr.Zero) { Resolve("no engine or scene"); return; }
                int pe = Marshal.ReadInt32(image + 0x3C);
                bool stampOk = EngineMap.All(out _, CanonSites);
                int lq = -1;
                if (stampOk)
                {
                    IntPtr cfg = Marshal.ReadIntPtr(EngineMap.Must(ConfigSlot));
                    if (cfg != IntPtr.Zero) lq = Marshal.ReadInt32(cfg + LightingQuality);
                }
                IntPtr prt = Marshal.ReadIntPtr(s + PrtObject);
                IntPtr r1 = prt != IntPtr.Zero ? Marshal.ReadIntPtr(prt + 0x1C8) : IntPtr.Zero, r2 = prt != IntPtr.Zero ? Marshal.ReadIntPtr(prt + 0x1D0) : IntPtr.Zero,
                       r3 = prt != IntPtr.Zero ? Marshal.ReadIntPtr(prt + 0x1D8) : IntPtr.Zero, r4 = prt != IntPtr.Zero ? Marshal.ReadIntPtr(prt + 0x3C8) : IntPtr.Zero;
                bool loaded = prt != IntPtr.Zero && (r1 != IntPtr.Zero || r2 != IntPtr.Zero || r3 != IntPtr.Zero);
                bool steady = r1 == _seen1 && r2 == _seen2 && r3 == _seen3;
                _seen1 = r1; _seen2 = r2; _seen3 = r3;
                int gi = Marshal.ReadByte(s + GiDataExists), stage = Marshal.ReadInt32(s + LoadStage);
                string gates = $"gi_data_exists {gi}, lighting_quality {lq}, scene+0x2C50 {Marshal.ReadByte(s + GateFlag)}, " +
                               $"prt_multiplier {AtmosphereBlock.ReadFloat(s + Multiplier):F2}, fallback ({Marshal.ReadInt32(s + Fallback)}, {Marshal.ReadInt32(s + Fallback + 4)}, {Marshal.ReadInt32(s + Fallback + 8)}), " +
                               $"load stage {stage}, visibility pass {Marshal.ReadByte(s + VisibilityPass)}, resources {(r1 != IntPtr.Zero ? 1 : 0)}{(r2 != IntPtr.Zero ? 1 : 0)}{(r3 != IntPtr.Zero ? 1 : 0)} cpu {(r4 != IntPtr.Zero ? 1 : 0)}, after {_waited:F1} s";
                string dir = EnginePath(s + ScenePath);
                string target = Target(scene, s);
                if (first)
                {
                    // Off, nothing is opened (a file open can wait seconds on the virus scanner): only whether the file is there.
                    string file = dir == null ? null : System.IO.Path.Combine(dir, "prt_data.bin");
                    string inFile = file == null ? "no scene folder" : !File.Exists(file) ? file + ": no file" : file + $": {new FileInfo(file).Length:N0} bytes";
                    if (BattleSettings.BakedGi && file != null && File.Exists(file))
                    {
                        List<string> names = FileNames(dir);
                        inFile += names == null ? ", header unreadable" : $", {names.Count} names, '{target}' {(names.Contains(target) ? "present" : "ABSENT")}";
                        inFile += $"; prt_pilot.txt {(Pilot(dir, out _, out _) ? "read" : "none")}";
                    }
                    Log.Info($"baked gi: start, baked_gi {(BattleSettings.BakedGi ? 1 : 0)}; {gates}; level mask 0x{Marshal.ReadInt32(s + LevelMask):X} -> variant '{target}'; {inFile}");
                }

                if (!BattleSettings.BakedGi)
                {
                    if (!loaded && gi == 0) { Resolve($"baked GI off: gi_data_exists false, the engine loads no grid; {gates}"); return; }
                    if (!loaded && _waited < WaitSeconds) return;            // an older world's grid may still be loading
                    if (loaded && !steady && _waited < WaitSeconds) return;  // acted on at the next check with the same resources
                    if (!loaded) { Resolve($"baked GI off: no grid loaded after {WaitSeconds:F0} s (nothing to disable); {gates}"); return; }
                    if (!stampOk || !BytesMatch(EngineMap.Must(DisableRva), DisableBytes))
                    {
                        GridLoaded = true;
                        Resolve($"baked GI off REQUESTED but the engine's disable at 0x386200 did not check (other build or bytes): the grid stays; {gates}");
                        return;
                    }
                    Marshal.GetDelegateForFunctionPointer<PtrFn>(EngineMap.Must(DisableRva))(prt);
                    GridLoaded = false;
                    Resolve($"baked GI off: the loaded grid released through the engine's disable (0x386200); {gates}");
                    return;
                }

                if (loaded)
                {
                    if (!steady) return;
                    GridLoaded = true;
                    _visAt = _waited;
                    Resolve((_ourLoad ? $"baked GI ON: grid LOADED by our load ({_ourLoadMs:F0} ms at {_ourLoadAt:F1} s), variant '{target}'; "
                                      : $"baked GI ON: grid LOADED by the engine at scene load, variant '{target}'; ") +
                            $"{VisibilityQueue(scene)} probes' visibility to render; {gates}");
                    return;
                }
                if (_ourLoad)
                {
                    if (_waited - _ourLoadAt >= AfterLoadSeconds) Resolve($"baked GI ON: grid NOT LOADED {AfterLoadSeconds:F0} s after our load (variant '{target}'); {gates}");
                    return;
                }
                if (stage < 6 && _waited < StageWaitSeconds) return;   // the engine's own PRT step (stage 5) not passed yet
                string why = null;
                if (!stampOk) why = "other engine build";
                else if (!ReleaseMatches(EngineMap.Must(ReleaseRva)) || !BytesMatch(EngineMap.Must(LoadRva), LoadBytes) || !BytesMatch(EngineMap.Must(FinalizeRva), FinalizeBytes)) why = "load functions' bytes differ";
                else if (prt == IntPtr.Zero) why = "no PRT object";
                else if (lq <= 0) why = "lighting_quality 0 (the player's option)";
                else if (Marshal.ReadByte(s + GateFlag) != 0) why = "scene+0x2C50 set";
                else if (dir == null) why = "no scene folder";
                else
                {
                    List<string> names = FileNames(dir);
                    if (names == null) why = "no prt_data.bin in " + dir;
                    else if (!names.Contains(target)) why = $"variant '{target}' not in the file";
                }
                if (why != null) { Resolve($"baked GI ON: not loaded, {why}; {gates}"); return; }
                if (Pilot(dir, out int[] fb, out float mult))
                {
                    if (fb != null) for (int k = 0; k < 3; k++) Marshal.WriteInt32(s + Fallback + 4 * k, fb[k]);
                    if (mult > 0f) AtmosphereBlock.WriteFloat(s + Multiplier, mult);
                }
                Marshal.WriteByte(s + GiDataExists, 1);
                Marshal.WriteInt32(s + AtmosphereBlock.Version, Marshal.ReadInt32(s + AtmosphereBlock.Version) + 1);
                var sw = Stopwatch.StartNew();
                Marshal.GetDelegateForFunctionPointer<PtrFn>(EngineMap.Must(ReleaseRva))(prt);
                Marshal.GetDelegateForFunctionPointer<PtrFn>(EngineMap.Must(LoadRva))(s);
                Marshal.GetDelegateForFunctionPointer<PtrFn>(EngineMap.Must(FinalizeRva))(prt);
                _ourLoadMs = sw.Elapsed.TotalMilliseconds;
                _ourLoad = true; _ourLoadAt = _waited;
                Log.Info($"baked gi: our load ran in {_ourLoadMs:F0} ms at stage {stage}, {_waited:F1} s after the start; checking the resources next");
            }
            catch (Exception e) { Resolve($"failed: {e.GetType().Name}: {e.Message}"); }
        }

        private static void Resolve(string report)
        {
            _resolved = true;
            Report = report;
            Log.Info("baked gi: " + report);
        }

        /// <summary>The name 0x1B6790 asks the loader for: the scene's active levels, sorted, "base" left out, each with a
        /// trailing space (0x1C6BF0, 0x386FF0).</summary>
        private static string Target(Scene scene, IntPtr s)
        {
            int mask = Marshal.ReadInt32(s + LevelMask);
            var act = new List<string>();
            int n = Math.Min(scene.GetUpgradeLevelCount(), 32);
            for (int i = 0; i < n; i++)
            {
                string name = scene.GetUpgradeLevelNameOfIndex(i);
                if (!string.IsNullOrEmpty(name) && (mask & (1 << i)) != 0 && name != "base") act.Add(name);
            }
            act.Sort(string.CompareOrdinal);
            var sb = new StringBuilder();
            foreach (string a in act) sb.Append(a).Append(' ');
            return sb.ToString();
        }

        /// <summary>An engine path string (char* at +8, length at +0x10) as a file system path, or null. The engine writes the
        /// game folder as "$BASE" (the test on build 53: "$BASE/Modules/CalradiaWorldEnginePairs/SceneObj/cwe_naval_full"),
        /// resolved here as PhotoAtmosphere.ScenePath does.</summary>
        internal static string SceneFolder(IntPtr scene) => EnginePath(scene + ScenePath);

        private static string EnginePath(IntPtr at)
        {
            IntPtr p = Marshal.ReadIntPtr(at + 8);
            int len = Marshal.ReadInt32(at + 0x10);
            if (p == IntPtr.Zero || len <= 0 || len > 1024) return null;
            var b = new byte[len];
            Marshal.Copy(p, b, 0, len);
            string s = Encoding.UTF8.GetString(b).TrimEnd('\0');
            foreach (char c in s) if (c < 32) return null;
            // The game folder as an absolute path, as PhotoAtmosphere takes it. BasePath.Name is "../../" relative to
            // bin\Win64_Shipping_Client, and joining it again doubled the climb (build 54: "...\steamapps\Modules\...").
            string game = System.IO.Path.GetFullPath(System.IO.Path.Combine(ModulePaths.Own, "..", ".."));
            s = s.Replace("$BASE", game.TrimEnd('/', '\\')).Replace('/', System.IO.Path.DirectorySeparatorChar);
            return System.IO.Path.IsPathRooted(s) ? s : System.IO.Path.GetFullPath(System.IO.Path.Combine(game, s));
        }

        /// <summary>The variant names in dir/prt_data.bin's header (u32 header size, magic, count, {u32 length, name,
        /// u32 offset}), or null.</summary>
        private static List<string> FileNames(string dir)
        {
            try
            {
                if (dir == null) return null;
                string path = System.IO.Path.Combine(dir, "prt_data.bin");
                if (!File.Exists(path)) return null;
                using (var r = new BinaryReader(File.OpenRead(path)))
                {
                    int hs = r.ReadInt32();
                    if (hs < 8 || hs > 1 << 16) return null;
                    byte[] h = r.ReadBytes(hs);
                    int count = BitConverter.ToInt32(h, 4), at = 8;
                    var names = new List<string>();
                    for (int i = 0; i < count && at + 4 <= h.Length; i++)
                    {
                        int len = BitConverter.ToInt32(h, at); at += 4;
                        if (len < 0 || at + len + 4 > h.Length) break;
                        names.Add(Encoding.ASCII.GetString(h, at, len)); at += len + 4;
                    }
                    return names;
                }
            }
            catch (Exception) { return null; }
        }

        /// <summary>dir/prt_pilot.txt, the builder's "fallback x y z" and "multiplier m".</summary>
        private static bool Pilot(string dir, out int[] fallback, out float multiplier)
        {
            fallback = null; multiplier = 0f;
            try
            {
                if (dir == null) return false;
                string path = System.IO.Path.Combine(dir, "prt_pilot.txt");
                if (!File.Exists(path)) return false;
                foreach (string line in File.ReadAllLines(path))
                {
                    string[] f = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (f.Length == 4 && f[0] == "fallback")
                        fallback = new[] { int.Parse(f[1], CultureInfo.InvariantCulture), int.Parse(f[2], CultureInfo.InvariantCulture), int.Parse(f[3], CultureInfo.InvariantCulture) };
                    else if (f.Length == 2 && f[0] == "multiplier")
                        multiplier = float.Parse(f[1], CultureInfo.InvariantCulture);
                }
                // Tests: "gifallback:x,y,z" on the mode line, this run only (the pair copy's scene folder is the live one).
                string test = AutoTest.Enabled ? System.Linq.Enumerable.FirstOrDefault(AutoTest.Arguments, a => a.StartsWith("gifallback:", StringComparison.Ordinal)) : null;
                if (test != null) fallback = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(test.Substring(11).Split(','), v => int.Parse(v, CultureInfo.InvariantCulture)));
                return true;
            }
            catch (Exception) { return false; }
        }

        private static bool BytesMatch(IntPtr at, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) if (Marshal.ReadByte(at + i) != bytes[i]) return false;
            return true;
        }

        /// <summary>The release's bytes but its RIP displacement, which must reach this build's config slot.</summary>
        private static bool ReleaseMatches(IntPtr at)
        {
            for (int i = 0; i < ReleaseBytes.Length; i++) if ((i < 3 || i > 6) && Marshal.ReadByte(at + i) != ReleaseBytes[i]) return false;
            return at + 7 + Marshal.ReadInt32(at + 3) == EngineMap.Must(ConfigSlot);
        }
    }
}
