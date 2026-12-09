using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay
{
    /// <summary>
    /// Our handlers of native's agent callbacks on the main thread (battle_settings worker_marshal, with system_guard).
    /// Native raises some of them on its worker threads -- Mission.OnAgentRemoved from CoreCallbacksGenerated (thread 63
    /// in a 2000-man battle), OnAgentDismount, the item-drop event from SpawnWeaponAsDropFromAgent -- and our handlers
    /// touch Dictionaries and Lists the main thread uses and allocate: the GC / allocator freezes, the heap corruption.
    /// <list type="bullet">
    /// <item>For our behaviours' overrides of OnAgentRemoved, OnEarlyAgentRemoved, OnAgentDeleted, OnAgentDismount,
    /// OnAgentAlarmedStateChanged (the loading thread, after world open), and our OnItemDrop handlers -- the callbacks
    /// the tripwire saw off the main thread, no others -- the
    /// system guard's prefix is this one (<see cref="For"/>). Arriving off the main thread, the call and its arguments go
    /// into a preallocated lock-free ring (<see cref="Capacity"/> cells, a bounded MPMC queue: no allocation, no boxing)
    /// and our handler is skipped there; native's own behaviours run as native has them.</item>
    /// <item>The ring is replayed on the main thread, in order, at the start of the next mission tick (a prefix on
    /// Mission.OnPreTick, after native's WaitTickCompletion). A call arriving on the main thread runs at once, after
    /// anything still queued (one agent's callbacks stay in order).</item>
    /// <item><b>A handler now sees the removal a frame late.</b> By then native has nulled Mission.MainAgent (a dead
    /// player), cleared the agent's Formation, and -- if the agent was deleted too -- its Team and its native side
    /// (Position, IsHuman read freed memory). So the entry captures, on the worker, what our handlers read of the agent:
    /// whether it (and the affector) was the main agent, IsHuman, Position, Team, MountAgent; while it replays,
    /// <see cref="IsMain"/>, <see cref="IsHuman"/>, <see cref="PositionOf"/>, <see cref="TeamOf"/>, <see cref="MountOf"/>
    /// answer with those (live values otherwise). The killing blow and the state are the call's own arguments.</item>
    /// <item>A replayed dismount, alarm or drop whose agent is no longer active (or out of the mission) is skipped;
    /// a replayed removal is bookkeeping and runs. Whatever a replay (or a tick between the removal and the replay) does,
    /// DeadAgentGuard refuses our native calls that would hand a removed agent AI, movement or a team again.</item>
    /// <item>A full ring: the call runs where it came, as before (counted).</item>
    /// </list>
    /// </summary>
    public static class WorkerMarshal
    {
        public const int Capacity = 8192;   // a power of two

        private enum Kind : byte { Removed, Agent, AgentItem, AgentFlag }

        private struct Cell
        {
            public long Seq;
            public Kind Kind;
            public MethodBase Method;
            public object Target;
            public Mission Mission;
            public Agent A, B;
            public AgentState State;
            public KillingBlow Blow;
            public object X;
            public uint Flag;
            public int Cat;
            public bool AMain, BMain, AHuman;
            public Vec3 APos;
            public Team ATeam;
            public Agent AMount;
        }

        private static readonly Cell[] Cells = new Cell[Capacity];
        private static long _enqueue, _dequeue;
        private static int _main = -1;
        private static Action<Mission> _waitTick;
        private static bool _installed;

        public static long Marshaled, Replayed, Overflowed, Dropped;
        private static long _statsShown;
        private static int _statsAt = Environment.TickCount;
        private static int _firstLogged;

        // The entry being replayed (main thread only).
        private static bool _replaying;
        private static Agent _rA, _rB;
        private static bool _rAMain, _rBMain, _rAHuman;
        private static Vec3 _rAPos;
        private static Team _rATeam;
        private static Agent _rAMount;

        /// <summary>Only the callbacks the tripwire saw arrive off the main thread (the 2000-man battle): a replayed build or
        /// mount would act on an agent that may be gone by then, and native never raised those on a worker.</summary>
        private static readonly HashSet<string> Names = new HashSet<string>
        {
            "OnAgentRemoved", "OnEarlyAgentRemoved", "OnAgentDeleted", "OnAgentDismount", "OnItemDrop", "OnAgentAlarmedStateChanged",
        };

        /// <summary>The removal callbacks: their replay is bookkeeping for an agent that is gone, and always runs.</summary>
        private static readonly HashSet<string> Removals = new HashSet<string> { "OnAgentRemoved", "OnEarlyAgentRemoved", "OnAgentDeleted" };

        public static long Stale;

        /// <summary>Whether the calling thread is the game loop's (taken every application tick).</summary>
        public static bool OnMainThread => Thread.CurrentThread.ManagedThreadId == _main;

        /// <summary>A queued callback is being replayed now (main thread).</summary>
        public static bool Replaying => _replaying;

        /// <summary>GameplayHost.ApplyPatches, before the system guard: the replay at the start of the mission tick.</summary>
        public static void Install(Harmony h)
        {
            if (!BattleSettings.WorkerMarshal || !BattleSettings.SystemGuard || h == null || _installed) return;
            for (long i = 0; i < Capacity; i++) Cells[i].Seq = i;
            _main = Thread.CurrentThread.ManagedThreadId;
            MethodInfo wait = AccessTools.Method(typeof(Mission), "WaitTickCompletion");
            MethodInfo pre = AccessTools.Method(typeof(Mission), "OnPreTick");
            if (wait == null || pre == null) { Log.Info("worker marshal: Mission.OnPreTick / WaitTickCompletion not found; off"); return; }
            _waitTick = AccessTools.MethodDelegate<Action<Mission>>(wait);
            h.Patch(pre, prefix: new HarmonyMethod(typeof(WorkerMarshal), nameof(PreTickPrefix)) { priority = Priority.First });
            _installed = true;
            Log.Info($"worker marshal: on ({Capacity} cells)");
        }

        /// <summary>The system guard's prefix for this method, when it is one of the callbacks marshalled (null otherwise).</summary>
        internal static HarmonyMethod For(MethodInfo m)
        {
            if (!_installed || m == null || m.ReturnType != typeof(void) || !Names.Contains(m.Name)) return null;
            ParameterInfo[] p = m.GetParameters();
            string name;
            if (p.Length == 4 && p[0].ParameterType == typeof(Agent) && p[1].ParameterType == typeof(Agent) && p[2].ParameterType == typeof(AgentState) &&
                p[3].ParameterType == typeof(KillingBlow)) name = nameof(RemovedPrefix);
            else if (p.Length == 1 && p[0].ParameterType == typeof(Agent)) name = nameof(AgentPrefix);
            else if (p.Length == 2 && p[0].ParameterType == typeof(Agent) && p[1].ParameterType == typeof(SpawnedItemEntity)) name = nameof(AgentItemPrefix);
            else if (p.Length == 2 && p[0].ParameterType == typeof(Agent) && p[1].ParameterType == typeof(Agent.AIStateFlag)) name = nameof(AgentFlagPrefix);
            else return null;
            if (m.IsStatic) name = "Static" + name;
            return new HarmonyMethod(typeof(WorkerMarshal), name) { priority = Priority.First };
        }

        // ---- the prefixes: main thread -> as the system guard; off it -> queued, skipped there

        private static bool OnMain() => Thread.CurrentThread.ManagedThreadId == _main;

        private static bool RemovedPrefix(object __instance, MethodBase __originalMethod, Agent __0, Agent __1, AgentState __2, KillingBlow __3)
        {
            if (OnMain()) return Main(__instance, __originalMethod);
            return !Enqueue(Kind.Removed, __originalMethod, __instance, __0, __1, __2, __3, null);
        }

        private static bool AgentPrefix(object __instance, MethodBase __originalMethod, Agent __0)
        {
            if (OnMain()) return Main(__instance, __originalMethod);
            return !Enqueue(Kind.Agent, __originalMethod, __instance, __0, null, default, default, null);
        }

        private static bool AgentItemPrefix(object __instance, MethodBase __originalMethod, Agent __0, SpawnedItemEntity __1)
        {
            if (OnMain()) return Main(__instance, __originalMethod);
            return !Enqueue(Kind.AgentItem, __originalMethod, __instance, __0, null, default, default, __1);
        }

        private static bool AgentFlagPrefix(object __instance, MethodBase __originalMethod, Agent __0, Agent.AIStateFlag __1)
        {
            if (OnMain()) return Main(__instance, __originalMethod);
            return !Enqueue(Kind.AgentFlag, __originalMethod, __instance, __0, null, default, default, null, (uint)__1);
        }

        private static bool StaticAgentFlagPrefix(MethodBase __originalMethod, Agent __0, Agent.AIStateFlag __1) => AgentFlagPrefix(null, __originalMethod, __0, __1);

        private static bool StaticAgentPrefix(MethodBase __originalMethod, Agent __0) => AgentPrefix(null, __originalMethod, __0);
        private static bool StaticAgentItemPrefix(MethodBase __originalMethod, Agent __0, SpawnedItemEntity __1) => AgentItemPrefix(null, __originalMethod, __0, __1);
        private static bool StaticRemovedPrefix(MethodBase __originalMethod, Agent __0, Agent __1, AgentState __2, KillingBlow __3) =>
            RemovedPrefix(null, __originalMethod, __0, __1, __2, __3);

        /// <summary>On the main thread: what is queued first (one agent's callbacks in order), then the system guard's rule.</summary>
        private static bool Main(object instance, MethodBase method)
        {
            if (!_replaying && Volatile.Read(ref _enqueue) != _dequeue) Drain(Mission.Current);
            return SystemGuard.Allowed(instance, method);
        }

        /// <summary>A worker's call into the ring (false: the ring is full, the call runs where it came).</summary>
        private static bool Enqueue(Kind kind, MethodBase method, object target, Agent a, Agent b, AgentState state, KillingBlow blow, object x, uint flag = 0)
        {
            long pos = Volatile.Read(ref _enqueue);
            while (true)
            {
                int i = (int)(pos & (Capacity - 1));
                long seq = Volatile.Read(ref Cells[i].Seq);
                long dif = seq - pos;
                if (dif == 0)
                {
                    if (Interlocked.CompareExchange(ref _enqueue, pos + 1, pos) == pos)
                    {
                        ref Cell c = ref Cells[i];
                        c.Kind = kind;
                        c.Method = method;
                        c.Target = target;
                        c.Mission = Mission.Current;
                        c.A = a;
                        c.B = b;
                        c.State = state;
                        c.Blow = blow;
                        c.X = x;
                        c.Flag = flag;
                        c.Cat = CatOf(method);
                        Agent main = c.Mission?.MainAgent;
                        c.AMain = a != null && a == main;
                        c.BMain = b != null && b == main;
                        // What our handlers read of the agent, while it is still the agent native is working on.
                        c.AHuman = a != null && a.IsHuman;
                        c.APos = a != null ? a.Position : Vec3.Zero;
                        c.ATeam = a?.Team;
                        c.AMount = a?.MountAgent;
                        Volatile.Write(ref Cells[i].Seq, pos + 1);
                        Interlocked.Increment(ref Marshaled);
                        Interlocked.Increment(ref QueuedBy[c.Cat]);
                        if (Interlocked.Exchange(ref _firstLogged, 1) == 0)
                            Log.Info($"worker marshal: {method?.DeclaringType?.Name}.{method?.Name} arrived on thread {Thread.CurrentThread.ManagedThreadId}: queued for the main thread (and every such call from now on)");
                        return true;
                    }
                }
                else if (dif < 0)
                {
                    Interlocked.Increment(ref Overflowed);
                    return false;
                }
                pos = Volatile.Read(ref _enqueue);
            }
        }

        /// <summary>GameplayHost.OnApplicationTick: the game loop's thread is the main thread (the module loads on another:
        /// thread 3 at load, 38 from then on in a test run).</summary>
        public static void MainThreadTick() => _main = Thread.CurrentThread.ManagedThreadId;

        private static void PreTickPrefix(Mission __instance)
        {
            _main = Thread.CurrentThread.ManagedThreadId;
            // The counts once a minute while they move (a crashed or quit mission never reaches its end-of-mission line).
            if (Marshaled != _statsShown && Environment.TickCount - _statsAt > 60000)
            {
                _statsShown = Marshaled;
                _statsAt = Environment.TickCount;
                Log.Info("worker marshal: " + Stats);
            }
            if (Volatile.Read(ref _enqueue) == _dequeue) return;
            try { _waitTick(__instance); }   // (native's first step of the tick; it returns at once once the tick is complete)
            catch (Exception) { }
            Drain(__instance);
        }

        /// <summary>Everything queued, in order, on the main thread; entries of another mission are dropped.</summary>
        private static void Drain(Mission mission)
        {
            if (_replaying) return;
            var args4 = new object[4];
            var args2 = new object[2];
            var args1 = new object[1];
            while (true)
            {
                long pos = _dequeue;
                int i = (int)(pos & (Capacity - 1));
                long seq = Volatile.Read(ref Cells[i].Seq);
                if (seq - (pos + 1) < 0) return;   // empty
                Cell c = Cells[i];
                Cells[i].Method = null;
                Cells[i].Target = null;
                Cells[i].Mission = null;
                Cells[i].A = Cells[i].B = Cells[i].AMount = null;
                Cells[i].X = null;
                Cells[i].ATeam = null;
                _dequeue = pos + 1;
                Volatile.Write(ref Cells[i].Seq, pos + Capacity);
                if (c.Mission == null || c.Mission != mission || c.Method == null)
                {
                    Dropped++;
                    continue;
                }
                // A dismount, an alarm or a drop for an agent the mission has let go since: nothing to do for it now, and a
                // handler must not act on it (DeadAgentGuard refuses our native calls on it in any case).
                if (!Removals.Contains(c.Method.Name) && (c.A == null || !c.A.IsActive() || c.A.Mission == null))
                {
                    Stale++;
                    SkippedBy[c.Cat]++;
                    continue;
                }
                _replaying = true;
                _rA = c.A;
                _rB = c.B;
                _rAMain = c.AMain;
                _rBMain = c.BMain;
                _rAHuman = c.AHuman;
                _rAPos = c.APos;
                _rATeam = c.ATeam;
                _rAMount = c.AMount;
                try
                {
                    object[] args;
                    switch (c.Kind)
                    {
                        case Kind.Removed: args = args4; args[0] = c.A; args[1] = c.B; args[2] = c.State; args[3] = c.Blow; break;
                        case Kind.Agent: args = args1; args[0] = c.A; break;
                        case Kind.AgentFlag: args = args2; args[0] = c.A; args[1] = (Agent.AIStateFlag)c.Flag; break;
                        default: args = args2; args[0] = c.A; args[1] = c.X; break;
                    }
                    c.Method.Invoke(c.Method.IsStatic ? null : c.Target, args);   // through the patched method: guarded as ever
                    Replayed++;
                    ReplayedBy[c.Cat]++;
                }
                catch (Exception e)
                {
                    Log.Info($"worker marshal: replaying {c.Method.DeclaringType?.Name}.{c.Method.Name}: {(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}");
                }
                finally
                {
                    _replaying = false;
                    _rA = _rB = _rAMount = null;
                    _rATeam = null;
                }
            }
        }

        // ---- what the handlers read of the agent: the captured values while its call replays

        /// <summary>Whether this agent is (or, for the call replaying now, was when it was made) the main agent.</summary>
        public static bool IsMain(Agent a)
        {
            if (a == null) return false;
            if (_replaying && (a == _rA && _rAMain || a == _rB && _rBMain)) return true;
            return a == Mission.Current?.MainAgent;
        }

        public static bool IsHuman(Agent a) => _replaying && a != null && a == _rA ? _rAHuman : a != null && a.IsHuman;

        public static Vec3 PositionOf(Agent a) => _replaying && a != null && a == _rA ? _rAPos : a.Position;

        public static Team TeamOf(Agent a) => _replaying && a != null && a == _rA ? _rATeam : a?.Team;

        public static Agent MountOf(Agent a) => _replaying && a != null && a == _rA ? _rAMount : a?.MountAgent;

        public static string Stats => $"{Marshaled} queued off the main thread, {Replayed} replayed, {Stale} skipped (agent gone), {Dropped} dropped (mission over), {Overflowed} ran in place (ring full)" +
            $" -- by callback (queued/replayed/skipped): {ByKind()}";

        // Per kind of callback: removals (OnAgentRemoved, OnEarlyAgentRemoved, OnAgentDeleted), dismounts, alarms, drops.
        private static readonly string[] Cats = { "removal", "dismount", "alarm", "drop" };
        private static readonly long[] QueuedBy = new long[4], ReplayedBy = new long[4], SkippedBy = new long[4];

        private static int CatOf(MethodBase m)
        {
            string n = m?.Name;
            return n == "OnAgentDismount" ? 1 : n == "OnAgentAlarmedStateChanged" ? 2 : n == "OnItemDrop" ? 3 : 0;
        }

        private static string ByKind()
        {
            var parts = new List<string>();
            for (int i = 0; i < Cats.Length; i++)
                if (QueuedBy[i] > 0) parts.Add($"{Cats[i]} {QueuedBy[i]}/{ReplayedBy[i]}/{SkippedBy[i]}");
            return parts.Count == 0 ? "none" : string.Join(", ", parts);
        }
    }
}
