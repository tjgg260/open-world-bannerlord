using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// TEST ONLY, phase 0 of "park the far statics" (battle_settings diag_park_far_statics=1; G3's big-battle lane, 2026-11-09):
    /// prices the lever before it is built. The stepped PhysX world holds ~630k static actors (1.1 M shapes, 94 % over 4 km from
    /// the fight: the engine's flora trees), and every frame that adds or moves one makes ABP merge all of them on one thread.
    /// <list type="bullet">
    /// <item>At the measured fight's start: every stepped-world static whose world bounds (getWorldBounds, slot 9) are farther
    /// than R (diag_park_far_statics_m, 300) from every reach point -- agents, missiles in flight, siege weapons, PhysX dynamics
    /// and kinematics -- is parked: setActorFlag(eDISABLE_SIMULATION, true) (NpRigidStatic slot 10), 20k a frame, timed. It stays
    /// in the scene for queries (arrows' rays, the agents' worlds are separate and untouched).</item>
    /// <item>Every 0.5 s anything parked whose cell comes within R of a reach point is unparked at once (a 100 m grid).</item>
    /// <item>At the window's end: how many parked actors had their flag changed by someone else, then everything is unparked.</item>
    /// </list>
    /// Actors already simulation-disabled (the parked movers) are never touched. Not a lever: no ownership guards (an engine
    /// release of a parked actor would leave a dangling pointer), which phase 1 adds.
    /// </summary>
    internal static class FarStatics
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint GetActorsFn(IntPtr self, IntPtr flags, IntPtr buffer, uint size, uint start);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetBoundsFn(IntPtr actor, IntPtr result, float inflation);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SetFlagFn(IntPtr actor, int flag, [MarshalAs(UnmanagedType.U1)] bool value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetFlagsFn(IntPtr actor, IntPtr result);

        private const int StaticVt = 0x174EC8, NpSceneVt = 0x175F00, DisableSimulation = 8, Batch = 20000;
        private const float Cell = 100f;

        private static IntPtr _px, _scene, _buf;
        private static GetBoundsFn _bounds;
        private static SetFlagFn _setFlag;
        private static GetFlagsFn _getFlags;
        private static readonly List<long> _todo = new List<long>();
        private static readonly Dictionary<long, (Vec3 Lo, Vec3 Hi)> _parked = new Dictionary<long, (Vec3, Vec3)>();
        private static readonly Dictionary<(int, int), List<long>> _grid = new Dictionary<(int, int), List<long>>();
        private static int _statics, _already, _near, _unparked, _parkFrames;
        private static double _parkMs, _parkWorst, _censusMs;
        private static float _checkT, _r, _since;
        // the coordinator's asks: one re-park of ~20k actors mid-window, timed (unpark, then re-park the next frame); memory
        private static List<long> _churn;
        private static bool _churnDone;
        private static long _privAt0, _wsAt0;

        private static string Mem()
        {
            using (var p = Process.GetCurrentProcess())
            {
                p.Refresh();
                return $"private {p.PrivateMemorySize64 >> 20} MB, working set {p.WorkingSet64 >> 20} MB";
            }
        }

        public static bool On { get; private set; }

        public static string Start(Mission m)
        {
            if (On) return null;
            try
            {
                _r = float.TryParse(BattleSettings.Raw("diag_park_far_statics_m"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float rr) ? Math.Max(50f, rr) : 300f;
                _px = GetModuleHandle("PhysX_64.dll");
                if (_px == IntPtr.Zero) return "far statics: no PhysX";
                IntPtr scene = new IntPtr((long)m.Scene.Pointer.ToUInt64());
                IntPtr world = Marshal.ReadIntPtr(scene + 0x588);
                _scene = Marshal.ReadIntPtr(world + 0x190);
                if (Marshal.ReadInt64(_scene) != _px.ToInt64() + NpSceneVt) return "far statics: the stepped world's scene is not an NpScene of the build read";
                if (Marshal.ReadInt64(_px + StaticVt + 10 * 8) != _px.ToInt64() + 0x33D30) return "far statics: setActorFlag slot is not 0x33D30";
                _bounds = (GetBoundsFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(_px + StaticVt + 9 * 8), typeof(GetBoundsFn));
                _setFlag = (SetFlagFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(_px + StaticVt + 10 * 8), typeof(SetFlagFn));
                _getFlags = (GetFlagsFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(_px + StaticVt + 12 * 8), typeof(GetFlagsFn));
                var getActors = (GetActorsFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(_px + NpSceneVt + 19 * 8), typeof(GetActorsFn));
                _buf = Marshal.AllocHGlobal(4096 * 8 + 64);
                IntPtr flags = _buf + 4096 * 8, box = flags + 16;
                var reach = Reach(m);
                var reachGrid = new HashSet<(int, int)>(reach.Select(p => ((int)Math.Floor(p.x / Cell), (int)Math.Floor(p.y / Cell))));
                int span = (int)Math.Ceiling(_r / Cell);
                var w = Stopwatch.StartNew();
                Marshal.WriteInt64(flags, 1);   // eRIGID_STATIC
                for (uint start = 0; ; start += 4096)
                {
                    uint n = getActors(_scene, flags, _buf, 4096, start);
                    for (int i = 0; i < n; i++)
                    {
                        long a = Marshal.ReadInt64(_buf + i * 8);
                        if (Marshal.ReadInt64(new IntPtr(a)) != _px.ToInt64() + StaticVt) continue;
                        _statics++;
                        if (Disabled(a, box)) { _already++; continue; }
                        _bounds(new IntPtr(a), box, 1.01f);
                        Vec3 lo = V(box), hi = V(box + 12);
                        // near: any reach cell within R of the box (the box's cells grown by R)
                        int x0 = (int)Math.Floor(lo.x / Cell) - span, x1 = (int)Math.Floor(hi.x / Cell) + span;
                        int y0 = (int)Math.Floor(lo.y / Cell) - span, y1 = (int)Math.Floor(hi.y / Cell) + span;
                        bool near = false;
                        // (an actor over 150 m across is never parked: the unpark looks round each parked actor's centre cell)
                        if (hi.x - lo.x > 150f || hi.y - lo.y > 150f) near = true;
                        else
                            for (int x = x0; x <= x1 && !near; x++)
                                for (int y = y0; y <= y1 && !near; y++)
                                    if (reachGrid.Contains((x, y))) near = true;
                        if (near) { _near++; continue; }
                        _todo.Add(a);
                        _parked[a] = (lo, hi);
                    }
                    if (n < 4096) break;
                }
                _censusMs = w.Elapsed.TotalMilliseconds;
                On = true;
                _since = 0f; _churn = null; _churnDone = false;
                using (var p = Process.GetCurrentProcess()) { _privAt0 = p.PrivateMemorySize64 >> 20; _wsAt0 = p.WorkingSet64 >> 20; }
                return $"far statics (TEST ONLY): before parking {Mem()}; {_statics} stepped-world statics read in {_censusMs:F0} ms; {_already} already simulation-disabled (skipped), " +
                       $"{_near} within R {_r:F0} m of {reach.Count} reach points (kept), {_todo.Count} to park, {Batch} a frame";
            }
            catch (Exception e) { return $"far statics: failed: {e.GetType().Name}: {e.Message}"; }
        }

        /// <summary>Once a frame while on: the next park batch; every 0.5 s, unpark what came within reach.</summary>
        public static void Tick(Mission m, float dt)
        {
            if (!On) return;
            if (_todo.Count > 0)
            {
                var w = Stopwatch.StartNew();
                int n = Math.Min(Batch, _todo.Count);
                for (int i = _todo.Count - n; i < _todo.Count; i++)
                {
                    long a = _todo[i];
                    _setFlag(new IntPtr(a), DisableSimulation, true);
                    var b = _parked[a];
                    var key = ((int)Math.Floor((b.Lo.x + b.Hi.x) * 0.5f / Cell), (int)Math.Floor((b.Lo.y + b.Hi.y) * 0.5f / Cell));
                    if (!_grid.TryGetValue(key, out var list)) _grid[key] = list = new List<long>();
                    list.Add(a);
                }
                _todo.RemoveRange(_todo.Count - n, n);
                double ms = w.Elapsed.TotalMilliseconds;
                _parkMs += ms; _parkWorst = Math.Max(_parkWorst, ms); _parkFrames++;
                if (_todo.Count == 0) Log.Info($"far statics: {_parked.Count} parked in {_parkFrames} frames, {_parkMs:F0} ms in all (worst frame {_parkWorst:F0} ms, {_parkMs * 1000.0 / Math.Max(1, _parked.Count):F2} us an actor); after parking {Mem()} (before: private {_privAt0} MB, working set {_wsAt0} MB)");
            }
            _since += dt;
            // one re-park of ~20k far actors mid-window (as a moving player would cause): unparked and timed, re-parked next frame and timed
            if (_todo.Count == 0 && !_churnDone && _since > 20f)
            {
                if (_churn == null)
                {
                    _churn = _grid.Values.SelectMany(l => l).Take(20000).ToList();
                    var w = Stopwatch.StartNew();
                    foreach (long a in _churn) _setFlag(new IntPtr(a), DisableSimulation, false);
                    Log.Info($"far statics: mid-window churn: {_churn.Count} far actors unparked in {w.Elapsed.TotalMilliseconds:F1} ms");
                }
                else
                {
                    var w = Stopwatch.StartNew();
                    foreach (long a in _churn) _setFlag(new IntPtr(a), DisableSimulation, true);
                    Log.Info($"far statics: mid-window churn: {_churn.Count} re-parked in {w.Elapsed.TotalMilliseconds:F1} ms (the frame after: the unpark's broadphase adds and this purge both land in the next step)");
                    _churnDone = true;
                }
            }
            if ((_checkT -= dt) > 0f) return;
            _checkT = 0.5f;
            int span = (int)Math.Ceiling(_r / Cell) + 1;
            foreach (Vec3 p in Reach(m))
            {
                int cx = (int)Math.Floor(p.x / Cell), cy = (int)Math.Floor(p.y / Cell);
                for (int x = cx - span; x <= cx + span; x++)
                    for (int y = cy - span; y <= cy + span; y++)
                    {
                        if (!_grid.TryGetValue((x, y), out var list)) continue;
                        foreach (long a in list) { _setFlag(new IntPtr(a), DisableSimulation, false); _parked.Remove(a); _unparked++; }
                        _grid.Remove((x, y));
                    }
            }
        }

        public static string Stop()
        {
            if (!On) return null;
            On = false;
            IntPtr box = _buf + 4096 * 8 + 16;
            int changed = 0, back = 0;
            var w = Stopwatch.StartNew();
            foreach (var list in _grid.Values)
                foreach (long a in list)
                {
                    if (!Disabled(a, box)) { changed++; continue; }   // someone cleared it meanwhile: leave it
                    _setFlag(new IntPtr(a), DisableSimulation, false);
                    back++;
                }
            int never = _todo.Count;
            _todo.Clear(); _grid.Clear(); _parked.Clear();
            return $"far statics: stopped; {Mem()} before unparking; {back} unparked in {w.Elapsed.TotalMilliseconds:F0} ms, {changed} had their flag cleared by someone else meanwhile, " +
                   $"{_unparked} unparked during the window as reach came near, {never} never parked (window ended first)";
        }

        private static bool Disabled(long a, IntPtr box)
        {
            Marshal.WriteInt64(box, 0);
            _getFlags(new IntPtr(a), box);
            return (Marshal.ReadByte(box) & DisableSimulation) != 0;
        }

        private static Vec3 V(IntPtr p) => new Vec3(F(p), F(p + 4), F(p + 8));
        private static float F(IntPtr p) => BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(p)), 0);

        private static PropertyInfo _missileEntity;

        /// <summary>Every agent, missile in flight, siege weapon and stepped-world PhysX dynamic (as MoverBodies counts reach).</summary>
        private static List<Vec3> Reach(Mission m)
        {
            var reach = new List<Vec3>();
            foreach (Agent a in m.Agents) if (a.IsActive()) reach.Add(a.Position);
            var missiles = m.MissilesList;
            if (missiles != null)
                foreach (var ms in missiles)
                {
                    _missileEntity ??= ms.GetType().GetProperty("Entity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    object v = _missileEntity?.GetValue(ms);
                    if (v is GameEntity g) reach.Add(g.GlobalPosition);
                    else if (v is WeakGameEntity we && we.IsValid) reach.Add(we.GlobalPosition);
                }
            foreach (MissionObject o in m.MissionObjects) if (o is SiegeWeapon sw && sw.GameEntity.IsValid) reach.Add(sw.GameEntity.GlobalPosition);
            PhysxStats.DynamicPositions(m, reach);
            return reach;
        }
    }
}
