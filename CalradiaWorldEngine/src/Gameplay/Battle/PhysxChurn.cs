using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// Who adds, removes and moves PhysX actors in a fight, and from where (test word "physxchurn"; G3's big-battle lane,
    /// 2026-11-08). The 2x100 walk (run 20261108_192950) put the serial PhysX phase in ABP's static box manager:
    /// BoxManager::prepareData for mSBM (PhysX_64 0x168010/0x168070, the merge over every static box, and 0x168B60, the
    /// removals-only purge) runs every frame. So static boxes are added, removed or moved every frame. This names the callers.
    /// <list type="bullet">
    /// <item>Slots of PhysX_64.dll 4.1.2 (stamp 0x68710503) vtables in .rdata point at a small cave each:
    /// - NpScene (0x175F00): addActor +0x50, addActors (pruning structure +0x58, array +0x60), removeActor +0x68, removeActors
    ///   +0x70, addAggregate +0x78, removeAggregate +0x80;
    /// - NpRigidStatic (0x174EC8): setGlobalPose +0x98 (slot 19), attachShape +0xA0, detachShape +0xA8;
    /// - NpRigidDynamic (0x174868): setGlobalPose +0x98.
    /// Each slot must hold its known function first.</item>
    /// <item>The cave appends one 128-byte record to a ring (lock xadd): the return address (the engine's call site), rcx, rdx,
    /// r8, the hook id, the PhysX concrete type of the actor (PxBase+8), for setGlobalPose the new pose, and a done mark last.
    /// Then it jumps to the original. It uses only rax, r10, r11 and xmm4/xmm5 (volatile, not argument registers) and never
    /// moves rsp, so it needs no unwind data.</item>
    /// <item>The main thread drains the ring each frame. Every 10 s one block per hook: calls a frame, by scene (the stepped world
    /// scene+0x588, the variable-rate world +0x590, other) and actor type, the top engine call sites, and for setGlobalPose how
    /// many set the pose the actor already had (an exact no-op as far as the pose goes).</item>
    /// </list>
    /// Diagnostics only: the hooked functions run unchanged. Removed at the end of the fight.
    /// </summary>
    internal static class PhysxChurn
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetSceneFn(IntPtr actor);

        private const uint PhysxStamp = 0x68710503, PhysxSizeOfImage = 0x1BB000;
        private const int SceneVt = 0x175F00, StaticVt = 0x174EC8, DynamicVt = 0x174868;
        private const int Entries = 32768, EntryBytes = 128;   // 4 MB ring
        private enum Arg { Actor, Array, Other, Pose, Shape }

        private static readonly (int Slot, int Fn, string Name, Arg Arg)[] Hooks =
        {
            (SceneVt + 0x50, 0x38820, "scene addActor", Arg.Actor),
            (SceneVt + 0x58, 0x38B30, "scene addActors(pruning structure)", Arg.Other),   // (MSVC puts overloads in reverse order;
            (SceneVt + 0x60, 0x38B80, "scene addActors", Arg.Array),                      //  +0x58 holds the pruning-structure error string)
            (SceneVt + 0x68, 0x3DC20, "scene removeActor", Arg.Actor),
            (SceneVt + 0x70, 0x3DEE0, "scene removeActors", Arg.Array),
            (SceneVt + 0x78, 0x39120, "scene addAggregate", Arg.Other),
            (SceneVt + 0x80, 0x3E420, "scene removeAggregate", Arg.Other),
            (StaticVt + 0x98, 0x34040, "static setGlobalPose", Arg.Pose),
            (StaticVt + 0xA0, 0x14C70, "static attachShape", Arg.Shape),
            (StaticVt + 0xA8, 0x151B0, "static detachShape", Arg.Shape),
            (DynamicVt + 0x98, 0x327B0, "dynamic setGlobalPose", Arg.Pose),
        };

        private static IntPtr _px, _cave, _ring, _index;
        private static readonly List<(IntPtr Slot, long Original)> _installed = new List<(IntPtr, long)>();
        private static long _read;
        private static int _torn, _lost, _frames;
        private static uint _mainTid;
        private static readonly int[] _offMain = new int[Hooks.Length];
        [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
        private static List<(ulong B, ulong E, string Name)> _modules;
        private static GetSceneFn _getScene;

        // per window
        private static readonly int[] _count = new int[Hooks.Length];
        private static readonly Dictionary<(int Hook, string Scene, int Type), int> _byScene = new Dictionary<(int, string, int), int>();
        private static readonly Dictionary<(int Hook, ulong Caller), int> _byCaller = new Dictionary<(int, ulong), int>();
        private static readonly int[] _samePose = new int[Hooks.Length];
        private static readonly Dictionary<long, (long A, long B, long C, int D)> _lastPose = new Dictionary<long, (long, long, long, int)>();
        private static readonly Dictionary<long, string> _sceneOf = new Dictionary<long, string>();
        // where the stepped world's static adds (hook 0) and static pose sets (hook 7) are: distance bins from the player, 25 m cells
        private static readonly float[] DistEdges = { 50f, 250f, 1000f, 4000f, float.MaxValue };
        private static readonly string[] DistNames = { "<50 m", "50-250 m", "250 m-1 km", "1-4 km", "beyond 4 km" };
        private static readonly Dictionary<int, int[]> _dist = new Dictionary<int, int[]>();
        private static readonly Dictionary<(int Hook, int Cx, int Cy), int> _cells = new Dictionary<(int, int, int), int>();
        private static readonly Dictionary<(int Hook, string Scene), int> _sameByScene = new Dictionary<(int, string), int>();
        private static readonly Dictionary<(int Hook, string Scene), int> _posesByScene = new Dictionary<(int, string), int>();
        private static int _deferredAt, _floraAt;
        private static float _atX, _atY;
        private static GetPoseFn _getPose;
        private static IntPtr _poseBuf;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetPoseFn(IntPtr actor, IntPtr result);

        public static bool Active => _installed.Count > 0;
        // per frame (one Drain): the stepped world's records drained, about the previous frame's PhysX calls (S2's p95 split)
        private static int _fAdds, _fRemoves, _fPoses, _fDynAdds, _fDynRemoves;
        private static readonly Dictionary<ulong, int> _fAddCallers = new Dictionary<ulong, int>();
        public static int LastFrameSteppedStaticAdds { get; private set; }
        public static int LastFrameSteppedStaticRemoves { get; private set; }
        public static int LastFrameSteppedStaticPoses { get; private set; }
        public static int LastFrameDynamicAdds { get; private set; }
        public static int LastFrameDynamicRemoves { get; private set; }
        /// <summary>The engine call site with the most stepped-world static adds in the last Drain ("" when none).</summary>
        public static string LastFrameTopAddCaller { get; private set; } = "";
        /// <summary>The last window's busiest 25 m cells of stepped-world static pose sets (centres), for StaticMovers.</summary>
        public static List<(float X, float Y)> LastPoseCells { get; private set; } = new List<(float, float)>();

        /// <summary>Installs the hooks (once a fight); a line saying what was done.</summary>
        public static string Install()
        {
            if (Active) return "physxchurn: already on";
            try
            {
                _px = GetModuleHandle("PhysX_64.dll");
                if (_px == IntPtr.Zero) return "physxchurn: PhysX_64.dll not loaded";
                int pe = Marshal.ReadInt32(_px + 0x3C);
                uint stamp = (uint)Marshal.ReadInt32(_px + pe + 8), size = (uint)Marshal.ReadInt32(_px + pe + 0x50);
                if (stamp != PhysxStamp || size != PhysxSizeOfImage) return $"physxchurn: PhysX_64.dll stamp {stamp:x8} / {size:x}, not the build read";
                foreach (var h in Hooks)
                {
                    long held = Marshal.ReadInt64(_px + h.Slot);
                    // (the static setGlobalPose slot may hold the pose cave -- physx_park_movers / physx_static_pose_skip: the
                    // tracer's cave goes in front of it and jumps on to it, so the poses are traced as the engine calls them)
                    bool chained = h.Slot == StaticVt + 0x98 && held == PhysxPoseSkip.CaveEntry && held != 0;
                    if (held != _px.ToInt64() + h.Fn && !chained) return $"physxchurn: {h.Name} slot does not hold its function";
                }
                _cave = VirtualAlloc(IntPtr.Zero, (UIntPtr)0x1000, 0x3000, 0x40);
                _ring = VirtualAlloc(IntPtr.Zero, (UIntPtr)(Entries * EntryBytes + 0x1000), 0x3000, 0x04);
                if (_cave == IntPtr.Zero || _ring == IntPtr.Zero) return "physxchurn: no memory";
                _index = _ring + Entries * EntryBytes;
                Marshal.WriteInt32(_index, 0);
                _read = 0;
                for (int k = 0; k < Hooks.Length; k++)
                {
                    long code = _cave.ToInt64() + k * 0x100, orig = code + 0xF0;
                    Marshal.WriteInt64(new IntPtr(orig), Marshal.ReadInt64(_px + Hooks[k].Slot));
                    byte[] c = Cave(k, Hooks[k].Arg, code, orig);
                    if (c.Length > 0xF0) return "physxchurn: cave too long";
                    Marshal.Copy(c, 0, new IntPtr(code), c.Length);
                }
                _getScene = (GetSceneFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(_px + StaticVt + 0x30), typeof(GetSceneFn));
                _getPose = (GetPoseFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(_px + StaticVt + 0x90), typeof(GetPoseFn));   // getGlobalPose (slot 18)
                _poseBuf = Marshal.AllocHGlobal(32);
                _modules = new List<(ulong, ulong, string)>();
                foreach (ProcessModule m in Process.GetCurrentProcess().Modules)
                {
                    ulong b = (ulong)m.BaseAddress.ToInt64();
                    _modules.Add((b, b + (ulong)m.ModuleMemorySize, m.ModuleName.Replace(".dll", "")));
                }
                for (int k = 0; k < Hooks.Length; k++)
                {
                    IntPtr slot = _px + Hooks[k].Slot;
                    long old = Marshal.ReadInt64(slot);
                    Swap(slot, _cave.ToInt64() + k * 0x100);
                    _installed.Add((slot, old));
                }
                Clear();
                _deferredAt = NativeSettlementLoader.DeferredBodyEntities;
                _mainTid = GetCurrentThreadId();   // (Install runs on the main thread, from the battle frames)
                _floraAt = NativeSettlementLoader.FloraBodiesMade;
                return $"physxchurn: {Hooks.Length} PhysX vtable slots hooked (scene add/remove, static pose and shapes, dynamic pose)";
            }
            catch (Exception e) { return $"physxchurn: failed: {e.GetType().Name}: {e.Message}"; }
        }

        public static void Remove()
        {
            foreach (var s in _installed) Swap(s.Slot, s.Original);
            _installed.Clear();
            // (the caves and the ring stay: a thread may still be inside a cave)
        }

        /// <summary>Reads the ring up to the last finished record (main thread, once a frame).</summary>
        public static void Drain(Mission m)
        {
            if (!Active) return;
            _frames++;
            _fAdds = _fRemoves = _fPoses = _fDynAdds = _fDynRemoves = 0;
            _fAddCallers.Clear();
            try { DrainRing(m); }
            finally
            {
                LastFrameSteppedStaticAdds = _fAdds; LastFrameSteppedStaticRemoves = _fRemoves; LastFrameSteppedStaticPoses = _fPoses;
                LastFrameDynamicAdds = _fDynAdds; LastFrameDynamicRemoves = _fDynRemoves;
                LastFrameTopAddCaller = _fAddCallers.Count == 0 ? "" : Where(_fAddCallers.OrderByDescending(x => x.Value).First().Key);
            }
        }

        private static void DrainRing(Mission m)
        {
            long idx = (uint)Marshal.ReadInt32(_index);
            if (idx < _read) idx += 1L << 32;
            if (idx - _read > Entries) { _lost += (int)(idx - _read - Entries); _read = idx - Entries; }
            IntPtr main = SceneOf(m, 0x588), variable = SceneOf(m, 0x590);
            if (m?.MainAgent != null) { _atX = m.MainAgent.Position.x; _atY = m.MainAgent.Position.y; }
            for (; _read < idx; _read++)
            {
                IntPtr e = _ring + (int)(_read % Entries) * EntryBytes;
                if (Marshal.ReadInt32(e + 40) != 1)
                {
                    if (idx - _read < 256) break;   // still being written: next frame
                    _torn++;
                    continue;
                }
                Marshal.WriteInt32(e + 40, 0);
                int k = Marshal.ReadInt32(e + 32);
                if (k < 0 || k >= Hooks.Length) { _torn++; continue; }
                _count[k]++;
                ulong caller = (ulong)Marshal.ReadInt64(e);
                Bump(_byCaller, (k, caller));
                if ((uint)Marshal.ReadInt32(e + 44) != _mainTid) _offMain[k]++;
                long rcx = Marshal.ReadInt64(e + 8);
                int type = Marshal.ReadInt32(e + 36);
                Arg arg = Hooks[k].Arg;
                string scene;
                if (k <= 6) scene = rcx == main.ToInt64() ? "stepped world" : rcx == variable.ToInt64() ? "variable-rate world" : "other scene";
                else scene = ActorScene(rcx, main, variable, k == 10 ? DynamicVt : StaticVt);
                Bump(_byScene, (k, scene, arg == Arg.Array ? -(int)Marshal.ReadInt64(e + 24) : type));
                if (scene == "stepped world")
                {
                    if (k == 0 && type == 6) { _fAdds++; Bump(_fAddCallers, caller); }
                    else if (k == 3 && type == 6) _fRemoves++;
                    else if (k == 7) _fPoses++;
                    else if (k == 0 && type == 5) _fDynAdds++;
                    else if (k == 3 && type == 5) _fDynRemoves++;
                }
                if (arg == Arg.Pose)
                {
                    var pose = (Marshal.ReadInt64(e + 48), Marshal.ReadInt64(e + 56), Marshal.ReadInt64(e + 64), Marshal.ReadInt32(e + 72));
                    Bump(_posesByScene, (k, scene));
                    if (_lastPose.TryGetValue(rcx, out var last) && last.Equals(pose)) { _samePose[k]++; Bump(_sameByScene, (k, scene)); }
                    _lastPose[rcx] = pose;
                }
                // where: the stepped world's static adds (the actor's pose, read now) and its static pose sets (the new pose)
                if (scene == "stepped world" && ((k == 0 && type == 6) || k == 7))
                {
                    float x, y;
                    bool ok;
                    if (k == 7) { x = Single(e + 64); y = Single(e + 68); ok = true; }   // PxTransform: q (16 bytes), then p
                    else ok = ActorXY(Marshal.ReadInt64(e + 16), out x, out y);
                    if (ok && !float.IsNaN(x) && !float.IsNaN(y))
                    {
                        float d = (float)Math.Sqrt((x - _atX) * (x - _atX) + (y - _atY) * (y - _atY));
                        if (!_dist.TryGetValue(k, out int[] bins)) _dist[k] = bins = new int[DistEdges.Length];
                        int b = 0;
                        while (b < DistEdges.Length - 1 && d >= DistEdges[b]) b++;
                        bins[b]++;
                        Bump(_cells, (k, (int)Math.Floor(x / 25f), (int)Math.Floor(y / 25f)));
                    }
                }
            }
        }

        private static float Single(IntPtr p) => BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(p)), 0);

        /// <summary>A live static actor's position (its vtable still NpRigidStatic's).</summary>
        private static bool ActorXY(long actor, out float x, out float y)
        {
            x = y = float.NaN;
            IntPtr a = new IntPtr(actor);
            if (!PhysxStats.Readable(a, 16) || Marshal.ReadInt64(a) != _px.ToInt64() + StaticVt) return false;
            _getPose(a, _poseBuf);
            x = Single(_poseBuf + 16); y = Single(_poseBuf + 20);
            return true;
        }

        /// <summary>The window's report (and starts the next window).</summary>
        public static IEnumerable<string> Report()
        {
            var lines = new List<string>();
            int f = Math.Max(1, _frames);
            lines.Add($"physxchurn: {_frames} frames; records lost {_lost}, torn {_torn}");
            for (int k = 0; k < Hooks.Length; k++)
            {
                if (_count[k] == 0) continue;
                var scenes = _byScene.Where(x => x.Key.Hook == k).OrderByDescending(x => x.Value).Take(6)
                    .Select(x => $"{x.Key.Scene} {TypeName(x.Key.Type, Hooks[k].Arg)} {x.Value / (double)f:F1}");
                var callers = _byCaller.Where(x => x.Key.Hook == k).OrderByDescending(x => x.Value).Take(6)
                    .Select(x => $"{Where(x.Key.Caller)} {x.Value / (double)f:F1}");
                string same = Hooks[k].Arg == Arg.Pose ? $"; the pose it already had: {100.0 * _samePose[k] / _count[k]:F0}%" : "";
                lines.Add($"  {Hooks[k].Name}: {_count[k] / (double)f:F1} a frame{same}; by scene/type a frame: {string.Join(", ", scenes)}");
                lines.Add($"    called from (a frame): {string.Join("; ", callers)}; off the main thread {100.0 * _offMain[k] / _count[k]:F0}%");
                if (Hooks[k].Arg == Arg.Pose)
                {
                    var bySc = _posesByScene.Where(x => x.Key.Hook == k).OrderByDescending(x => x.Value)
                        .Select(x => $"{x.Key.Scene} {100.0 * (_sameByScene.TryGetValue(x.Key, out int s) ? s : 0) / x.Value:F0}% of {x.Value / (double)f:F1}");
                    lines.Add($"    the pose it already had, by scene: {string.Join(", ", bySc)}");
                }
                if (_dist.TryGetValue(k, out int[] bins))
                {
                    string what = k == 0 ? "stepped-world static adds" : "stepped-world static pose sets";
                    var cells = _cells.Where(x => x.Key.Hook == k).OrderByDescending(x => x.Value).Take(8)
                        .Select(x => $"({x.Key.Cx * 25 + 12},{x.Key.Cy * 25 + 12}) {x.Value / (double)f:F2}");
                    lines.Add($"    {what} from the player ({_atX:F0},{_atY:F0}), a frame: " +
                              string.Join(", ", Enumerable.Range(0, bins.Length).Where(b => bins[b] > 0).Select(b => $"{DistNames[b]} {bins[b] / (double)f:F2}")) +
                              $"; busiest 25 m cells: {string.Join("; ", cells)}");
                }
            }
            LastPoseCells = _cells.Where(x => x.Key.Hook == 7).OrderByDescending(x => x.Value).Take(10)
                .Select(x => (x.Key.Cx * 25f + 12.5f, x.Key.Cy * 25f + 12.5f)).ToList();
            int deferred = NativeSettlementLoader.DeferredBodyEntities, flora = NativeSettlementLoader.FloraBodiesMade;
            lines.Add($"  our body makers in this window: settlement deferred-body entities {deferred - _deferredAt} ({(deferred - _deferredAt) / (double)f:F2} a frame), " +
                      $"flora trunk/rock bodies {flora - _floraAt} ({(flora - _floraAt) / (double)f:F2} a frame)");
            _deferredAt = deferred; _floraAt = flora;
            Clear();
            return lines;
        }

        private static void Clear()
        {
            Array.Clear(_count, 0, _count.Length);
            Array.Clear(_samePose, 0, _samePose.Length);
            Array.Clear(_offMain, 0, _offMain.Length);
            _byScene.Clear(); _byCaller.Clear();
            _dist.Clear(); _cells.Clear(); _sameByScene.Clear(); _posesByScene.Clear();
            _frames = 0; _torn = 0; _lost = 0;
            if (_lastPose.Count > 200000) _lastPose.Clear();
            if (_sceneOf.Count > 200000) _sceneOf.Clear();
        }

        private static void Bump<T>(Dictionary<T, int> d, T k) => d[k] = (d.TryGetValue(k, out int c) ? c : 0) + 1;

        private static string TypeName(int t, Arg a)
        {
            if (a == Arg.Array) return $"(arrays of {-t})";
            if (a == Arg.Other) return "";
            return t == 5 ? "dynamic" : t == 6 ? "static" : t == 10 ? "aggregate" : $"type {t}";
        }

        private static IntPtr SceneOf(Mission m, int worldOffset)
        {
            try
            {
                if (m?.Scene == null) return IntPtr.Zero;
                IntPtr scene = new IntPtr((long)m.Scene.Pointer.ToUInt64());
                if (!PhysxStats.Readable(scene + worldOffset, 8)) return IntPtr.Zero;
                IntPtr world = Marshal.ReadIntPtr(scene + worldOffset);
                if (!PhysxStats.Readable(world + 0x190, 8)) return IntPtr.Zero;
                return Marshal.ReadIntPtr(world + 0x190);
            }
            catch { return IntPtr.Zero; }
        }

        /// <summary>The scene of a live actor (its vtable still the expected one), cached by pointer.</summary>
        private static string ActorScene(long actor, IntPtr main, IntPtr variable, int vt)
        {
            if (_sceneOf.TryGetValue(actor, out string s)) return s;
            s = "gone";
            IntPtr a = new IntPtr(actor);
            if (PhysxStats.Readable(a, 16) && Marshal.ReadInt64(a) == _px.ToInt64() + vt)
            {
                IntPtr sc = _getScene(a);
                s = sc == IntPtr.Zero ? "no scene" : sc == main ? "stepped world" : sc == variable ? "variable-rate world" : "other scene";
            }
            _sceneOf[actor] = s;
            return s;
        }

        private static string Where(ulong pc)
        {
            foreach ((ulong b, ulong e, string name) in _modules) if (pc >= b && pc < e) return $"{name}+0x{pc - b:X}";
            return $"0x{pc:X}";
        }

        private static void Swap(IntPtr slot, long value)
        {
            VirtualProtect(slot, (UIntPtr)8, 0x04, out uint old);
            Marshal.WriteInt64(slot, value);
            VirtualProtect(slot, (UIntPtr)8, old, out _);
        }

        /// <summary>One hook's cave at <paramref name="at"/>; the original function's pointer is at <paramref name="orig"/>.</summary>
        private static byte[] Cave(int k, Arg arg, long at, long orig)
        {
            var c = new List<byte>();
            void B(params byte[] b) => c.AddRange(b);
            void Q(long v) => c.AddRange(BitConverter.GetBytes(v));
            void D(int v) => c.AddRange(BitConverter.GetBytes(v));
            B(0x49, 0xBB); Q(_index.ToInt64());              // mov r11, index
            B(0x41, 0xBA); D(1);                              // mov r10d, 1
            B(0xF0, 0x45, 0x0F, 0xC1, 0x13);                  // lock xadd [r11], r10d
            B(0x41, 0x81, 0xE2); D(Entries - 1);              // and r10d, mask
            B(0x49, 0xC1, 0xE2, 0x07);                        // shl r10, 7 (128-byte records)
            B(0x49, 0xBB); Q(_ring.ToInt64());               // mov r11, ring
            B(0x4D, 0x01, 0xD3);                              // add r11, r10
            B(0x48, 0x8B, 0x04, 0x24);                        // mov rax, [rsp]  (the return address)
            B(0x49, 0x89, 0x03);                              // mov [r11], rax
            B(0x49, 0x89, 0x4B, 0x08);                        // mov [r11+8], rcx
            B(0x49, 0x89, 0x53, 0x10);                        // mov [r11+16], rdx
            B(0x4D, 0x89, 0x43, 0x18);                        // mov [r11+24], r8
            B(0x41, 0xC7, 0x43, 0x20); D(k);                  // mov dword [r11+32], k
            B(0x41, 0xC7, 0x43, 0x24); D(-1);                 // mov dword [r11+36], -1 (type unknown)
            B(0x65, 0x8B, 0x04, 0x25, 0x48, 0x00, 0x00, 0x00);   // mov eax, gs:[0x48]  (the calling thread id, from the TEB)
            B(0x41, 0x89, 0x43, 0x2C);                        // mov [r11+44], eax
            if (arg == Arg.Actor)
            {
                B(0x48, 0x85, 0xD2);                          // test rdx, rdx
                B(0x74, 0x08);                                // jz +8
                B(0x0F, 0xB7, 0x42, 0x08);                    // movzx eax, word [rdx+8]
                B(0x41, 0x89, 0x43, 0x24);                    // mov [r11+36], eax
            }
            if (arg == Arg.Pose || arg == Arg.Shape)
            {
                B(0x0F, 0xB7, 0x41, 0x08);                    // movzx eax, word [rcx+8]  (this)
                B(0x41, 0x89, 0x43, 0x24);                    // mov [r11+36], eax
            }
            if (arg == Arg.Pose)
            {
                B(0x0F, 0x10, 0x22);                          // movups xmm4, [rdx]       (q.x q.y q.z q.w)
                B(0x41, 0x0F, 0x11, 0x63, 0x30);              // movups [r11+48], xmm4
                B(0x0F, 0x10, 0x6A, 0x0C);                    // movups xmm5, [rdx+12]    (q.w p.x p.y p.z)
                B(0x41, 0x0F, 0x11, 0x6B, 0x3C);              // movups [r11+60], xmm5
            }
            B(0x41, 0xC7, 0x43, 0x28); D(1);                  // mov dword [r11+40], 1  (done)
            B(0xFF, 0x25); D(checked((int)(orig - (at + c.Count + 4))));   // jmp [rip+orig]
            return c.ToArray();
        }
    }
}
