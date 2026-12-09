using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// "play:evening" / "play:evening_off" (D161; start in Sargot at 17.5 h with the hours running: "livingnew town_V1 1 17.5 hourflow play:evening realpace"; VOID outside 17-20 h). Nothing is forced: the
        /// player stands in the town's middle for three minutes and the evening does what it does. Asks:
        ///  1. Do people go home by themselves (8 or more, some where the player sees them), and do some stop to talk first?
        ///  2. The idle share within 100 m, sampled every 5 s as R-157 counts it (under 0.2 m/s, on no object), with AliveBusy's
        ///     activities not idle: under 20% with evening_life on. The off arm records the same numbers.
        ///  3. Is anyone left (the evening's few: the town is not emptied before dark)?
        ///  4. A picture of the square from eye height (evening_square.png).
        /// </summary>
        private IEnumerable<float> EveningWord()
        {
            Agent me = _world.MainAgent;
            bool on = BattleSettings.EveningLife;
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            Check(centre.IsValid, $"{town.Name}'s centre is known");
            if (!centre.IsValid || me == null) yield break;
            foreach (float w in Glide(new List<Vec2> { me.Position.AsVec2, centre }, 6f, () => false, 120f, 1)) yield return w;
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            int hid0 = EveningLife.SentHidden, vis0 = EveningLife.SentVisible, talks0 = EveningLife.TalksBegun, done0 = EveningLife.TalksDone;
            float hour0 = WorkCalendar.Hour;
            Record($"  evening_life {(on ? 1 : 0)}, hour {hour0:F1} in {town.Name}");
            // The word asks about the evening only (vc16 run 20261202_143732 held hour 9, with no hourflow: evening life never had a
            // window). Outside 17-20 h it is VOID: it records, but neither passes nor fails. Start with "... 17.5 hourflow play:evening".
            bool inWindow = hour0 >= EveningRules.Start && hour0 < EveningRules.Full;
            if (!inWindow) Record($"  evening: VOID, hour {hour0:F1} is outside {EveningRules.Start}-{EveningRules.Full} h (load at 17.5 with hourflow)");

            int seen = 0, idle = 0, busy = 0, samples = 0;
            var near = new MBList<Agent>();
            for (int t = 0; t < 180; t += 5)
            {
                yield return 5f;
                near.Clear();
                _world.GetNearbyAgents(_world.MainAgent.Position.AsVec2, 100f, near);
                foreach (Agent a in near)
                {
                    if (!a.IsActive() || !a.IsHuman || a.IsPlayerControlled || a.HasMount) continue;
                    seen++;
                    bool still = a.MovementVelocity.Length < 0.2f && a.CurrentlyUsedGameObject == null;
                    if (still && AliveBusy.Is(a)) { busy++; continue; }
                    if (still) idle++;
                }
                samples++;
            }
            int hid = EveningLife.SentHidden - hid0, vis = EveningLife.SentVisible - vis0, talks = EveningLife.TalksBegun - talks0, done = EveningLife.TalksDone - done0;
            float share = seen > 0 ? (float)idle / seen : 0f;
            Record($"  evening: home out of sight {hid}, in sight {vis}, talks begun {talks} (done {done}), workers taken {EveningLife.WorkersTaken}; " +
                   $"share wanted {EveningLife.LastShare:F2}, cast outdoors {EveningLife.LastPresent}, away {EveningLife.LastAway}");
            Record($"  idle: {idle} of {seen} seen within 100 m stood idle ({share * 100f:F0}%), {busy} busy at something, over {samples} samples");
            if (on && inWindow)
            {
                Check(hid + vis >= 8, $"people go home by themselves ({hid + vis}: {hid} out of sight, {vis} in sight)");
                Check(vis >= 1, $"some go home where the player sees them ({vis})");
                Check(talks >= 1, $"some stop for a talk on the way ({talks})");
                Check(share < 0.2f, $"under 20% stand idle ({share * 100f:F0}% of {seen})");
                Check(EveningLife.LastPresent >= 1, $"the evening's few are still about ({EveningLife.LastPresent})");
            }
            Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(WorldData.Root, "screens", $"evening_square{(on ? "" : "_off")}.png"));
            yield return 1f;
            Check(WorldRunning(), "world running");
        }
    }
}
