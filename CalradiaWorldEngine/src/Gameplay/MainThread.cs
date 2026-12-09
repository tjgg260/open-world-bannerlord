using System;
using System.Threading;

namespace CalradiaWorldEngine.Gameplay
{
    /// <summary>
    /// The game's main thread as the mission sees it, and a queue that carries work from the engine's worker threads to
    /// it. The engine calls some mission callbacks from the parallel agent tick: OnAgentRemoved, OnAgentDismount,
    /// Mission.OnItemDrop, and UpdateAgentStats from an ammo reload (the worker tripwire, 2026-10-25). Code there must not
    /// allocate or touch shared collections; it queues and returns. Behaviours mark the thread in OnMissionTick (and at
    /// registration). Note: a behaviour added in SubModule.OnMissionBehaviorInitialize never gets OnBehaviorInitialize,
    /// which the engine calls just before (Mission.Initialize); use EarlyStart or AfterStart.
    /// </summary>
    internal static class MainThread
    {
        private static int _id = -1;

        /// <summary>Called on the main thread (each mission tick).</summary>
        public static void Mark() => _id = Thread.CurrentThread.ManagedThreadId;

        /// <summary>True on the main thread (false until the first Mark). For a patch applied at start-up: the module loads
        /// on another thread than the game loop's (thread 3 at load, 38 from then on in a test run -- the worker tripwire),
        /// so a thread id taken when the patch goes in is not the main thread.</summary>
        public static bool IsMain
        {
            get
            {
                int id = _id;
                return id >= 0 && Thread.CurrentThread.ManagedThreadId == id;
            }
        }

        /// <summary>True off the main thread (false until the first Mark).</summary>
        public static bool IsWorker
        {
            get
            {
                int id = _id;
                return id >= 0 && Thread.CurrentThread.ManagedThreadId != id;
            }
        }
    }

    /// <summary>Items queued from any thread, drained on the main thread. Adding doesn't allocate while the array has
    /// room (it starts at 256 and doubles under the lock when full).</summary>
    internal sealed class DeferQueue<T>
    {
        private readonly object _lock = new object();
        private T[] _in = new T[256], _out = new T[256];
        private int _count;

        public void Add(T item)
        {
            lock (_lock)
            {
                if (_count == _in.Length) Array.Resize(ref _in, _count * 2);
                _in[_count++] = item;
            }
        }

        /// <summary>Main thread: takes everything queued so far; call Done(n) when finished with the items.</summary>
        public int Take(out T[] items)
        {
            int n;
            lock (_lock)
            {
                T[] t = _in; _in = _out; _out = t;
                n = _count;
                _count = 0;
            }
            items = _out;
            return n;
        }

        public void Done(int n)
        {
            if (n > 0) Array.Clear(_out, 0, n);   // (lets the agents go)
        }
    }
}
