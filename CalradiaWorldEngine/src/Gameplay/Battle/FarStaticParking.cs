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
    /// Far statics parked (battle_settings physx_park_far_statics, default 0; radius physx_park_far_statics_m, 300; G3's
    /// big-battle lane, phase 1, 2026-11-09). The stepped PhysX world (the mission scene + 0x588 -> +0x190; ragdolls, missiles,
    /// props, hulls) holds ~630k static actors, 1.1 M shapes, 94 % over 4 km from any fight. Any frame that adds or moves one
    /// makes ABP's static box manager merge all of them on one thread (~16-20 ms). A static with PxActorFlag::eDISABLE_SIMULATION
    /// has no broadphase box but stays in the scene queries (rays, arrows' traces), so parking every static that nothing
    /// simulated can reach leaves ABP a few thousand boxes to merge (phase 0, run 3db09549: 601k of 610k parked).
    /// <list type="bullet">
    /// <item>Reach: agents (riders and mounts), missiles in flight, siege weapons, and every stepped-world dynamic and kinematic
    /// (a RigidActorShadow of the scene's actor list; its tail is read every frame, so a new dynamic counts the frame it
    /// appears). The agents collide in the other (variable-rate) world, which is never touched.</item>
    /// <item>Grid: each static's bounds (getWorldBounds) give a 100 m cell and a radius. Every check (0.5 s, or at once when the
    /// main agent jumps 50 m or a new dynamic appears) unparks everything in the cells within R + 100 m + a cell of a reach
    /// point, never budgeted. A static is parked only when its cell is beyond 1.15 R + 100 m + a cell, at most 2000 a frame.
    /// Statics over 100 m in radius are never parked.</item>
    /// <item>Ownership guards. Every touch of an actor happens under the physics world's writer lock (WorldLock: the lock the
    /// engine's create body and remove body take), and only after checking that the actor's vtable is NpRigidStatic's (a freed
    /// pool slot holds the free list's link there), that getScene is the stepped scene, and that flag 8 is what we left it.
    /// A failure drops the actor from our tables untouched.</item>
    /// <item>The engine's own flag changes win: StaticFlagWatch records every setActorFlag(s) of a static made through the
    /// vtable (SetPhysicsState, MoverBodies; our own calls go to 0x33D30 directly). A recorded actor is never ours again. If
    /// it was touched in the same lock hold, the engine's value is put back.</item>
    /// <item>Moves: the pose cave's ring (PhysxPoseSkip, record on) lists statics whose pose really changed. Their bounds are
    /// read again, and a parked one that moved near reach is unparked that frame.</item>
    /// <item>A rolling audit re-checks every tracked actor (1500 a frame) for liveness, scene and flag. That clears an address
    /// reused by a new static, and anything changed unseen.</item>
    /// <item>The 0-within-R assertion: after every check's unparks, any parked actor whose bounds come within R of a reach
    /// point is counted as a failure, logged and unparked at once.</item>
    /// </list>
    /// At the mission's end everything parked is unparked and the flag watch removed.
    /// </summary>
    public unsafe class FarStaticParking : MissionLogic
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr BoundsFn(IntPtr actor, IntPtr result, float inflation);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SetFlagFn(IntPtr actor, int flag, [MarshalAs(UnmanagedType.U1)] bool value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr FlagsFn(IntPtr actor, IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr SceneFn(IntPtr actor);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr PoseFn(IntPtr actor, IntPtr result);

        // PhysX 4.1.2 (StaticFlagWatch checks the stamp): NpRigidStatic vtable 0x174EC8 -- slot 6 getScene 0x15E40, slot 9
        // getWorldBounds 0x15E70, slot 10 setActorFlag 0x33D30 (called directly), slot 12 getActorFlags 0x15310; NpRigidDynamic
        // vtable 0x174868, slot 18 getGlobalPose; NpScene vtable 0x175F00.
        private const int StaticVt = 0x174EC8, DynamicVt = 0x174868, NpSceneVt = 0x175F00, SetFlagAt = 0x33D30, Disable = 8;
        private const float Cell = 100f, MaxExt = 100f, KeepFactor = 1.15f;
        private const int ParkPerHold = 1000, ParkHolds = 2, AuditPerFrame = 1500, ClassifyPerFrame = 2000, InitialHold = 20000,
                          CheckBudgetUs = 3000, FrameBudgetUs = 200, InitialBudgetUs = 50000, TailBack = 64;
        private const byte Free = 0, Queued = 1, Parked = 2;

        private struct Entry { public float X, Y, Ext; public int Cx, Cy; public byte State; }
        private sealed class CellData { public readonly List<long> A = new List<long>(); public int Parked; }

        private bool _on;
        private float _r, _checkT, _logT = 60f;
        private int _spanNear, _spanKeep;
        private IntPtr _px, _world, _npScene, _box, _flagBuf, _pose;
        private long _staticVt, _dynamicVt;
        private BoundsFn _bounds;
        private SetFlagFn _setFlag;
        private FlagsFn _getFlags;
        private SceneFn _getScene;
        private PoseFn _dynPose;

        private readonly RigidActorShadow _shadow = new RigidActorShadow();
        private readonly Dictionary<long, Entry> _known = new Dictionary<long, Entry>();
        private readonly Dictionary<(int, int), CellData> _cells = new Dictionary<(int, int), CellData>();
        private readonly List<(int, int)> _cellKeys = new List<(int, int)>();
        private readonly HashSet<long> _engine = new HashSet<long>(), _big = new HashSet<long>(), _touched = new HashSet<long>();
        private readonly List<long> _queue = new List<long>(), _classify = new List<long>(), _newDyn = new List<long>(), _newStatic = new List<long>();
        private HashSet<(int, int)> _near = new HashSet<(int, int)>(), _keep = new HashSet<(int, int)>(), _prevKeep = new HashSet<(int, int)>();
        private readonly Dictionary<(int, int), List<Vec2>> _reachCells = new Dictionary<(int, int), List<Vec2>>();
        private readonly List<Vec3> _reach = new List<Vec3>(), _dynPositions = new List<Vec3>();
        private readonly List<(long Actor, bool Disabled, bool Plural)> _records = new List<(long, bool, bool)>();
        private uint _poseRead;
        private int _auditCell, _auditPos, _sweepFails, _nParked, _nQueued;
        private Vec3 _lastMain;
        private bool _haveMain;

        // counters (since the start, and per report period where named so)
        private long _parks, _unparks, _dead, _engineChanges, _engineWins, _staleParked, _engineSet, _moved, _assertChecks, _assertFails,
                     _reused, _checks, _jumps, _dynTriggers, _poseLost, _checkRetries;
        private double _checkMsSum, _checkMsWorst, _frameMsSum, _frameMsWorst;
        private int _periodChecks, _periodFrames;
        // the frame's parts this period (Stopwatch ticks): tail sweep + moves, check, classify, parking, audit
        private readonly long[] _partTicks = new long[5];
        private bool _pools;
        private readonly List<string> _failNotes = new List<string>();

        public static FarStaticParking Instance { get; private set; }
        internal bool On => _on;
        internal float R => _r;
        internal int ParkedCount => _nParked;
        internal long AssertFails => _assertFails;
        internal long AssertChecks => _assertChecks;

        public override void AfterStart()
        {
            Instance = this;
            if (!BattleSettings.PhysxParkFarStatics) return;
            _r = BattleSettings.PhysxParkFarStaticsM;
            _spanNear = (int)Math.Ceiling((_r + MaxExt) / Cell) + 1;
            _spanKeep = (int)Math.Ceiling((_r * KeepFactor + MaxExt) / Cell) + 1;
            try
            {
                string why = Bind();
                if (why != null) { Log.Info($"far statics: off: {why}"); return; }
                _pools = BattleSettings.PhysxParkFarStaticsPools;
                PhysxPools.Reset();
                if (_pools) PhysxPools.Refresh(_px);
                _shadow.UsePools = _pools;
                if (!StaticFlagWatch.Install()) { Log.Info($"far statics: off: flag watch {StaticFlagWatch.Status}"); return; }
                PhysxPoseSkip.Install(skip: BattleSettings.PhysxStaticPoseSkip, record: true);
                if (!PhysxPoseSkip.Active || !PhysxPoseSkip.Recording) { Log.Info($"far statics: off: pose cave {PhysxPoseSkip.Status}"); StaticFlagWatch.Remove(); return; }
                _poseRead = PhysxPoseSkip.RingIndex;
                _on = true;
                var w = Stopwatch.StartNew();
                Check(initial: true);
                double censusMs = w.Elapsed.TotalMilliseconds;
                while (_classify.Count > 0 && w.ElapsedMilliseconds < 20000) Hold(() => Classify(InitialHold), InitialBudgetUs);
                double classifyMs = w.Elapsed.TotalMilliseconds - censusMs;
                long before = _parks;
                while (_queue.Count > 0 && w.ElapsedMilliseconds < 30000) Hold(() => ParkSome(InitialHold), InitialBudgetUs);
                Log.Info($"far statics: on, R {_r:F0} m (unparked within {_spanNear} cells of reach, parked beyond {_spanKeep}); {StaticFlagWatch.Status}; " +
                         $"pose cave {PhysxPoseSkip.Status}; at the start: {_shadow.Slots} actors swept ({censusMs:F0} ms), {_known.Count} statics tracked " +
                         $"({classifyMs:F0} ms), {_big.Count} too big, {_engine.Count} the engine's; {_parks - before} parked in {w.Elapsed.TotalMilliseconds - censusMs - classifyMs:F0} ms; " +
                         $"{_queue.Count} still queued, {_classify.Count} still to read; reach {_reach.Count} points in {_reachCells.Count} cells; {PoolsReport()}; {WorldLock.Report()}");
            }
            catch (Exception e) { Log.Info($"far statics: failed: {e.GetType().Name}: {e.Message}"); _on = false; }
        }

        private string Bind()
        {
            _px = GetModuleHandle("PhysX_64.dll");
            if (_px == IntPtr.Zero) return "no PhysX";
            if (Mission?.Scene == null) return "no mission scene";
            IntPtr scene = new IntPtr((long)Mission.Scene.Pointer.ToUInt64());
            if (!PhysxStats.Readable(scene + 0x588, 8)) return "no physics world";
            _world = Marshal.ReadIntPtr(scene + 0x588);
            if (!PhysxStats.Readable(_world + 0x180, 0x18)) return "physics world not readable";
            _npScene = Marshal.ReadIntPtr(_world + 0x190);
            if (!PhysxStats.Readable(_npScene, 8) || Marshal.ReadInt64(_npScene) != _px.ToInt64() + NpSceneVt) return "the stepped world's scene is not an NpScene of the build read";
            _staticVt = _px.ToInt64() + StaticVt;
            _dynamicVt = _px.ToInt64() + DynamicVt;
            long Slot(long vt, int i) => Marshal.ReadInt64(new IntPtr(vt + i * 8)) - _px.ToInt64();
            if (Slot(_staticVt, 6) != 0x15E40 || Slot(_staticVt, 9) != 0x15E70 || Slot(_staticVt, 12) != 0x15310) return "NpRigidStatic's getScene / getWorldBounds / getActorFlags slots are not the ones read";
            _getScene = (SceneFn)Marshal.GetDelegateForFunctionPointer(_px + 0x15E40, typeof(SceneFn));
            _bounds = (BoundsFn)Marshal.GetDelegateForFunctionPointer(_px + 0x15E70, typeof(BoundsFn));
            _getFlags = (FlagsFn)Marshal.GetDelegateForFunctionPointer(_px + 0x15310, typeof(FlagsFn));
            _setFlag = (SetFlagFn)Marshal.GetDelegateForFunctionPointer(_px + SetFlagAt, typeof(SetFlagFn));
            _dynPose = (PoseFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(new IntPtr(_dynamicVt + 18 * 8)), typeof(PoseFn));
            _box = Marshal.AllocHGlobal(64);
            _flagBuf = Marshal.AllocHGlobal(16);
            _pose = Marshal.AllocHGlobal(32);
            return null;
        }

        public override void OnMissionTick(float dt)
        {
            if (!_on) return;
            var w = Stopwatch.StartNew();
            try
            {
                // a new stepped-world dynamic is reach the frame it appears (its cells unparked now); the main agent jumping (an
                // interior entry, a teleport) checks at once
                bool now = false;
                long t0 = Stopwatch.GetTimestamp();
                _newDyn.Clear(); _newStatic.Clear();
                Hold(() =>
                {
                    if (_shadow.SweepTail(_npScene, TailBack, _newDyn, _newStatic))
                    {
                        foreach (long a in _newStatic) _classify.Add(a);
                        foreach (long d in _newDyn)
                        {
                            if (*(long*)d != _dynamicVt) continue;
                            _dynPose(new IntPtr(d), _pose);
                            float* f = (float*)_pose;
                            ReachNow(new Vec3(f[4], f[5], f[6]));
                        }
                    }
                    Moves();
                });
                Agent main = Mission.MainAgent;
                if (main != null && main.IsActive())
                {
                    Vec3 p = main.Position;
                    if (_haveMain && (p - _lastMain).LengthSquared > 50f * 50f) { now = true; _jumps++; }
                    _lastMain = p; _haveMain = true;
                }
                long t1 = Stopwatch.GetTimestamp();
                if (now || (_checkT -= dt) <= 0f) { _checkT = 0.5f; Check(initial: false); }
                long t2 = Stopwatch.GetTimestamp();
                if (_classify.Count > 0) Hold(() => Classify(ClassifyPerFrame));
                long t3 = Stopwatch.GetTimestamp();
                for (int h = 0; h < ParkHolds && _queue.Count > 0; h++) Hold(() => ParkSome(ParkPerHold));
                long t4 = Stopwatch.GetTimestamp();
                Hold(Audit);
                long t5 = Stopwatch.GetTimestamp();
                _partTicks[0] += t1 - t0; _partTicks[1] += t2 - t1; _partTicks[2] += t3 - t2; _partTicks[3] += t4 - t3; _partTicks[4] += t5 - t4;
                if ((_logT -= dt) <= 0f) { _logT = 60f; Report(); }
            }
            catch (Exception e) { Log.Info($"far statics: tick failed: {e.GetType().Name}: {e.Message}"); }
            double ms = w.Elapsed.TotalMilliseconds;
            _frameMsSum += ms; _periodFrames++; if (ms > _frameMsWorst) _frameMsWorst = ms;
        }

        /// <summary>One hold of the world lock around <paramref name="body"/>: the flag records are drained before and after, and
        /// an engine change to an actor this hold touched is put back as the engine left it.</summary>
        private bool Hold(Action body, int budgetUs = FrameBudgetUs)
        {
            if (!WorldLock.TryEnter(_world, budgetUs, out bool bypass)) return false;
            try
            {
                _shadow.ForgetRegions();
                if (_pools) PhysxPools.Refresh(_px);   // (slabs added since; cheap when none were)
                _touched.Clear();
                DrainFlags();
                body();
                DrainFlags();
            }
            finally { WorldLock.Exit(_world, bypass); }
            return true;
        }

        private void DrainFlags()
        {
            _records.Clear();
            StaticFlagWatch.Drain(_records);
            foreach (var r in _records)
            {
                _engineChanges++;
                if (_touched.Contains(r.Actor) && Alive(r.Actor)) { _setFlag(new IntPtr(r.Actor), Disable, r.Disabled); _engineWins++; }
                MarkEngine(r.Actor);
            }
        }

        // ---- the check: sweep, reach, unparks, park candidates, assertion

        private void Check(bool initial)
        {
            var w = Stopwatch.StartNew();
            _checks++;
            _reach.Clear();
            foreach (Agent a in Mission.Agents) if (a.IsActive()) _reach.Add(a.Position);
            var missiles = Mission.MissilesList;
            if (missiles != null)
                foreach (var mis in missiles)
                    if (MissilePosition(mis) is Vec3 mp) _reach.Add(mp);
            foreach (MissionObject o in Mission.MissionObjects) if (o is SiegeWeapon sw && sw.GameEntity.IsValid) _reach.Add(sw.GameEntity.GlobalPosition);
            bool held = Hold(() =>
            {
                bool swept = _shadow.Sweep(_npScene);
                if (swept)
                {
                    _sweepFails = 0;
                    _dynPositions.Clear();
                    foreach (long d in _shadow.Dynamics)
                    {
                        if (*(long*)d != _dynamicVt) continue;
                        _dynPose(new IntPtr(d), _pose);
                        float* f = (float*)_pose;
                        _dynPositions.Add(new Vec3(f[4], f[5], f[6]));
                    }
                    foreach (long a in _shadow.ChangedStatics) _classify.Add(a);
                }
                else _sweepFails++;
                // (a failed sweep keeps the last check's dynamics; parking waits for a good one)
                _reach.AddRange(_dynPositions);
                ReachCells();
                foreach (var key in _near)
                {
                    if (!_cells.TryGetValue(key, out var cd) || cd.Parked == 0) continue;
                    for (int i = cd.A.Count - 1; i >= 0; i--)
                        if (i < cd.A.Count && _known.TryGetValue(cd.A[i], out var e) && e.State == Parked) Unpark(cd.A[i]);
                }
                if (!initial) Assert();
                if (swept)
                    foreach (var key in _prevKeep)
                        if (!_keep.Contains(key) && _cells.TryGetValue(key, out var cd))
                            foreach (long a in cd.A) if (_known.TryGetValue(a, out var e) && e.State == Free) Queue(a, ref e);
            }, initial ? InitialBudgetUs : CheckBudgetUs);
            if (!held) { _checkT = 0f; _checkRetries++; return; }   // (the lock was not had: the check runs again next frame)
            if (_sweepFails >= 3) { Log.Info($"far statics: the actor list could not be read 3 checks running ({_shadow.Odd} odd slots of {_shadow.Slots}): everything unparked, off"); StopAll(); return; }
            _prevKeep.Clear(); _prevKeep.UnionWith(_keep);   // (for the next check's cells that left the keep zone)
            double ms = w.Elapsed.TotalMilliseconds;
            if (!initial) { _checkMsSum += ms; _periodChecks++; if (ms > _checkMsWorst) _checkMsWorst = ms; }
        }

        private void ReachCells()
        {
            _reachCells.Clear();
            foreach (Vec3 p in _reach)
            {
                var key = ((int)Math.Floor(p.x / Cell), (int)Math.Floor(p.y / Cell));
                if (!_reachCells.TryGetValue(key, out var list)) _reachCells[key] = list = new List<Vec2>();
                list.Add(new Vec2(p.x, p.y));
            }
            _near.Clear(); _keep.Clear();
            foreach (var rc in _reachCells.Keys)
            {
                for (int x = rc.Item1 - _spanKeep; x <= rc.Item1 + _spanKeep; x++)
                    for (int y = rc.Item2 - _spanKeep; y <= rc.Item2 + _spanKeep; y++)
                    {
                        _keep.Add((x, y));
                        if (Math.Abs(x - rc.Item1) <= _spanNear && Math.Abs(y - rc.Item2) <= _spanNear) _near.Add((x, y));
                    }
            }
        }

        /// <summary>A reach point between checks (a new dynamic): its cells join the near and keep zones, and what is parked in
        /// its near cells is unparked now.</summary>
        private void ReachNow(Vec3 p)
        {
            _dynPositions.Add(p);
            int rx = (int)Math.Floor(p.x / Cell), ry = (int)Math.Floor(p.y / Cell);
            bool any = false;
            for (int x = rx - _spanKeep; x <= rx + _spanKeep; x++)
                for (int y = ry - _spanKeep; y <= ry + _spanKeep; y++)
                {
                    _keep.Add((x, y));
                    if (Math.Abs(x - rx) > _spanNear || Math.Abs(y - ry) > _spanNear) continue;
                    _near.Add((x, y));
                    if (!_cells.TryGetValue((x, y), out var cd) || cd.Parked == 0) continue;
                    for (int i = cd.A.Count - 1; i >= 0; i--)
                        if (i < cd.A.Count && _known.TryGetValue(cd.A[i], out var e) && e.State == Parked) { Unpark(cd.A[i]); any = true; }
                }
            if (any) _dynTriggers++;
        }

        /// <summary>Every parked actor in the cells within the keep span + 1 of a reach cell: its bounds against R from that
        /// cell's reach points. None should be there at all (nothing in the keep zone is ever parked).</summary>
        private void Assert()
        {
            _assertChecks++;
            int span = _spanKeep + 1;
            foreach (var kv in _reachCells)
            {
                var rc = kv.Key;
                float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                foreach (Vec2 p in kv.Value) { minX = Math.Min(minX, p.x); minY = Math.Min(minY, p.y); maxX = Math.Max(maxX, p.x); maxY = Math.Max(maxY, p.y); }
                for (int x = rc.Item1 - span; x <= rc.Item1 + span; x++)
                    for (int y = rc.Item2 - span; y <= rc.Item2 + span; y++)
                    {
                        if (!_cells.TryGetValue((x, y), out var cd) || cd.Parked == 0) continue;
                        for (int i = cd.A.Count - 1; i >= 0; i--)
                        {
                            if (i >= cd.A.Count) continue;
                            long a = cd.A[i];
                            if (!_known.TryGetValue(a, out var e) || e.State != Parked) continue;
                            float dx = Math.Max(0f, Math.Max(minX - e.X, e.X - maxX)), dy = Math.Max(0f, Math.Max(minY - e.Y, e.Y - maxY));
                            if ((float)Math.Sqrt(dx * dx + dy * dy) - e.Ext >= _r) continue;
                            foreach (Vec2 p in kv.Value)
                            {
                                float d = (float)Math.Sqrt((p.x - e.X) * (p.x - e.X) + (p.y - e.Y) * (p.y - e.Y)) - e.Ext;
                                if (d >= _r) continue;
                                _assertFails++;
                                if (_failNotes.Count < 5) _failNotes.Add($"actor at ({e.X:F0},{e.Y:F0}) r {e.Ext:F0} m parked {d:F0} m from reach ({p.x:F0},{p.y:F0}), cell ({x},{y}) {Math.Max(Math.Abs(x - rc.Item1), Math.Abs(y - rc.Item2))} cells out");
                                Unpark(a);
                                break;
                            }
                        }
                    }
            }
        }

        // ---- per-actor operations (all under the world lock)

        private bool Alive(long a) => _shadow.Readable16(a) && *(long*)a == _staticVt && _getScene(new IntPtr(a)) == _npScene;

        private byte Flags(long a)
        {
            *(byte*)_flagBuf = 0;
            _getFlags(new IntPtr(a), _flagBuf);
            return *(byte*)_flagBuf;
        }

        private bool Bounds(long a, out float x, out float y, out float ext)
        {
            _bounds(new IntPtr(a), _box, 1.0f);
            float* b = (float*)_box;
            x = (b[0] + b[3]) * 0.5f; y = (b[1] + b[4]) * 0.5f;
            float hx = (b[3] - b[0]) * 0.5f, hy = (b[4] - b[1]) * 0.5f;
            ext = (float)Math.Sqrt(hx * hx + hy * hy);
            return !(float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(ext) || hx < 0f || hy < 0f);
        }

        private void Classify(int budget)
        {
            int n = Math.Min(budget, _classify.Count), start = _classify.Count - n;
            for (int i = _classify.Count - 1; i >= start; i--)
            {
                long a = _classify[i];
                if (_engine.Contains(a) || _big.Contains(a)) continue;
                if (!Alive(a)) { if (_known.ContainsKey(a)) { Forget(a); _dead++; } continue; }
                byte f = Flags(a);
                if (!Bounds(a, out float x, out float y, out float ext) || ext > MaxExt)
                {
                    if (_known.TryGetValue(a, out var old)) { if (old.State == Parked && (f & Disable) != 0) { _setFlag(new IntPtr(a), Disable, false); _touched.Add(a); _unparks++; } Forget(a); }
                    _big.Add(a);
                    continue;
                }
                if (_known.TryGetValue(a, out var e))
                {
                    // moved between slots, or a new static at a reused address: the flag decides
                    if (e.State == Parked && (f & Disable) == 0) { SetState(a, ref e, Free); _reused++; }
                    else if (e.State != Parked && (f & Disable) != 0) { MarkEngine(a); continue; }
                    Move(a, ref e, x, y, ext);
                }
                else
                {
                    if ((f & Disable) != 0) { MarkEngine(a); continue; }   // made disabled: someone else's
                    e = new Entry { X = x, Y = y, Ext = ext, Cx = (int)Math.Floor(x / Cell), Cy = (int)Math.Floor(y / Cell), State = Free };
                    _known[a] = e;
                    CellOf(e.Cx, e.Cy).A.Add(a);
                }
                if (e.State == Parked && _near.Contains((e.Cx, e.Cy))) Unpark(a);
                else if (e.State == Free && !_keep.Contains((e.Cx, e.Cy)) && _sweepFails == 0) Queue(a, ref e);
            }
            _classify.RemoveRange(start, n);
        }

        /// <summary>Statics whose pose really changed (the pose cave's ring): bounds read again; parked ones near reach unparked.</summary>
        private void Moves()
        {
            uint idx = PhysxPoseSkip.RingIndex;
            if (idx - _poseRead > PhysxPoseSkip.RingEntries) { _poseLost += idx - _poseRead - PhysxPoseSkip.RingEntries; _poseRead = idx - PhysxPoseSkip.RingEntries; }
            IntPtr ring = PhysxPoseSkip.Ring;
            for (; _poseRead != idx; _poseRead++)
            {
                long a = Marshal.ReadInt64(ring + (int)(_poseRead % PhysxPoseSkip.RingEntries) * 8);
                if (!_known.TryGetValue(a, out var e)) continue;
                if (!Alive(a)) { Forget(a); _dead++; continue; }
                if (!Bounds(a, out float x, out float y, out float ext) || ext > MaxExt) { _classify.Add(a); continue; }
                _moved++;
                Move(a, ref e, x, y, ext);
                if (e.State == Parked && _near.Contains((e.Cx, e.Cy))) Unpark(a);
            }
        }

        private void ParkSome(int budget)
        {
            int done = 0;
            while (_queue.Count > 0 && done < budget)
            {
                long a = _queue[_queue.Count - 1];
                _queue.RemoveAt(_queue.Count - 1);
                if (!_known.TryGetValue(a, out var e) || e.State != Queued) continue;
                if (_keep.Contains((e.Cx, e.Cy)) || _sweepFails > 0) { SetState(a, ref e, Free); continue; }
                if (!Alive(a)) { Forget(a); _dead++; continue; }
                if ((Flags(a) & Disable) != 0) { MarkEngine(a); _engineSet++; continue; }
                _setFlag(new IntPtr(a), Disable, true);
                _touched.Add(a);
                SetState(a, ref e, Parked);
                _parks++; done++;
            }
        }

        private void Unpark(long a)
        {
            if (!_known.TryGetValue(a, out var e)) return;
            if (!Alive(a)) { Forget(a); _dead++; return; }
            if ((Flags(a) & Disable) != 0) { _setFlag(new IntPtr(a), Disable, false); _touched.Add(a); _unparks++; }
            else _staleParked++;   // (cleared meanwhile by someone the watch did not see, or a new static at the address)
            SetState(a, ref e, Free);
        }

        /// <summary>A slice of the rolling audit: liveness, scene and flag of every tracked actor in turn.</summary>
        private void Audit()
        {
            int budget = AuditPerFrame;
            int cells = _cellKeys.Count;
            for (int guard = 0; budget > 0 && cells > 0 && guard <= cells; )
            {
                if (_auditCell >= cells) { _auditCell = 0; _auditPos = 0; guard++; }
                var cd = _cells[_cellKeys[_auditCell]];
                if (_auditPos >= cd.A.Count) { _auditCell++; _auditPos = 0; guard++; continue; }
                long a = cd.A[_auditPos];
                budget--;
                if (!_known.TryGetValue(a, out var e)) { cd.A.RemoveAt(_auditPos); continue; }
                if (!Alive(a)) { Forget(a); _dead++; continue; }   // (Forget takes it out of cd.A: the position stays)
                byte f = Flags(a);
                if (e.State == Parked && (f & Disable) == 0) { SetState(a, ref e, Free); _staleParked++; }
                else if (e.State != Parked && (f & Disable) != 0) { MarkEngine(a); continue; }
                if (e.State == Free && !_keep.Contains((e.Cx, e.Cy)) && _sweepFails == 0) Queue(a, ref e);
                _auditPos++;
            }
        }

        // ---- tables

        private CellData CellOf(int cx, int cy)
        {
            if (!_cells.TryGetValue((cx, cy), out var cd)) { _cells[(cx, cy)] = cd = new CellData(); _cellKeys.Add((cx, cy)); }
            return cd;
        }

        private void SetState(long a, ref Entry e, byte state)
        {
            if (e.State == state) return;
            var cd = CellOf(e.Cx, e.Cy);
            if (e.State == Parked) { cd.Parked--; _nParked--; } else if (e.State == Queued) _nQueued--;
            if (state == Parked) { cd.Parked++; _nParked++; } else if (state == Queued) _nQueued++;
            e.State = state;
            _known[a] = e;
        }

        private void Queue(long a, ref Entry e)
        {
            if (e.State != Free) return;
            SetState(a, ref e, Queued);
            _queue.Add(a);
        }

        private void Move(long a, ref Entry e, float x, float y, float ext)
        {
            int cx = (int)Math.Floor(x / Cell), cy = (int)Math.Floor(y / Cell);
            if (cx != e.Cx || cy != e.Cy)
            {
                var from = CellOf(e.Cx, e.Cy);
                from.A.Remove(a);
                if (e.State == Parked) from.Parked--;
                var to = CellOf(cx, cy);
                to.A.Add(a);
                if (e.State == Parked) to.Parked++;
                e.Cx = cx; e.Cy = cy;
            }
            e.X = x; e.Y = y; e.Ext = ext;
            _known[a] = e;
        }

        private void Forget(long a)
        {
            if (!_known.TryGetValue(a, out var e)) return;
            var cd = CellOf(e.Cx, e.Cy);
            cd.A.Remove(a);
            if (e.State == Parked) { cd.Parked--; _nParked--; } else if (e.State == Queued) _nQueued--;
            _known.Remove(a);
        }

        private void MarkEngine(long a)
        {
            _engine.Add(a);
            Forget(a);
        }

        // ---- reach helpers

        private static PropertyInfo _missileEntity;

        private static Vec3? MissilePosition(object missile)
        {
            if (missile == null) return null;
            _missileEntity ??= missile.GetType().GetProperty("Entity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            object v = _missileEntity?.GetValue(missile);
            if (v is GameEntity g) return g.GlobalPosition;
            if (v is WeakGameEntity w && w.IsValid) return w.GlobalPosition;
            return null;
        }

        // ---- report and end

        private void Report()
        {
            int parked = _nParked, queued = _nQueued, free = _known.Count - _nParked - _nQueued;
            string fails = _failNotes.Count > 0 ? " -- " + string.Join("; ", _failNotes) : "";
            _failNotes.Clear();
            Log.Info($"far statics: {parked} parked, {free} free, {queued} queued, {_classify.Count} to read; {_big.Count} too big, {_engine.Count} the engine's; " +
                     $"{_parks} parks, {_unparks} unparks, {_dead} gone with their actor, {_staleParked} found cleared, {_reused} reused addresses, {_moved} moves read again; " +
                     $"engine flag changes {_engineChanges} ({_engineWins} put back as the engine left them, {_engineSet} found set), flag records lost {StaticFlagWatch.Lost}, pose records lost {_poseLost}; " +
                     $"assertion: {_assertFails} parked within R in {_assertChecks} checks{fails}; checks {_checks} ({_checkRetries} retried for the lock; main agent jumps {_jumps}; new dynamics that unparked at once {_dynTriggers}), " +
                     $"check mean {(_periodChecks > 0 ? _checkMsSum / _periodChecks : 0):F2} ms / worst {_checkMsWorst:F2}; per frame mean {(_periodFrames > 0 ? _frameMsSum / _periodFrames : 0):F2} ms / worst {_frameMsWorst:F2}; " +
                     $"parts per frame (ms): {PartsReport()}; " +
                     $"sweep {_shadow.Slots} slots, {_shadow.Dynamics.Count} dynamics, odd {_shadow.Odd}, {_shadow.Queries} memory queries; {PoolsReport()}; reach {_reach.Count} points in {_reachCells.Count} cells; {WorldLock.Report()}");
            _checkMsSum = _checkMsWorst = _frameMsSum = _frameMsWorst = 0; _periodChecks = _periodFrames = 0;
            Array.Clear(_partTicks, 0, _partTicks.Length);
        }

        private string PartsReport()
        {
            double per = _periodFrames > 0 ? 1000.0 / Stopwatch.Frequency / _periodFrames : 0;
            return $"tail sweep + moves {_partTicks[0] * per:F2}, check {_partTicks[1] * per:F2}, classify {_partTicks[2] * per:F2}, " +
                   $"parking {_partTicks[3] * per:F2}, audit {_partTicks[4] * per:F2}";
        }

        private string PoolsReport() => !_pools ? "pool ranges off" :
            $"pool ranges{(PhysxPools.Broken ? " BROKEN (not used): " + PhysxPools.Why : "")}: {PhysxPools.StaticSlabs} static / {PhysxPools.DynamicSlabs} dynamic slabs on {PhysxPools.Pages} pages, {_shadow.PoolHits} hits, " +
            $"{_shadow.Fallbacks} outside the known slabs{(_shadow.FallbackSamples.Count > 0 ? " (first " + string.Join(", ", _shadow.FallbackSamples.Select(x => x.ToString("x"))) + ")" : "")}, " +
            $"{PhysxPools.PrefixChecks} slab entries checked unchanged, {PhysxPools.Queries} slab queries, {PhysxPools.ReadFails} reads retried{(PhysxPools.ReadFails > 0 && !PhysxPools.Broken ? $" (last: {PhysxPools.Why})" : "")}, {PhysxPools.SlabsRefused} slabs refused";

        /// <summary>Everything parked unparked (under the lock, guarded), the tables cleared, parking off.</summary>
        private void StopAll()
        {
            var parked = _known.Where(kv => kv.Value.State == Parked).Select(kv => kv.Key).ToList();
            int back = 0;
            for (int i = 0; i < parked.Count; i += InitialHold)
            {
                int from = i, to = Math.Min(parked.Count, i + InitialHold);
                for (int tries = 0; tries < 100 && !Hold(() => { for (int k = from; k < to; k++) { long a = parked[k]; if (_known.ContainsKey(a)) { Unpark(a); back++; } } }); tries++) { }
            }
            _on = false;
            Log.Info($"far statics: stopped; {back} of {parked.Count} parked unparked; {_parks} parks, {_unparks} unparks in all; assertion {_assertFails} in {_assertChecks}; {WorldLock.Report()}");
            _known.Clear(); _cells.Clear(); _cellKeys.Clear(); _queue.Clear(); _classify.Clear();
            StaticFlagWatch.Remove();
        }

        protected override void OnEndMission()
        {
            if (_on) { try { Report(); StopAll(); } catch (Exception e) { Log.Info($"far statics: end failed: {e.GetType().Name}: {e.Message}"); } }
            if (Instance == this) Instance = null;
        }
    }
}
