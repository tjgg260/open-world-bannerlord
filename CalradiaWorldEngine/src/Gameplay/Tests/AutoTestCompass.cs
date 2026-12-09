using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Compass;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Weather;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.CampaignSystem;
using static TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// "play:compass" / "compass_off" (R-95, tools/design/COMPASS.md; the word turns compass_hud and compass_unsure on itself, in-process (Pin): the view is always made and builds the strip when the switch is on
        /// ; held off by compass_off). The player stands in the open world, nothing moved:
        /// 1. the strip is on screen and drawing (CompassView made, CompassState.Visible, frames drawn);
        /// 2. its heading follows the player's own facing (within 5 degrees), over three samples;
        /// 3. the sun's mark stands at WorldClock's sun bearing at 09:00, 12:00 and 17:00, and is not drawn at midnight (a diagnostic hour, clear weather forced;
        ///    skipped when the world's own weather is not clear);
        /// 4. D12: a storm (forced event) lifts the target wander to 30 degrees (unless a road or a fix caps it) and the eased amplitude follows it to over 20 and
        ///    the strip is inked dotted; the error stays within the amplitude and does wander; clear again, the amplitude comes back under 5.
        /// "compass_off" holds compass_hud off: the first check must fail (a check that passes with its switch off proves nothing).
        /// A shot of the strip at a named place and the frame pair are separate (shots / frameab words), not part of this one.
        /// </summary>
        private IEnumerable<float> CompassTest()
        {
            CompassView view = CompassView.Instance;   // (always made; the strip itself builds once compass_hud is on)
            Record($"  compass_hud {BattleSettings.CompassHud}, compass_unsure {BattleSettings.CompassUnsure} (pinned on below); the view {(view != null ? "is present" : "is ABSENT")}; atlas {(CompassArt.Atlas != null ? "loaded" : "NOT loaded: " + CompassArt.LastError)}");
            Pin("compass_hud", TurnOn("compass_hud"));   // (compass_off holds it off: no strip, the first check must fail)
            Pin("compass_unsure", "1");
            CampaignTicker.ForcedHour = 12f;
            ForcedWorld(true);
            yield return 3f;
            Check(view != null && CompassState.Visible && CompassState.Frames > 0, $"the strip is on screen and drawing ({CompassState.Frames} frames, visible {CompassState.Visible})");
            if (view == null || CompassState.Frames == 0)
            {
                ForcedWorld(true, true);
                CampaignTicker.ForcedHour = -1f;
                yield break;
            }

            // 2. The heading is where the player faces.
            int agree = 0;
            for (int i = 0; i < 3; i++)
            {
                Agent me = _world.MainAgent;
                float facing = CompassRules.HeadingOf(me.LookDirection.x, me.LookDirection.y);
                float d = Math.Abs(CompassRules.Wrap180(CompassState.Heading - facing));
                Record($"  sample {i + 1}: strip heading {CompassState.Heading:F1}, the player's look {facing:F1} (off {d:F1})");
                if (d <= 5f) agree++;
                yield return 1.5f;
            }
            Check(agree >= 2, $"the strip's heading follows the player's own facing ({agree} of 3 samples within 5 degrees)");

            // 3. The sun's mark at the sky's own bearing.
            bool worldClear = WorldWeather.Current == WorldWeather.Kind.Clear;
            foreach (float hour in new[] { 9f, 12f, 17f })
            {
                CampaignTicker.ForcedHour = hour;
                yield return 2.5f;
                WorldClock.Sky s = WorldClock.Now();
                if (!worldClear) { Record($"  {hour:F0}:00: the world's own weather is not clear: the sun mark is not asserted"); continue; }
                Check(CompassState.SunUp && Math.Abs(CompassRules.Wrap180(CompassState.SunBearing - s.SunBearing)) < 0.5f,
                    $"at {hour:F0}:00 the sun mark stands at {CompassState.SunBearing:F1} (the sky's {s.SunBearing:F1}, {s.SunElevation:F0} degrees up; drawn {CompassState.SunUp})");
            }
            CampaignTicker.ForcedHour = 0f;
            yield return 2.5f;
            Check(!CompassState.SunUp, $"at midnight no sun is drawn (drawn {CompassState.SunUp})");

            // 4. D12: a storm makes it waver, clear it steadies.
            CampaignTicker.ForcedHour = 12f;
            ForcedWorld(false);
            yield return 2.5f;
            bool capped = view.OnRoad || (view.HoursSinceFix >= 0f && view.HoursSinceFix < CompassRules.FixCapHours);
            Record($"  storm: target {view.Target:F0} degrees; road {view.OnRoad}, hours since a fix {view.HoursSinceFix:F1}; {CompassState.LastSky}");
            Check(capped ? view.Target <= 30f && view.Target >= 2f : Math.Abs(view.Target - 30f) < 0.01f, $"a storm lifts the target wander to {view.Target:F0} degrees (30 unless a road or a fix caps it: {(capped ? "capped" : "not capped")})");
            float min = 0f, max = 0f;
            bool inside = true;
            for (int i = 0; i < 40; i++)
            {
                yield return 0.5f;
                float e = CompassState.Error;
                min = Math.Min(min, e);
                max = Math.Max(max, e);
                if (Math.Abs(e) > CompassState.Amplitude + 0.01f) inside = false;
            }
            Record($"  after 20 s: amplitude {CompassState.Amplitude:F1}, grade {CompassState.Grade}, error from {min:F1} to {max:F1}");
            if (!capped)
            {
                Check(CompassState.Amplitude > 20f && CompassState.Grade == CompassGrade.Dotted, $"the amplitude followed it to {CompassState.Amplitude:F1} and the strip is inked {CompassState.Grade}");
                Check(max - min > 5f, $"the compass wanders: the error ranged {min:F1} to {max:F1} degrees");
            }
            Check(inside, "the error never went beyond the amplitude");
            ForcedWorld(true);
            for (int i = 0; i < 30 && CompassState.Amplitude >= 5f; i++) yield return 1f;
            Check(CompassState.Amplitude < 5f, $"clear again, the amplitude comes back under 5 degrees ({CompassState.Amplitude:F1})");

            ForcedWorld(true, true);
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>The campaign weather grid forced for the word (a diagnostic: the rule's proof is the offline table): clear, or a storm; released after.</summary>
        private static void ForcedWorld(bool clear, bool release = false)
        {
            if (release) { WeatherEffects.ForcedEvent = null; WeatherEffects.ForcedFog = -1f; return; }
            WeatherEffects.ForcedEvent = clear ? WeatherEvent.Clear : WeatherEvent.Storm;
            WeatherEffects.ForcedFog = 0f;
        }
    }
}
