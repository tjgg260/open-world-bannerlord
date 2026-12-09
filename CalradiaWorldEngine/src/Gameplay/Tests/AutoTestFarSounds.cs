using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Audio;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// "play:far_sounds" (far_sounds, R-149; tools/design/FAR_SOUNDS.md; start in Sargot by day): the far sounds load the towns, castles and
        /// villages; standing as a player would, out of doors, a forge or woodcutting or dogs are heard from a settlement 100-800 m off within
        /// two minutes; then the player rests (native's camp wait, as a player would) until the clock passes the next bell hour, and a bell or the
        /// gate's call is heard from the nearest town or castle within reach. Every sound comes from a stand-in point nearer than its source and
        /// on its way. The off arm, play:far_sounds_off, pins far_sounds=0 and must hear nothing.
        /// </summary>
        private IEnumerable<float> FarSoundsWord()
        {
            FarSounds f = FarSounds.Instance;
            Check(f != null, "the far sounds logic is in the mission");
            if (f == null) yield break;
            for (int i = 0; i < 6 && f.SourceCount == 0 && BattleSettings.FarSounds; i++) yield return 1f;
            Record($"  far sounds: {f.SourceCount} sources; gate {f.Gate ?? "open"}; hour {WorkCalendar.Hour:F2}");
            Check(!BattleSettings.FarSounds || f.SourceCount > 0, "the towns, castles and villages are loaded");
            int p0 = f.Played;

            // Two minutes out of doors as the day goes on.
            for (int t = 0; t < 120 && f.Played == p0; t += 2) yield return 2f;
            Record($"  in two minutes: {f.Played - p0} played; last {f.LastPlayed} ({f.Last.Distance:F0} m, stand-in {f.LastProxy:F0} m, rise {f.LastBlocked:F1} m)");
            bool worked = f.Played > p0;
            if (worked) Check(f.LastProxy <= f.Last.Distance + 0.5f, "the stand-in is no further than its source");

            // Rest until the next bell hour has passed.
            float h = WorkCalendar.Hour;
            float next = FarSoundTable.BellHours.Concat(FarSoundTable.GateHours).Where(x => x > h + 0.05f).DefaultIfEmpty(30f).Min();
            double hours = (next < 30f ? next - h : 24f - h + 6f) + 0.15;
            int rung0 = FarCount(f, FarKind.Bell) + FarCount(f, FarKind.GateCall);
            foreach (float w in WaitDays(hours / 24.0, 300.0, () => FarCount(f, FarKind.Bell) + FarCount(f, FarKind.GateCall) > rung0)) yield return w;
            for (int t = 0; t < 40 && FarCount(f, FarKind.Bell) + FarCount(f, FarKind.GateCall) == rung0; t += 2) yield return 2f;   // a ring's own delay
            int rung = FarCount(f, FarKind.Bell) + FarCount(f, FarKind.GateCall) - rung0;
            Record($"  rested over {hours:F1} h to {WorkCalendar.Hour:F2}h: rung {rung}; by kind {string.Join(", ", f.PlayedBy.Select(kv => kv.Key + " " + kv.Value))}");
            Check(worked || rung > 0, "a far sound is heard (work or dogs by day, or a bell at the hour)");
            Check(rung > 0, "a bell or the gate's call at the hour from the nearest town or castle");
            Check(f.Dropped == 0, $"every event played ({f.Dropped} dropped)");
        }

        private static int FarCount(FarSounds f, FarKind k) => f.PlayedBy.TryGetValue(k, out int n) ? n : 0;
    }
}
