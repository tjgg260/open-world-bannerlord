using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// D055 c (light-4, R-121; switch autotest_result_writer): autotest_result.txt written off the main thread. The tests rewrote
    /// the whole file with File.WriteAllLines on the main thread at every result line; in run 20261123_120818 one such write
    /// stalled 4,615 ms (between "ridetour: 2521 m, leg 3/3" at 12:07:09.061 and the next line at 13.646), and the ride counted
    /// its own harness as the game's worst frame. Here a line posts a snapshot of the list; one pool-thread job writes the
    /// newest snapshot (snapshots posted while it writes are folded into the next write, never queued), and the last line
    /// ("AUTOTEST DONE") waits for that job and writes on the caller's thread, so the runner never reads DONE before the lines
    /// above it. Lines lost if the game dies between a post and its write are still in cwe_log.txt (every line is logged).
    /// No game code reads the file: test output only.
    /// </summary>
    internal sealed class ResultFileWriter
    {
        private readonly Action<string[]> _write;
        private readonly Action<Action> _run;
        private readonly object _gate = new object();
        private string[] _pending;
        private bool _running;

        /// <summary>Writes done, snapshots folded into a later write, writes that threw.</summary>
        public int Writes, Folded, Failed;

        /// <param name="write">Writes one snapshot (the file write; tests pass their own).</param>
        /// <param name="run">Runs the writer job (the thread pool; tests pass their own).</param>
        public ResultFileWriter(Action<string[]> write, Action<Action> run = null)
        {
            _write = write;
            _run = run ?? (a => ThreadPool.QueueUserWorkItem(_ => a()));
        }

        /// <summary>The newest result list, to be written soon; returns at once.</summary>
        public void Post(IReadOnlyList<string> lines)
        {
            string[] snap = Snapshot(lines);
            lock (_gate)
            {
                if (_pending != null) Folded++;
                _pending = snap;
                if (_running) return;
                _running = true;
            }
            _run(Drain);
        }

        /// <summary>The final list: waits up to timeoutMs for a write in progress, drops any snapshot not yet written (this one
        /// holds it), then writes on the caller's thread. False when the wait timed out (written anyway).</summary>
        public bool Flush(IReadOnlyList<string> lines, int timeoutMs = 10000)
        {
            string[] snap = Snapshot(lines);
            bool waited = true;
            lock (_gate)
            {
                if (_pending != null) { Folded++; _pending = null; }
                long end = Environment.TickCount + timeoutMs;
                while (_running)
                {
                    int left = (int)(end - Environment.TickCount);
                    if (left <= 0 || !Monitor.Wait(_gate, left)) { waited = !_running; break; }
                }
            }
            WriteOne(snap);
            return waited;
        }

        private void Drain()
        {
            while (true)
            {
                string[] s;
                lock (_gate)
                {
                    s = _pending;
                    _pending = null;
                    if (s == null)
                    {
                        _running = false;
                        Monitor.PulseAll(_gate);
                        return;
                    }
                }
                WriteOne(s);
            }
        }

        private void WriteOne(string[] s)
        {
            try { _write(s); Interlocked.Increment(ref Writes); }
            catch (IOException) { Interlocked.Increment(ref Failed); }
            catch (UnauthorizedAccessException) { Interlocked.Increment(ref Failed); }
        }

        private static string[] Snapshot(IReadOnlyList<string> lines)
        {
            var a = new string[lines.Count];
            for (int i = 0; i < a.Length; i++) a[i] = lines[i];
            return a;
        }

        /// <summary>The module's autotest_result.txt.</summary>
        public static readonly ResultFileWriter File_ =
            new ResultFileWriter(l => File.WriteAllLines(Path.Combine(ModulePaths.Own, "autotest_result.txt"), l));

        /// <summary>Writes the module's result file: off the main thread when autotest_result_writer is on (the DONE line on the
        /// caller's), else at once on the caller's thread, as before.</summary>
        public static void Write(List<string> lines)
        {
            bool done = lines.Count > 0 && lines[lines.Count - 1] == "AUTOTEST DONE";
            if (!BattleSettings.AutotestResultWriter)
            {
                try { File.WriteAllLines(Path.Combine(ModulePaths.Own, "autotest_result.txt"), lines); }
                catch (IOException) { }
                return;
            }
            if (done)
            {
                bool ok = File_.Flush(lines);
                Log.Info($"autotest: result file written off the main thread {File_.Writes} times ({File_.Folded} folded, {File_.Failed} failed)" +
                         (ok ? "" : "; the last background write was still running after 10 s"));
            }
            else File_.Post(lines);
        }
    }
}
