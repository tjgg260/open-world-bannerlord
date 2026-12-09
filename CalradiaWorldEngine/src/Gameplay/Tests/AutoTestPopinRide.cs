using System.Collections.Generic;
using System.Diagnostics;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using PopLog = CalradiaWorldEngine.Gameplay.PopIn.PopLog;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:popin_ride (R-129; the audit's popin 3 / tests 1): the pop-in gate's count per kind of thing on a ride. Run with set:pop_gate_log=1, e.g.
        /// "livingnew town_V1 1 12 play:popin_ride set:pop_gate_log=1". The rider canters the R1 loop (Sargot's gate, village_V6_2, village_V1_1, back), as
        /// the ride tours carry him; nothing else is placed or forced. Every spawner and despawner the gate is wired to reports to PopLog; at the end the
        /// word records, kind by kind, the spawns, the despawns, how many were seen (in view, at least 4 px) and faded, and the POPs, and what the gate cost
        /// a frame. It checks that the gate met several kinds (so a "0 POP" means something) and that it cost under 0.5 ms a frame; the POPs are the
        /// measurement, not judged here.
        /// </summary>
        private IEnumerable<float> PopinRide()
        {
            Check(PopLog.On, "the pop-in gate is on (pop_gate_log=1)");
            if (!PopLog.On) yield break;
            var line = new List<Vec2>();
            foreach (string id in new[] { "town_V1", "village_V6_2", "village_V1_1", "town_V1" })
            {
                Settlement s = Settlement.Find(id);
                if (s == null) { Record($"  no {id} in this campaign: the loop goes on without it"); continue; }
                line.Add(LivingWorld.MapToScene(s.GatePosition.ToVec2()));
            }
            Check(line.Count >= 3, $"the R1 loop has its stops: {line.Count}");
            if (line.Count < 3) yield break;
            PopLog.ResetTally();
            long frames0 = World.FrameGovernor.Frames;
            var wall = Stopwatch.StartNew();
            foreach (float w in Glide(line, Canter, () => false, 900f)) yield return w;
            long frames = World.FrameGovernor.Frames - frames0;
            double ms = PopLog.SpentTicks * 1000.0 / Stopwatch.Frequency;
            string table = PopLog.Tally.Table(PopLog.Kinds);
            foreach (string row in table.Split('\n')) { Record("  popgate table: " + row); Log.Info("popgate table: " + row); }
            double perFrame = frames > 0 ? ms / frames : -1;
            Record($"  the gate's cost on the ride: {ms:F1} ms in {PopLog.Tally.Events} events over {frames} frames and {wall.Elapsed.TotalSeconds:F0} s = {perFrame:F3} ms a frame, the worst event {PopLog.WorstMs:F2} ms");
            Check(PopLog.Tally.Kinds >= 6, $"the gate met {PopLog.Tally.Kinds} kinds of thing on the ride (of {PopLog.Kinds.Length} wired)");
            Check(frames > 0 && perFrame < 0.5, $"the gate costs under 0.5 ms a frame: {perFrame:F3} ms");
            Check(WorldRunning(), "world running");
        }
    }
}
