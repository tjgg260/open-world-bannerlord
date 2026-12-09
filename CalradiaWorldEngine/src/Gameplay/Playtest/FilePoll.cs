using System;
using System.Threading;

namespace CalradiaWorldEngine.Gameplay.Playtest
{
    /// <summary>
    /// snap_poll_worker (R-121 D054, light-4): a file check that runs on a pool thread, never on the main thread. The worker
    /// asks <c>check</c> every <c>periodMs</c>; when it answers yes the main thread finds out with <see cref="TakeSeen"/>, which
    /// touches no file. Run 20261123_103533 (10:34:46.427, "long frame 697 ms ... PlaytestSnap 673 ms") had the main thread
    /// wait 673 ms in the half-second File.Exists for snap_request.txt while the machine's file calls stalled; no snapshot was
    /// taken. Plain .NET: the tests run it without the game.
    /// </summary>
    public sealed class FilePoll : IDisposable
    {
        private readonly Func<bool> _check;
        private readonly Timer _timer;
        private int _seen, _busy, _polls, _overlaps;
        private string _error;

        /// <summary>Starts polling at once. <paramref name="periodMs"/> 0 or less makes a poll that only <see cref="Poll"/> drives (tests).</summary>
        public FilePoll(Func<bool> check, int periodMs)
        {
            _check = check ?? throw new ArgumentNullException(nameof(check));
            if (periodMs > 0) _timer = new Timer(_ => Poll(), null, periodMs, periodMs);
        }

        /// <summary>One check, on the caller's thread (the timer's pool thread in the game). A check still running when the next
        /// is due is skipped, not queued: a stalled file call never piles up threads.</summary>
        public void Poll()
        {
            if (Interlocked.Exchange(ref _busy, 1) != 0) { Interlocked.Increment(ref _overlaps); return; }
            try
            {
                Interlocked.Increment(ref _polls);
                if (_check()) Volatile.Write(ref _seen, 1);
            }
            catch (Exception e) { Volatile.Write(ref _error, e.GetType().Name + ": " + e.Message); }
            finally { Volatile.Write(ref _busy, 0); }
        }

        /// <summary>Main thread: true once for each time the check said yes since the last call. No file access.</summary>
        public bool TakeSeen() => Interlocked.Exchange(ref _seen, 0) != 0;

        /// <summary>The last check's exception, cleared by reading it (for the log, on the main thread).</summary>
        public string TakeError() => Interlocked.Exchange(ref _error, null);

        public int Polls => Volatile.Read(ref _polls);
        public int Overlaps => Volatile.Read(ref _overlaps);

        public void Dispose() => _timer?.Dispose();
    }
}
