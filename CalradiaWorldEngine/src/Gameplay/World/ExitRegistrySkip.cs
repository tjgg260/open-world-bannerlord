using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// exit_registry_skip (default 0): on the way to the main menu, the world's scene clear (inside Mission.FinalizeMission, 4.7-6.0 s)
    /// runs without the scene entity registry's two per-entity look-ups -- for the world's scene only.
    /// - The clear (canon 0x1AE960, build 6aeb01c6 0x1AE880) copies the registry's root vector (rglScene+0x990c8 +0x78, = scene+0x99140)
    ///   into a temporary array and removes each root from that copy, front first (the recursive tree removal, build 0x32DF10).
    /// - Each removal calls canon 0x407640 (build 0x407DB0, registry in rbx), which looks the entity up from the front in the registry
    ///   vector +0xC8 and erases it with a memmove of the rest, then canon 0x407740 (build 0x407EB0, registry in rbp), which does the same
    ///   in the root vector +0x78, then walks the set at +0x98 and erases and releases its node. So the clear costs those vectors' sizes squared.
    /// - FRZX_b1 (11-12): all 4 HANG samples in FinalizeMission sit in those two look-up loops (0x407DF5 x3, 0x407EF7). The physics-object
    ///   list's look-up (exit_body_list_skip, FRZX_x0's samples) saved nothing: 4,687 ms emptied against 4,668 ms.
    /// - With the switch, for FinalizeMission only, each look-up's head becomes a jump to a stub (bytes checked): for the entities, the
    ///   vector-end load before the search (canon 0x407672: 48 8B 83 D0 00 00 00), since XmlPoolPatch rewrites the search itself to run from
    ///   the back (FRZX_r0/r1 11-12: the first sites were the rewritten bytes, so the switch stayed off; and from the back, a front-first
    ///   clear walks the whole vector for every entity); for the roots, the search's `cmp; je` (canon 0x407782: 48 3B D0 74 18). If the
    ///   registry is the world scene's, the stub sets the registers native's "not found" leaves and jumps past the erase; any other scene's
    ///   runs the native look-up and erase and is counted (the coordinator's check: non-zero means other scenes removed entities in the
    ///   window, and they kept native behaviour). The set's walk, the slot table, the entity's removal from scene, physics and memory all run as before.
    /// - After FinalizeMission (a finalizer, so also on a throw) the bytes are put back and the world registry's two vectors are set empty
    ///   (end = begin, storage kept), the state a whole clear leaves them in; their sizes are logged before and after either way.
    ///   FRZX_r2/r3 (11-12): 5,074 -> 3,026 ms, 98,753 look-ups skipped, other scenes 0; native frees both vectors after its clear either way.
    /// - exit_map_registry_skip (default 0): the same for the campaign map's scene inside MapScreen.OnFinalize (1.0-1.2 s; r3's sample there
    ///   is the same erase, 0x407E1C, under 0x1AF537 > 0x1AE9FA from managed code), on either route out once the world is leaving.
    ///   One window is open at a time; a method whose prefix opened nothing closes nothing.
    /// </summary>
    internal static class ExitRegistrySkip
    {
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);

        private const int Registry = 0x990c8, Roots = 0x78, Entities = 0xC8, SetSize = 0xB8, Bodies = 0x90;
        // Canon sites. The entities one is the look-up's first load, `mov rax,[rbx+0xd0]` (the vector's end): XmlPoolPatch rewrites the
        // search that follows it (0x407672 + 7: from the back, so a front-first clear walks the whole vector each time), never the load.
        private const int SiteEntities = 0x407672, SiteRoots = 0x407782;
        private const int EntitiesDone = 0x4C, RootsDone = 0x1D;            // past the erase, from the site: build 0x407DE2 -> 0x407E2E, 0x407EF2 -> 0x407F0F
        private static readonly byte[] NativeEntities = { 0x48, 0x8B, 0x83, 0xD0, 0x00, 0x00, 0x00 }, NativeRoots = { 0x48, 0x3B, 0xD0, 0x74, 0x18 };
        // What follows the entities site, up to its `je done` (+0x39, the same target either way): native's forward search or XmlPoolPatch's.
        private static readonly byte[] EntitiesNextForward = { 0x48, 0x8B, 0x8B, 0xC8, 0x00, 0x00, 0x00, 0x48, 0x3B, 0xC8, 0x74, 0x39 },
                                       EntitiesNextBack = { 0x48, 0x89, 0xC1, 0x48, 0x3B, 0x8B, 0xC8, 0x00, 0x00, 0x00, 0x74, 0x39 };

        // The cave: data first (the world registry, skipped / other counts for each site), then the two stubs.
        private const int DReg = 0, DSkipE = 8, DOtherE = 16, DSkipR = 24, DOtherR = 32, CodeE = 0x40, CodeR = 0x80;
        private static IntPtr _cave, _scene, _atEntities, _atRoots;
        private static bool _patched;
        private static string _window;   // the open window's name (one at a time: FinalizeMission and MapScreen.OnFinalize never nest)
        private static Func<object, object> _mapSceneOf;   // MapScreen -> its Scene (the member is found at start-up)

        /// <summary>MapScreen's Scene member: the MapScene property, else a _mapScene field, else the first instance field of type Scene
        /// (the 1.5.6 r-runs found no _mapScene field on MapScreen; the name lives elsewhere in SandBox.View).</summary>
        private static Func<object, object> MapSceneMember(Type mapScreen, out string how)
        {
            Type scene = typeof(TaleWorlds.Engine.Scene);
            var p = AccessTools.Property(mapScreen, "MapScene");
            if (p != null && scene.IsAssignableFrom(p.PropertyType) && p.GetGetMethod(true) != null)
            {
                how = "property MapScene";
                return o => p.GetValue(o, null);
            }
            var f = AccessTools.Field(mapScreen, "_mapScene");
            if (f == null || !scene.IsAssignableFrom(f.FieldType))
                f = AccessTools.GetDeclaredFields(mapScreen).Find(x => !x.IsStatic && scene.IsAssignableFrom(x.FieldType));
            if (f != null)
            {
                how = "field " + f.Name;
                return o => f.GetValue(o);
            }
            how = null;
            return null;
        }

        internal static void Patch(Harmony h)
        {
            try
            {
                h.Patch(AccessTools.Method(typeof(Mission), "FinalizeMission"),
                    prefix: new HarmonyMethod(typeof(ExitRegistrySkip), nameof(Prefix)), finalizer: new HarmonyMethod(typeof(ExitRegistrySkip), nameof(Finalizer)));
            }
            catch (Exception e) { GameplayHost.PatchFailures.Add("exit_registry_skip: " + e.Message); }
            try
            {
                // exit_map_registry_skip: the campaign map's scene, cleared inside MapScreen.OnFinalize (1.0-1.2 s, both routes out)
                Type mapScreen = AccessTools.TypeByName("SandBox.View.Map.MapScreen");
                string how = null;
                _mapSceneOf = mapScreen == null ? null : MapSceneMember(mapScreen, out how);
                if (_mapSceneOf == null) Log.Info("world exit: MapScreen has no Scene member, exit_map_registry_skip unavailable");
                else Log.Info($"world exit: MapScreen's scene read from its {how}");
                if (_mapSceneOf != null) h.Patch(AccessTools.Method(mapScreen, "OnFinalize"),
                    prefix: new HarmonyMethod(typeof(ExitRegistrySkip), nameof(MapPrefix)), finalizer: new HarmonyMethod(typeof(ExitRegistrySkip), nameof(MapFinalizer)));
            }
            catch (Exception e) { GameplayHost.PatchFailures.Add("exit_map_registry_skip: " + e.Message); }
        }

        private static long Count(IntPtr at)
        {
            long b = Marshal.ReadInt64(at), e = Marshal.ReadInt64(at + 8), c = Marshal.ReadInt64(at + 16);
            return b != 0 && b <= e && e <= c && (e - b) % 8 == 0 ? (e - b) / 8 : -1;
        }

        private static string Sizes(IntPtr scene) =>
            $"roots {Count(scene + Registry + Roots)}, entities {Count(scene + Registry + Entities)}, set {Marshal.ReadInt64(scene + Registry + SetSize)}, physics objects {Count(scene + Bodies)}";

        private static bool Same(IntPtr at, byte[] want)
        {
            for (int i = 0; i < want.Length; i++) if (Marshal.ReadByte(at + i) != want[i]) return false;
            return true;
        }

        private static string Hex(IntPtr at, int n)
        {
            var b = new byte[n];
            Marshal.Copy(at, b, 0, n);
            return BitConverter.ToString(b).Replace("-", "");
        }

        private static void Write(IntPtr at, byte[] bytes)
        {
            VirtualProtect(at, (UIntPtr)bytes.Length, 0x40, out uint old);
            Marshal.Copy(bytes, 0, at, bytes.Length);
            VirtualProtect(at, (UIntPtr)bytes.Length, old, out _);
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)bytes.Length);
        }

        private static byte[] Rel32(long next, long to)
        {
            long d = to - next;
            if (d < int.MinValue || d > int.MaxValue) throw new InvalidOperationException("the cave is out of reach");
            return BitConverter.GetBytes((int)d);
        }

        /// <summary>
        /// One stub: cmp reg,[world]; jne other; <paramref name="skipSet"/>; inc [skip]; jmp done;
        /// other: inc [other]; <paramref name="native"/> (the site's own instruction(s)); [je done if <paramref name="thenJe"/>]; jmp back.
        /// <paramref name="skipSet"/> leaves the registers as native's "not found" does on its way to done. No other register is written.
        /// <paramref name="modRm"/> is the ModRM byte of `cmp reg, [rip+d]` (0x1D rbx, 0x2D rbp).
        /// </summary>
        private static byte[] Stub(long at, byte modRm, byte[] skipSet, byte[] native, bool thenJe, long done, long back, long reg, long skip, long other)
        {
            var c = new List<byte>();
            void Rip(long target) { long next = at + c.Count + 4; c.AddRange(Rel32(next, target)); }
            c.AddRange(new byte[] { 0x48, 0x3B, modRm }); Rip(reg);              // cmp reg, [rip+world]
            c.AddRange(new byte[] { 0x75, (byte)(skipSet.Length + 12) });        // jne other
            c.AddRange(skipSet);                                                 // the not-found registers
            c.AddRange(new byte[] { 0x48, 0xFF, 0x05 }); Rip(skip);              // inc qword [rip+skip]
            c.Add(0xE9); Rip(done);                                              // jmp done
            c.AddRange(new byte[] { 0x48, 0xFF, 0x05 }); Rip(other);             // other: inc [rip+other]
            c.AddRange(native);                                                  // the site's own code
            if (thenJe) { c.AddRange(new byte[] { 0x0F, 0x84 }); Rip(done); }    // je done
            c.Add(0xE9); Rip(back);                                              // jmp back into the loop
            return c.ToArray();
        }

        private static bool Arm(IntPtr scene, out string why)
        {
            why = null;
            if (_cave == IntPtr.Zero)
            {
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                _cave = image == IntPtr.Zero ? IntPtr.Zero : OcclusionLeakPatch.AllocNear(image, 0x100);
                if (_cave == IntPtr.Zero) { why = "no memory for the stubs"; return false; }
            }
            long cave = _cave.ToInt64(), e = _atEntities.ToInt64(), r = _atRoots.ToInt64();
            Marshal.WriteInt64(_cave + DReg, scene.ToInt64() + Registry);
            foreach (int d in new[] { DSkipE, DOtherE, DSkipR, DOtherR }) Marshal.WriteInt64(_cave + d, 0);
            // Entities (rbx = registry): skipped -> rax = rcx = end, as native's forward search leaves them at done; other -> the load, then
            // back to the search at site+7 (native's or XmlPoolPatch's, untouched).
            byte[] se = Stub(cave + CodeE, 0x1D, new byte[] { 0x48, 0x8B, 0x83, 0xD0, 0x00, 0x00, 0x00, 0x48, 0x89, 0xC1 }, NativeEntities, false,
                             e + EntitiesDone, e + 7, cave + DReg, cave + DSkipE, cave + DOtherE);
            // Roots (rbp = registry): skipped -> rdx = rax (end), as native's not-found; other -> the site's cmp, je done, else the loop at site+5.
            byte[] sr = Stub(cave + CodeR, 0x2D, new byte[] { 0x48, 0x89, 0xC2 }, new byte[] { 0x48, 0x3B, 0xD0 }, true,
                             r + RootsDone, r + 5, cave + DReg, cave + DSkipR, cave + DOtherR);
            if (se.Length > CodeR - CodeE || sr.Length > 0x100 - CodeR) { why = "stubs too long"; return false; }
            Marshal.Copy(se, 0, _cave + CodeE, se.Length);
            Marshal.Copy(sr, 0, _cave + CodeR, sr.Length);
            FlushInstructionCache(GetCurrentProcess(), _cave, (UIntPtr)0x100);
            var je = new List<byte> { 0xE9 }; je.AddRange(Rel32(e + 5, cave + CodeE)); je.AddRange(new byte[] { 0x90, 0x90 });   // 7 bytes over the 7-byte load
            var jr = new List<byte> { 0xE9 }; jr.AddRange(Rel32(r + 5, cave + CodeR));
            Write(_atEntities, je.ToArray());
            Write(_atRoots, jr.ToArray());
            return true;
        }

        private static void Prefix(Mission __instance)
        {
            if (_window != null || !WorldExit.EndingToMenu || __instance?.Scene == null) return;
            Open("FinalizeMission", "entity registry", new IntPtr((long)__instance.Scene.Pointer.ToUInt64()), "exit_registry_skip", BattleSettings.ExitRegistrySkip);
        }

        private static Exception Finalizer(Exception __exception)
        {
            Close("FinalizeMission", "entity registry");
            return __exception;
        }

        /// <summary>The campaign map's scene, on either route out (to the menu, or to the desktop), once the world is leaving.</summary>
        private static void MapPrefix(object __instance)
        {
            try
            {
                if (_window != null || !WorldExit.Leaving || __instance == null) return;
                if (!(_mapSceneOf(__instance) is TaleWorlds.Engine.Scene map) || map.Pointer == UIntPtr.Zero)
                {
                    Log.Info("world exit: map scene registry not read: MapScreen has no scene");
                    return;
                }
                Open("MapScreen.OnFinalize", "map scene registry", new IntPtr((long)map.Pointer.ToUInt64()), "exit_map_registry_skip", BattleSettings.ExitMapRegistrySkip);
            }
            catch (Exception e) { Log.Info($"world exit: map scene registry not read: {e.Message}"); }
        }

        private static Exception MapFinalizer(Exception __exception)
        {
            Close("MapScreen.OnFinalize", "map scene registry");
            return __exception;
        }

        /// <summary>quit_registry_skip: a quit with the world up leaves the world's scene to the engine's shutdown, which clears it after the
        /// last managed code (Module.FinalizeModule's end). Armed here for the world's scene and never closed: the process is ending, nothing
        /// managed runs again, so the counts cannot be logged -- the proof is the quit's length and a clean exit. Other scenes cleared at the
        /// process end still run native (the stub's scene check).</summary>
        internal static void ArmForProcessEnd(IntPtr worldScene)
        {
            if (_window != null) { Log.Info($"world exit: world scene registry at the quit: {_window} still open, left native"); return; }
            Open("the process end", "world scene registry at the quit", worldScene, "quit_registry_skip", BattleSettings.QuitRegistrySkip);
        }

        /// <summary>Reads the scene's registry, checks the code, and arms the stubs for this scene when <paramref name="on"/>.</summary>
        private static void Open(string window, string what, IntPtr scene, string setting, bool on)
        {
            _scene = IntPtr.Zero;
            _patched = false;
            try
            {
                _scene = scene;
                _window = window;
                bool sane = Count(scene + Registry + Roots) >= 0 && Count(scene + Registry + Entities) >= 0;
                string code = "not this build", search = "";
                if (EngineMap.All(out _, SiteEntities, SiteRoots))
                {
                    _atEntities = EngineMap.Must(SiteEntities);
                    _atRoots = EngineMap.Must(SiteRoots);
                    bool fwd = Same(_atEntities + 7, EntitiesNextForward), back = Same(_atEntities + 7, EntitiesNextBack);
                    bool ok = Same(_atEntities, NativeEntities) && Same(_atRoots, NativeRoots) && (fwd || back);
                    code = ok ? "as expected" : "differs";
                    if (ok) search = back ? " (entities searched from the back: XmlPoolPatch)" : " (entities searched from the front: native)";
                    else search = $" (entities site {Hex(_atEntities, 19)}, roots site {Hex(_atRoots, 5)})";
                }
                string state = sane ? "native" : "native (not a registry here)";
                if (on && sane && code == "as expected")
                {
                    if (Arm(scene, out string why)) { _patched = true; state = $"look-ups skipped for this scene's registry during {window}"; }
                    else state = "native: " + why;
                }
                Log.Info($"world exit: {what} before the clear: {Sizes(scene)}; look-up code {code}{search}; {setting} {on}: {state}");
            }
            catch (Exception e) { Log.Info($"world exit: {what} not read: {e.Message}"); }
        }

        /// <summary>Puts the code back (always, also on a throw), empties what the skip left and logs the counts.</summary>
        private static void Close(string window, string what)
        {
            if (_window != window) return;   // this method's prefix opened nothing (or another window is open)
            try
            {
                if (_patched)
                {
                    Write(_atEntities, NativeEntities);
                    Write(_atRoots, NativeRoots);
                    _patched = false;
                    long R(int d) => Marshal.ReadInt64(_cave + d);
                    string before = Sizes(_scene);
                    foreach (int v in new[] { Roots, Entities })
                    {
                        IntPtr at = _scene + Registry + v;
                        if (Count(at) > 0) Marshal.WriteInt64(at + 8, Marshal.ReadInt64(at));
                    }
                    Log.Info($"world exit: {what} after the clear: {before} left by the skip, set empty; code put back; " +
                             $"look-ups skipped {R(DSkipE)} / {R(DSkipR)} (entities / roots), other scenes' removals in the window {R(DOtherE)} / {R(DOtherR)} (ran native)");
                }
                else if (_scene != IntPtr.Zero) Log.Info($"world exit: {what} after the clear: {Sizes(_scene)}");
            }
            catch (Exception e) { Log.Info($"world exit: {what} after the clear not read: {e.Message}"); }
            _scene = IntPtr.Zero;
            _window = null;
        }
    }
}
