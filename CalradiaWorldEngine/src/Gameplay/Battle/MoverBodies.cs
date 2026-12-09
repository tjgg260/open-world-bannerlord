using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// Mover bodies parked while nothing can reach them (battle_settings physx_park_movers, default 0; radius
    /// physx_park_movers_m, default 300; G3's big-battle lane, 2026-11-08, the coordinator's "option 3").
    /// <list type="bullet">
    /// <item>Why: the stepped PhysX world holds ~630k static actors (1.1 M shapes, the map-wide flora trees). A static that moves
    /// makes ABP's static box manager merge all of them on one thread that frame (~16-20 ms). Our map-wide windmill fans
    /// (sturgia_windmill_fan_a_open under cwe_wild, native WindMill script) and floating buckets (bd_bucket_a, WaveFloater) carry
    /// static bodies and move every frame, up to 25 km from the player (runs 20261108_205146 / _213752). With them and the
    /// rest of the churn frozen, a 2x100 fight went 41.8 -> 21.7 ms (run 20261108_222256).</item>
    /// <item>What: each WindMill / WaveFloater entity with a physics body is registered on its first tick. Every 0.5 s its
    /// distance to everything that can touch a stepped-world body is checked: every agent, every missile in flight, every
    /// siege weapon and every dynamic or kinematic PhysX actor of the stepped world (ragdolls, loose props, ship hulls). Beyond
    /// 1.15 R its bodies are switched off (SetPhysicsState false); within R they go back on at the entity's current frame, long
    /// before anything can arrive (missiles and riders cover under 30 m in a check). The fan keeps turning and the bucket keeps
    /// bobbing: only the body waits.</item>
    /// <item>Proof logged every 60 s: registered movers by class, parked, parks and unparks, and the closest anything came to a
    /// parked body (it must stay above R minus one check's travel). Plus a census of any other static that keeps moving (the
    /// pose cave records real moves; a static moved in 30 frames running is a mover), so a new mover class shows up in the log
    /// instead of silently bringing the merge back.</item>
    /// <item>At the mission's end every parked body goes back on and the patches come off.</item>
    /// </list>
    /// </summary>
    public class MoverBodies : MissionLogic
    {
        private sealed class Mover
        {
            public GameEntity Entity;
            public string Class;
            public bool Parked;
            public double UnparkedAt = -1;   // mission time of the last unpark
        }

        /// <summary>The running mission's instance (moversail test), or null.</summary>
        internal static MoverBodies Instance { get; private set; }
        internal bool On => _on;
        /// <summary>The registered movers now: entity, script class, parked, mission time of the last unpark (-1 never).</summary>
        internal List<(GameEntity Entity, string Class, bool Parked, double UnparkedAt)> Movers =>
            _movers.Select(m => (m.Entity, m.Class, m.Parked, m.UnparkedAt)).ToList();

        // Registration holds GameEntity wrappers only (each one a native reference): a WeakGameEntity kept from one frame to the
        // next dangles once its entity is removed (run 20261109_022353: AV in NativeObject.Construct from CreateFromWeakEntity on
        // a handle a worker-thread tick had stored). Wrappers are made on the main thread while the entity is alive: the scene
        // scan at AfterStart, and OnInit (scripts of streamed copies initialise on the main thread, inside the copy).
        private static readonly ConcurrentQueue<(GameEntity E, string Class)> Pending = new ConcurrentQueue<(GameEntity, string)>();
        internal static readonly bool WorldStatePending = WorldStatics.Register("MoverBodies.Pending", () => { while (Pending.TryDequeue(out _)) { } }, () => Pending.Count);
        private static readonly HashSet<UIntPtr> Seen = new HashSet<UIntPtr>();
        private static int _mainThread, _offThreadInits;
        private static Harmony _harmony;
        private static readonly string[] MoverTypes = { "WindMill", "WaveFloater" };
        private static readonly List<MethodBase> _patched = new List<MethodBase>();
        private static bool _on;

        private readonly List<Mover> _movers = new List<Mover>();
        private readonly List<Vec3> _reach = new List<Vec3>();
        private float _checkT, _logT = 10f, _r;
        private int _parks, _unparks, _checks, _reachFails, _gone;
        private float _closest = float.MaxValue;
        // the check's own cost, per report period: total and worst ms per part (bodyless re-check, managed reach, PhysX sweep, movers)
        private readonly System.Diagnostics.Stopwatch _watch = new System.Diagnostics.Stopwatch();
        private readonly double[] _partSum = new double[4], _partWorst = new double[4];
        private double _checkWorst;
        private int _periodChecks, _sweepChangedSum, _sweepChangedWorst;
        // census of statics that keep moving (the pose cave's ring)
        private uint _ringRead;
        private int _frame;
        private readonly Dictionary<long, (int Last, int Run)> _runs = new Dictionary<long, (int, int)>();
        private IntPtr _poseBuf;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetPoseFn(IntPtr actor, IntPtr result);
        private GetPoseFn _getStaticPose;
        private const int StaticVt = 0x174EC8;

        public override void AfterStart()
        {
            Instance = this;
            if (!BattleSettings.PhysxParkMovers) return;
            _r = BattleSettings.PhysxParkMoversM;
            PhysxStats.ResetSweep();
            try
            {
                _mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
                _harmony ??= new Harmony("cwe.mover_bodies");
                var postfix = new HarmonyMethod(typeof(MoverBodies), nameof(InitPostfix));
                foreach (string name in MoverTypes)
                {
                    Type t = AccessTools.TypeByName("TaleWorlds.MountAndBlade." + name);
                    MethodInfo init = t?.GetMethod("OnInit", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    if (init == null) { Log.Info($"mover bodies: no {name}.OnInit"); continue; }
                    _harmony.Patch(init, postfix: postfix);
                    _patched.Add(init);
                }
                _on = true;
                int scanned = ScanScene();
                // the pose cave records real static moves for the census (and skips no-op poses if physx_static_pose_skip is on)
                PhysxPoseSkip.Install(skip: BattleSettings.PhysxStaticPoseSkip, record: true);
                _ringRead = PhysxPoseSkip.RingIndex;
                IntPtr px = GetModuleHandle("PhysX_64.dll");
                if (PhysxPoseSkip.Active && px != IntPtr.Zero)
                {
                    _getStaticPose = (GetPoseFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(px + StaticVt + 0x90), typeof(GetPoseFn));
                    _poseBuf = Marshal.AllocHGlobal(32);
                }
                // the first sweep of the stepped world's actor list reads every slot's type (later ones only the changed slots): at load
                var prime = System.Diagnostics.Stopwatch.StartNew();
                bool primed = PhysxStats.DynamicPositions(Mission, new List<Vec3>());
                Log.Info($"mover bodies: on, R {_r:F0} m; {_patched.Count} OnInit methods watched ({string.Join(", ", _patched.Select(m => m.DeclaringType.Name + "." + m.Name))}); " +
                         $"scene scan: {Pending.Count} movers among {scanned} entities; pose cave {PhysxPoseSkip.Status}; first PhysX sweep " +
                         $"{(primed ? "ok" : "FAILED")}: {PhysxStats.SweepSlots} slots, {PhysxStats.SweepDynamics} dynamics, odd {PhysxStats.SweepOdd}, {prime.Elapsed.TotalMilliseconds:F1} ms");
            }
            catch (Exception e) { Log.Info($"mover bodies: failed: {e.GetType().Name}: {e.Message}"); }
        }

        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);

        /// <summary>A mover script initialised (a streamed copy's, on the main thread): its entity's wrapper is made now, while the
        /// entity is alive, and queued. Off the main thread nothing is touched (counted).</summary>
        private static void InitPostfix(ScriptComponentBehavior __instance)
        {
            if (!_on || __instance == null) return;
            if (System.Threading.Thread.CurrentThread.ManagedThreadId != _mainThread) { System.Threading.Interlocked.Increment(ref _offThreadInits); return; }
            WeakGameEntity w = __instance.GameEntity;
            if (!w.IsValid) return;
            GameEntity e = GameEntity.CreateFromWeakEntity(w);
            if (e != null) Pending.Enqueue((e, __instance.GetType().Name));
        }

        /// <summary>Every entity of the mission scene (roots and children) carrying a mover script: queued as wrappers. Main thread,
        /// once at AfterStart (the scene's own movers initialised before the OnInit postfix was in). The entities walked.</summary>
        private int ScanScene()
        {
            var roots = new List<GameEntity>();
            Mission.Scene.GetEntities(ref roots);
            var stack = new Stack<GameEntity>(roots);
            var seen = new HashSet<UIntPtr>();
            int walked = 0;
            while (stack.Count > 0)
            {
                GameEntity e = stack.Pop();
                if (e == null || !seen.Add(e.Pointer)) continue;
                walked++;
                foreach (ScriptComponentBehavior s in e.GetScriptComponents())
                {
                    string n = s?.GetType().Name;
                    if (n != null && Array.IndexOf(MoverTypes, n) >= 0) { Pending.Enqueue((e, n)); break; }
                }
                foreach (GameEntity ch in e.GetChildren()) stack.Push(ch);
            }
            return walked;
        }

        public override void OnMissionTick(float dt)
        {
            if (!_on) return;
            try
            {
                _frame++;
                while (Pending.TryDequeue(out var p))
                {
                    GameEntity e = p.E;
                    if (e == null || e.GetScenePointer() == UIntPtr.Zero || !Seen.Add(e.Pointer)) continue;   // (gone already, or registered before)
                    if (e.HasPhysicsBody()) _movers.Add(new Mover { Entity = e, Class = p.Class });
                    else _bodyless.Add((e, p.Class));   // (its body may come later: a deferred body, S2's scripted-piece window)
                }
                Census();
                if ((_checkT -= dt) <= 0f) { _checkT = 0.5f; Check(); }
                if ((_logT -= dt) <= 0f) { _logT = 60f; Report(); }
            }
            catch (Exception e) { Log.Info($"mover bodies: tick failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Movers seen without a body yet; re-checked every check until their body exists (then registered) or they go.</summary>
        private readonly List<(GameEntity E, string Class)> _bodyless = new List<(GameEntity, string)>();

        private void Check()
        {
            _checks++;
            _watch.Restart();
            double t0 = 0, t1, t2, t3, t4;
            for (int i = _bodyless.Count - 1; i >= 0; i--)
            {
                var b = _bodyless[i];
                if (b.E == null || b.E.GetScenePointer() == UIntPtr.Zero) { _bodyless.RemoveAt(i); _gone++; continue; }
                if (b.E.HasPhysicsBody()) { _movers.Add(new Mover { Entity = b.E, Class = b.Class }); _bodyless.RemoveAt(i); }
            }
            t1 = _watch.Elapsed.TotalMilliseconds;
            _reach.Clear();
            foreach (Agent a in Mission.Agents) if (a.IsActive()) _reach.Add(a.Position);
            var missiles = Mission.MissilesList;
            if (missiles != null)
                foreach (var ms in missiles)
                    if (MissilePosition(ms) is Vec3 mp) _reach.Add(mp);
            foreach (MissionObject o in Mission.MissionObjects) if (o is SiegeWeapon w && w.GameEntity.IsValid) _reach.Add(w.GameEntity.GlobalPosition);
            t2 = _watch.Elapsed.TotalMilliseconds;
            // Without the PhysX dynamics (ragdolls, props, hulls) nothing is parked, and what is parked comes back.
            bool dynOk = PhysxStats.DynamicPositions(Mission, _reach);
            if (!dynOk) _reachFails++;
            t3 = _watch.Elapsed.TotalMilliseconds;
            float park = _r * 1.15f, r2 = _r * _r, park2 = park * park;
            for (int i = _movers.Count - 1; i >= 0; i--)
            {
                Mover m = _movers[i];
                if (m.Entity == null || m.Entity.GetScenePointer() == UIntPtr.Zero) { _movers.RemoveAt(i); _gone++; continue; }
                Vec3 p = m.Entity.GlobalPosition;
                float best = float.MaxValue;
                foreach (Vec3 q in _reach) { float d = (q - p).LengthSquared; if (d < best) best = d; }
                if (m.Parked)
                {
                    _closest = Math.Min(_closest, (float)Math.Sqrt(best));
                    if (best < r2 || !dynOk)
                    {
                        m.Entity.SetPhysicsState(true, true);
                        m.Parked = false;
                        m.UnparkedAt = Mission.CurrentTime;
                        _unparks++;
                    }
                }
                else if (dynOk && best > park2)
                {
                    m.Entity.SetPhysicsState(false, true);
                    m.Parked = true;
                    _parks++;
                }
            }
            t4 = _watch.Elapsed.TotalMilliseconds;
            double[] part = { t1 - t0, t2 - t1, t3 - t2, t4 - t3 };
            for (int k = 0; k < 4; k++) { _partSum[k] += part[k]; _partWorst[k] = Math.Max(_partWorst[k], part[k]); }
            _checkWorst = Math.Max(_checkWorst, t4);
            _periodChecks++;
            _sweepChangedSum += PhysxStats.SweepChanged;
            _sweepChangedWorst = Math.Max(_sweepChangedWorst, PhysxStats.SweepChanged);
        }

        private static PropertyInfo _missileEntity;

        /// <summary>A missile in flight's position (its Entity, a GameEntity or a WeakGameEntity depending on the game version).</summary>
        private static Vec3? MissilePosition(object missile)
        {
            if (missile == null) return null;
            _missileEntity ??= missile.GetType().GetProperty("Entity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            object v = _missileEntity?.GetValue(missile);
            if (v is GameEntity g) return g.GlobalPosition;
            if (v is WeakGameEntity w && w.IsValid) return w.GlobalPosition;
            return null;
        }

        /// <summary>Statics whose pose really changed (the pose cave's ring): runs of consecutive frames per actor.</summary>
        private void Census()
        {
            if (!PhysxPoseSkip.Active || !PhysxPoseSkip.Recording) return;
            uint idx = PhysxPoseSkip.RingIndex;
            if (idx - _ringRead > PhysxPoseSkip.RingEntries) _ringRead = idx - PhysxPoseSkip.RingEntries;
            IntPtr ring = PhysxPoseSkip.Ring;
            for (; _ringRead != idx; _ringRead++)
            {
                long a = Marshal.ReadInt64(ring + (int)(_ringRead % PhysxPoseSkip.RingEntries) * 8);
                if (_runs.TryGetValue(a, out var r))
                {
                    if (r.Last == _frame) continue;
                    _runs[a] = (_frame, r.Last == _frame - 1 ? r.Run + 1 : 1);
                }
                else _runs[a] = (_frame, 1);
            }
            if (_runs.Count > 20000) foreach (long k in _runs.Where(x => x.Value.Last < _frame - 600).Select(x => x.Key).ToList()) _runs.Remove(k);
        }

        private void Report()
        {
            var classes = _movers.GroupBy(m => m.Class).Select(g => $"{g.Count()} {g.Key} ({g.Count(m => m.Parked)} parked)");
            Log.Info($"mover bodies: {_movers.Count} movers with bodies ({string.Join(", ", classes)}), {_bodyless.Count} still without one, {_gone} gone with their entity so far, {Seen.Count} registered in all; {_parks} parks, {_unparks} unparks in {_checks} checks; " +
                     $"closest anything came to a parked body {(_closest == float.MaxValue ? "-" : _closest.ToString("F0") + " m")} (R {_r:F0} m){(_reachFails > 0 ? $"; PhysX dynamics unread {_reachFails} times" : "")}");
            _closest = float.MaxValue;
            if (_periodChecks > 0)
            {
                string[] names = { "bodyless re-check", "agents/missiles/siege", "PhysX sweep", "movers" };
                Log.Info($"mover bodies check cost: {_periodChecks} checks, mean {_partSum.Sum() / _periodChecks:F2} ms, worst {_checkWorst:F2} ms; " +
                         string.Join(", ", Enumerable.Range(0, 4).Select(k => $"{names[k]} mean {_partSum[k] / _periodChecks:F2} / worst {_partWorst[k]:F2}")) +
                         $"; sweep {PhysxStats.SweepSlots} slots, {PhysxStats.SweepDynamics} dynamics, read again mean {_sweepChangedSum / _periodChecks} / worst {_sweepChangedWorst} " +
                         $"(odd {PhysxStats.SweepOdd}); {_bodyless.Count} bodyless");
                Array.Clear(_partSum, 0, 4); Array.Clear(_partWorst, 0, 4);
                _checkWorst = 0; _periodChecks = 0; _sweepChangedSum = 0; _sweepChangedWorst = 0;
            }
            // Statics moving in 30 frames running now. Only the stepped world's matter (it is the one simulated: a moving static there
            // costs ABP's merge); the agents' worlds (variable-rate, capsules) are counted apart. Grouped by 25 m cell; a cell at a
            // registered mover (parked or not) is known, anything else is UNREGISTERED and listed.
            var moving = _runs.Where(x => x.Value.Run >= 30 && x.Value.Last >= _frame - 2).Select(x => x.Key).Take(2000).ToList();
            IntPtr stepped = SteppedScene();
            int other = 0, unread = 0, simOff = 0;
            var cells = new Dictionary<(int, int), (int N, Vec3 At, string Known)>();
            foreach (long a in moving)
            {
                Vec3? pos = StaticPos(a, out IntPtr sc);
                if (pos == null) { unread++; continue; }
                if (sc != stepped) { other++; continue; }
                if (SimulationDisabled(a)) simOff++;
                var key = ((int)Math.Floor(pos.Value.x / 25f), (int)Math.Floor(pos.Value.y / 25f));
                if (!cells.TryGetValue(key, out var cell))
                {
                    Mover near = _movers.Where(m => m.Entity != null && m.Entity.GetScenePointer() != UIntPtr.Zero).OrderBy(m => (m.Entity.GlobalPosition - pos.Value).LengthSquared).FirstOrDefault();
                    string known = near != null && (near.Entity.GlobalPosition - pos.Value).Length < 30f ? $"{near.Class}{(near.Parked ? ", parked" : "")}" : null;
                    cell = (0, pos.Value, known);
                }
                cells[key] = (cell.N + 1, cell.At, cell.Known);
            }
            var unknownCells = cells.Values.Where(c => c.Known == null).OrderByDescending(c => c.N).ToList();
            var knownCells = cells.Values.Where(c => c.Known != null).ToList();
            Log.Info($"mover bodies census: {moving.Count} static actors moved in 30+ frames running; in the stepped world {cells.Values.Sum(c => c.N)} " +
                     $"({knownCells.Sum(c => c.N)} at registered movers: {string.Join(", ", knownCells.GroupBy(c => c.Known).Select(g => $"{g.Sum(c => c.N)} {g.Key}"))}; " +
                     $"{unknownCells.Sum(c => c.N)} UNREGISTERED in {unknownCells.Count} places{(unknownCells.Count > 0 ? ": " + string.Join(" ", unknownCells.Take(10).Select(c => $"({c.At.x:F0},{c.At.y:F0},{c.At.z:F0}) x{c.N}")) : "")}); " +
                     $"in the agents' worlds {other}; unreadable {unread}; of the stepped world's, {simOff} with simulation disabled (PxActorFlag eDISABLE_SIMULATION: no broadphase box, scene queries only)");
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetFlagsFn(IntPtr actor, IntPtr result);
        private GetFlagsFn _getFlags;
        private IntPtr _flagBuf;

        /// <summary>The actor's PxActorFlags (getActorFlags, slot 12: a leaf writing one byte) has eDISABLE_SIMULATION (1 &lt;&lt; 3).</summary>
        private bool SimulationDisabled(long actor)
        {
            IntPtr px = GetModuleHandle("PhysX_64.dll");
            if (px == IntPtr.Zero) return false;
            _getFlags ??= (GetFlagsFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(px + StaticVt + 12 * 8), typeof(GetFlagsFn));
            if (_flagBuf == IntPtr.Zero) _flagBuf = Marshal.AllocHGlobal(8);
            Marshal.WriteInt64(_flagBuf, 0);
            _getFlags(new IntPtr(actor), _flagBuf);
            return (Marshal.ReadByte(_flagBuf) & 0x08) != 0;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetSceneFn(IntPtr actor);
        private GetSceneFn _getScene;

        /// <summary>The stepped world's PxScene ([[scene+0x588]+0x190]).</summary>
        private IntPtr SteppedScene()
        {
            if (Mission?.Scene == null) return IntPtr.Zero;
            IntPtr scene = new IntPtr((long)Mission.Scene.Pointer.ToUInt64());
            if (!PhysxStats.Readable(scene + 0x588, 8)) return IntPtr.Zero;
            IntPtr world = Marshal.ReadIntPtr(scene + 0x588);
            return PhysxStats.Readable(world + 0x190, 8) ? Marshal.ReadIntPtr(world + 0x190) : IntPtr.Zero;
        }

        private Vec3? StaticPos(long actor, out IntPtr sceneOf)
        {
            sceneOf = IntPtr.Zero;
            if (_getStaticPose == null) return null;
            IntPtr a = new IntPtr(actor);
            if (!PhysxStats.Readable(a, 16)) return null;
            IntPtr px = GetModuleHandle("PhysX_64.dll");
            if (Marshal.ReadInt64(a) != px.ToInt64() + StaticVt) return null;
            _getScene ??= (GetSceneFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(px + StaticVt + 0x30), typeof(GetSceneFn));   // getScene (slot 6)
            sceneOf = _getScene(a);
            _getStaticPose(a, _poseBuf);
            float F(int o) => BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(_poseBuf + o)), 0);
            return new Vec3(F(16), F(20), F(24));
        }

        protected override void OnEndMission()
        {
            if (Instance == this) Instance = null;
            if (!_on) return;
            Report();
            foreach (Mover m in _movers)
                if (m.Parked && m.Entity != null && m.Entity.GetScenePointer() != UIntPtr.Zero) { try { m.Entity.SetPhysicsState(true, true); } catch { } m.Parked = false; }
            foreach (MethodBase m in _patched) try { _harmony.Unpatch(m, HarmonyPatchType.Postfix, _harmony.Id); } catch { }
            _patched.Clear();
            Seen.Clear();
            while (Pending.TryDequeue(out _)) { }
            if (_offThreadInits > 0) Log.Info($"mover bodies: {_offThreadInits} mover inits off the main thread were not registered");
            _on = false;
            Log.Info($"mover bodies: off; {_parks} parks, {_unparks} unparks; every parked body back on");
        }
    }
}
