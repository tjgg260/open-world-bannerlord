using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using CalradiaWorldEngine.Gameplay.Tests;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>D055 c: autotest_result.txt written off the main thread (ResultFileWriter, autotest_result_writer).</summary>
    public class ResultFileWriterTests
    {
        [Fact]
        public void Lines_posted_while_a_write_runs_are_folded_into_one_later_write()
        {
            var writes = new List<string[]>();
            var jobs = new Queue<Action>();
            var w = new ResultFileWriter(s => writes.Add(s), a => jobs.Enqueue(a));   // the job runs only when the test says
            w.Post(new[] { "a" });
            w.Post(new[] { "a", "b" });
            w.Post(new[] { "a", "b", "c" });
            Assert.Single(jobs);                  // one job, not three
            jobs.Dequeue()();
            Assert.Single(writes);
            Assert.Equal(new[] { "a", "b", "c" }, writes[0]);   // the newest snapshot
            Assert.Equal(2, w.Folded);
        }

        [Fact]
        public void Post_never_waits_for_a_stalled_write()
        {
            var release = new ManualResetEventSlim(false);
            var w = new ResultFileWriter(s => release.Wait(5000));
            var t = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 50; i++) w.Post(new[] { "line " + i });
            Assert.True(t.ElapsedMilliseconds < 500, $"posts took {t.ElapsedMilliseconds} ms");
            release.Set();
        }

        [Fact]
        public void The_done_line_is_written_last_after_the_write_in_progress()
        {
            var order = new List<string>();
            var started = new ManualResetEventSlim(false);
            var release = new ManualResetEventSlim(false);
            var w = new ResultFileWriter(s =>
            {
                if (s[s.Length - 1] == "slow") { started.Set(); release.Wait(5000); }
                lock (order) order.Add(s[s.Length - 1]);
            });
            w.Post(new[] { "slow" });
            Assert.True(started.Wait(5000));
            w.Post(new[] { "slow", "never" });       // superseded by the final list: not written on its own
            new Thread(() => { Thread.Sleep(100); release.Set(); }).Start();
            Assert.True(w.Flush(new[] { "slow", "never", "AUTOTEST DONE" }));
            Assert.Equal(new[] { "slow", "AUTOTEST DONE" }, order);
        }

        [Fact]
        public void A_failing_write_is_counted_not_thrown()
        {
            var w = new ResultFileWriter(s => throw new IOException("locked"), a => a());
            w.Post(new[] { "a" });
            Assert.True(w.Flush(new[] { "a", "AUTOTEST DONE" }));
            Assert.Equal(2, w.Failed);
            Assert.Equal(0, w.Writes);
        }

        [Fact]
        public void A_snapshot_is_a_copy_later_adds_do_not_change_it()
        {
            string[] got = null;
            var list = new List<string> { "a" };
            var jobs = new Queue<Action>();
            var w = new ResultFileWriter(s => got = s, a => jobs.Enqueue(a));
            w.Post(list);
            list.Add("b");
            jobs.Dequeue()();
            Assert.Equal(new[] { "a" }, got);
        }
    }
}
