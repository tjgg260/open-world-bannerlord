using System;
using System.IO;
using System.Threading;
using CalradiaWorldEngine.Gameplay.Playtest;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>snap_poll_worker (R-121 D054): the playtest snapshot's request file is looked for off the main thread.</summary>
    public class FilePollTests
    {
        [Fact]
        public void A_yes_is_seen_once_and_reading_it_runs_no_check()
        {
            int checks = 0;
            bool answer = false;
            var p = new FilePoll(() => { checks++; return answer; }, 0);
            Assert.False(p.TakeSeen());
            Assert.Equal(0, checks);          // the main thread's read never asks the file system
            p.Poll();
            Assert.False(p.TakeSeen());
            answer = true;
            p.Poll();
            answer = false;
            Assert.True(p.TakeSeen());
            Assert.False(p.TakeSeen());       // once per request
            Assert.Equal(2, checks);
            Assert.Equal(2, p.Polls);
        }

        [Fact]
        public void A_check_that_throws_is_reported_and_polling_goes_on()
        {
            int n = 0;
            var p = new FilePoll(() => { if (++n == 1) throw new IOException("locked"); return true; }, 0);
            p.Poll();
            Assert.False(p.TakeSeen());
            Assert.Equal("IOException: locked", p.TakeError());
            Assert.Null(p.TakeError());
            p.Poll();
            Assert.True(p.TakeSeen());
        }

        [Fact]
        public void A_stalled_check_is_skipped_not_queued()
        {
            using (var gate = new ManualResetEventSlim(false))
            using (var entered = new ManualResetEventSlim(false))
            {
                int checks = 0;
                var p = new FilePoll(() => { Interlocked.Increment(ref checks); entered.Set(); gate.Wait(5000); return true; }, 0);
                var t = new Thread(p.Poll);
                t.Start();
                Assert.True(entered.Wait(5000));
                p.Poll();                     // due while the first is stuck in its file call
                Assert.Equal(1, p.Overlaps);
                gate.Set();
                t.Join();
                Assert.Equal(1, checks);
                Assert.True(p.TakeSeen());
            }
        }

        [Fact]
        public void The_timer_polls_on_its_own()
        {
            using (var seen = new ManualResetEventSlim(false))
            using (var p = new FilePoll(() => { seen.Set(); return true; }, 10))
            {
                Assert.True(seen.Wait(5000));
                Assert.True(SpinWait.SpinUntil(p.TakeSeen, 5000));
            }
        }

        /// <summary>With the switch on, the tick returns before the main-thread File.Exists: a merge that moves the branch below it
        /// would bring back the 673 ms wait.</summary>
        [Fact]
        public void The_switch_comes_before_the_main_thread_file_check()
        {
            string src = null;
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null && src == null; d = d.Parent)
            {
                string f = Path.Combine(d.FullName, "CalradiaWorldEngine", "src", "Gameplay", "Playtest", "PlaytestSnap.cs");
                if (File.Exists(f)) src = File.ReadAllText(f);
            }
            Assert.NotNull(src);
            int tick = src.IndexOf("public override void OnMissionTick", StringComparison.Ordinal);
            int sw = src.IndexOf("BattleSettings.SnapPollWorker", tick, StringComparison.Ordinal);
            int exists = src.IndexOf("File.Exists(RequestFile)", tick, StringComparison.Ordinal);
            Assert.True(tick >= 0 && sw > tick && exists > sw, $"tick {tick}, switch {sw}, File.Exists {exists}");
        }
    }
}
