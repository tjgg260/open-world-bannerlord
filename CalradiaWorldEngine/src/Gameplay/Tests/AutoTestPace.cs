using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:pacecheck (the user, 11-16: "Keep realistic pace"; pacing_swift_travel; not in "all"; pacecheck_off holds the switch off:
        /// must fail). Under real pacing, measured on the map's own moving land parties (their ground per real second over 10 s,
        /// against what their speed is worth for a 100-man foot party at 1.4 m/s): (1) as started (Swift Travel as the campaign has it)
        /// the walk is real; (2) Swift Travel turned on for the test (its option field, as a campaign started with it would have
        /// it) with pacing_swift_travel: still real; (3) the same with the switch held off: 25 % fast, the bug. The option is put back.
        /// </summary>
        private IEnumerable<float> PaceCheckTest()
        {
            bool? pacing = RealTimePacing.Override;
            RealTimePacing.Override = true;
            FieldInfo swift = typeof(CampaignOptions).GetField("_increasedGlobalMovementSpeed", BindingFlags.Instance | BindingFlags.NonPublic);
            CampaignOptions options = Campaign.Current?.Options;
            bool started = options?.IsIncreasedGlobalMovementSpeedEnabled ?? false;
            try
            {
                if (swift == null || options == null) { Fail("CampaignOptions._increasedGlobalMovementSpeed not found (game update?)"); yield break; }
                Pin("pacing_swift_travel", TurnOn("pacing_swift_travel"));
                yield return 2f;
                foreach (float w in PaceArm($"(1) as started (Swift Travel {(started ? "on" : "off")})", 1f, 0.10f)) yield return w;
                swift.SetValue(options, true);
                yield return 2f;
                foreach (float w in PaceArm("(2) Swift Travel on, pacing_swift_travel on", 1f, 0.10f)) yield return w;
                Pin("pacing_swift_travel", "0");
                yield return 2f;
                foreach (float w in PaceArm("(3) Swift Travel on, pacing_swift_travel off (the old clock: the bug)", 1.25f, 0.10f)) yield return w;
                Check(WorldRunning(), "world running");
            }
            finally
            {
                if (swift != null && options != null) swift.SetValue(options, started);
                RealTimePacing.Override = pacing;
            }
        }

        /// <summary>One arm: up to 12 moving land parties near the player, 10 real seconds; their real ground speed against their
        /// expected walk (1.4 m/s x their speed over the 100-man foot reference, with native's global factor taken out). The median
        /// ratio must be the expected one (1, or 1.25 for the bug) within tol.</summary>
        private IEnumerable<float> PaceArm(string name, float expected, float tol)
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            float global = PacingRules.GlobalTravelFactor(Campaign.Current.Options.IsIncreasedGlobalMovementSpeedEnabled);
            List<MobileParty> movers = MobileParty.All.Where(p => p != MobileParty.MainParty && p.IsActive && p.IsMoving && !p.IsCurrentlyAtSea && p.MapEvent == null &&
                                                                 p.CurrentSettlement == null && p.AttachedTo == null && p.Speed > 0.5f)
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).Take(12).ToList();
            if (movers.Count < 3) { Fail($"{name}: only {movers.Count} moving land parties"); yield break; }
            var from = movers.ToDictionary(p => p, p => p.Position.ToVec2());
            var speeds = movers.ToDictionary(p => p, p => 0f);
            float t = 0f;
            for (int i = 0; i < 20; i++)
            {
                yield return 0.5f;
                t += 0.5f;
                foreach (MobileParty p in movers) speeds[p] += p.Speed;   // (its model speed, averaged over the stretch)
            }
            var ratios = new List<float>();
            foreach (MobileParty p in movers)
            {
                if (!p.IsActive || !p.IsMoving) continue;
                float metres = (p.Position.ToVec2() - from[p]).Length * RealTimePacing.MetersPerMapUnit;
                float real = metres / t;
                float share = speeds[p] / 20f / (RealTimePacing.ReferenceSpeed * global);   // what the party is worth against the reference walk
                float walk = BattleSettings.PacingWalkSpeed * share;
                if (walk > 0.05f && real > 0.05f) ratios.Add(real / walk);
            }
            ratios.Sort();
            float median = ratios.Count > 0 ? ratios[ratios.Count / 2] : 0f;
            Record($"  {name}: clock {CampaignTicker.TimeScale:F4} (factor taken out {RealTimePacing.TravelFactor:F2}); {ratios.Count} parties, real speed over the walk " +
                   $"min {(ratios.Count > 0 ? ratios[0] : 0f):F2}, median {median:F2}, max {(ratios.Count > 0 ? ratios[ratios.Count - 1] : 0f):F2}; " +
                   $"a 100-man foot party walks {RealTimePacing.MetersPerSecond(RealTimePacing.ReferenceSpeed * global, CampaignTicker.TimeScale):F2} m/s");
            Check(ratios.Count >= 3 && Math.Abs(median - expected) <= tol, $"{name}: parties move at {expected:F2} x a real walk (median {median:F2})");
        }
    }
}
