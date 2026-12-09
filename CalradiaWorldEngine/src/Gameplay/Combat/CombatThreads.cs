using System;
using System.Threading;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// Which of our model postfixes the engine can reach from its worker threads, and what they may do there. The
    /// managed callbacks marked MBCallback(null, true) run during the parallel agent tick:
    /// <list type="bullet">
    /// <item>Mission.GetDefendCollisionResults reaches DecideCrushedThrough (CrushedThroughPostfix);</item>
    /// <item>Mission.GetAttackCollisionResults reaches CalculatePassiveAttackDamage (PassiveDamagePostfix).</item>
    /// </list>
    /// The rest (UpdateAgentStats, the knock-back / knock-down / dismount / rear decisions in CreateMeleeBlow, the attack
    /// direction) are reached from main-thread callbacks or our own code. On a worker a postfix must not allocate: a GC
    /// started there, while other workers sit in the engine's allocator lock, could not finish (the performance lane's
    /// freeze stacks, 2026-10-25). It must also leave our collections alone: no Dictionary, no LINQ, no strings. It
    /// reads per-agent-index byte snapshots the main thread writes, and counts with Interlocked. Every postfix records,
    /// once, that it ran on a worker; the main tick logs it, so the list above is checked in play.
    /// <para>The worker tripwire (2026-10-25) found more: OnAgentRemoved and Mission.OnItemDrop are called from workers too
    /// (they are queued here and run at the next main tick), and so is UpdateAgentStats on an ammo reload (the man is
    /// marked and refreshed on the main thread, where our stats go back on). The main thread is marked every tick:
    /// OnBehaviorInitialize never ran for this behaviour (it is added after the engine calls it), so 32edcc3's guards
    /// never engaged.</para>
    /// </summary>
    public sealed partial class CombatMechanics
    {
        internal const int PxCrushed = 0, PxPassive = 1, PxStats = 2, PxKnockBack = 3, PxKnockDown = 4, PxDismount = 5, PxRear = 6,
            PxAttackDir = 7, PxAttackFlag = 8;
        private static readonly string[] PostfixNames =
        {
            "DecideCrushedThrough", "CalculatePassiveAttackDamage", "UpdateAgentStats", "DecideAgentKnockedBackByBlow",
            "DecideAgentKnockedDownByBlow", "DecideAgentDismountedByBlow", "DecideMountRearedByBlow", "Agent.GetAttackDirection",
            "Agent.AttackDirectionToMovementFlag",
        };
        private static int _workerSeen, _workerLogged;
        /// <summary>The live instance, for worker-thread postfixes (no Mission behaviour lookup there).</summary>
        private static volatile CombatMechanics _live;

        public override void EarlyStart()
        {
            base.EarlyStart();
            MainThread.Mark();
            _live = this;
        }

        public override void OnRemoveBehavior()
        {
            if (_live == this) _live = null;
            base.OnRemoveBehavior();
        }

        /// <summary>True when this postfix runs off the main thread (and records it once, allocation-free).</summary>
        internal static bool OnWorker(int postfix)
        {
            if (!MainThread.IsWorker) return false;
            int bit = 1 << postfix, seen;
            while (((seen = _workerSeen) & bit) == 0 && Interlocked.CompareExchange(ref _workerSeen, seen | bit, seen) != seen) { }
            return true;
        }

        /// <summary>Main tick: a line for each postfix newly seen on a worker.</summary>
        private static void LogWorkerSeen()
        {
            int seen = _workerSeen;
            if (seen == _workerLogged) return;
            for (int i = 0; i < PostfixNames.Length; i++)
                if ((seen & (1 << i)) != 0 && (_workerLogged & (1 << i)) == 0)
                    Log.Info($"combat: postfix {PostfixNames[i]} runs on a worker thread (allocation-free path)");
            _workerLogged = seen;
        }

        // ---------------------------------------------------------------- callbacks from workers, run on the main thread

        private struct Deferred
        {
            public int Kind;   // 0 OnAgentRemoved, 1 OnItemDrop
            public Agent Agent, Affector;
            public AgentState State;
            public KillingBlow Blow;
            public SpawnedItemEntity Item;
        }

        private readonly DeferQueue<Deferred> _deferred = new DeferQueue<Deferred>();
        public int DeferredRemovals, DeferredDrops, WorkerStatRefreshes;
        // Agents whose stats native recomputed on a worker (an ammo reload): refreshed on the main thread (by index).
        private Agent[] _restat = new Agent[0];

        /// <summary>Main tick, first thing: what workers queued, then the stat refreshes they asked for.</summary>
        private void DrainWorkerWork()
        {
            MainThread.Mark();
            _live = this;
            int n = _deferred.Take(out Deferred[] items);
            for (int i = 0; i < n; i++)
            {
                try
                {
                    if (items[i].Kind == 0) { DeferredRemovals++; AgentRemovedMain(items[i].Agent, items[i].Affector, items[i].State, items[i].Blow); }
                    else { DeferredDrops++; OnItemDropMain(items[i].Agent, items[i].Item); }
                }
                catch (Exception e)
                {
                    if (_failures++ < 5) Log.Info($"combat: a deferred callback failed: {e.GetType().Name}: {e.Message}");
                }
            }
            _deferred.Done(n);
            Agent[] restat = _restat;
            for (int i = 0; i < restat.Length; i++)
            {
                Agent a = restat[i];
                if (a == null) continue;
                restat[i] = null;
                if (a.IsActive()) { WorkerStatRefreshes++; Queue(a); }
            }
        }

        /// <summary>Main thread: room in the restat array for this agent's index.</summary>
        private void EnsureRestat(Agent a)
        {
            int i = a.Index;
            if (i < _restat.Length || i < 0) return;
            var grown = new Agent[Math.Max(i + 1, _restat.Length * 2 + 64)];
            Array.Copy(_restat, grown, _restat.Length);
            _restat = grown;
        }

        /// <summary>Worker: ask the main thread to refresh this man's stats (no allocation; skipped if his index has no
        /// room yet).</summary>
        private void RestatLater(Agent a)
        {
            Agent[] restat = _restat;
            int i = a.Index;
            if (i >= 0 && i < restat.Length) restat[i] = a;
        }

        // Main-thread snapshot for the worker-thread passive-damage postfix: 1 = braced (by agent index).
        private volatile byte[] _braced = new byte[0];

        private void MarkBraced(Agent a, bool braced)
        {
            int i = a.Index;
            if (i < 0) return;
            byte[] snap = _braced;
            if (i >= snap.Length)
            {
                if (!braced) return;
                var grown = new byte[Math.Max(i + 1, snap.Length * 2 + 64)];
                Array.Copy(snap, grown, snap.Length);
                _braced = snap = grown;   // (a new array, swapped whole: a worker sees the old one or the new one)
            }
            snap[i] = (byte)(braced ? 1 : 0);
        }

        private bool BracedSnapshot(Agent a)
        {
            byte[] snap = _braced;
            int i = a.Index;
            return i >= 0 && i < snap.Length && snap[i] != 0;
        }
    }
}
