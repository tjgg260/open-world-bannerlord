using System;
using System.Globalization;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// "warm:&lt;days&gt;" on a livingnew line (test only): the new campaign runs that many days on the campaign map, fast, before the open
    /// world opens over it. A new campaign has almost no villagers out on its first days (S5's log: 35 trips on day 0, about 210 a day
    /// from day 4; none to or from Sargot before day 3.4), so a ride over a fresh one says nothing about traffic. Nothing is saved.
    /// </summary>
    public static class CampaignWarmUp
    {
        private static bool _on, _done;
        private static double _start;
        private static float _days, _speedWas;
        private static bool? _pacingWas;
        private static CampaignTimeControlMode _modeWas;

        public static bool Wanted
        {
            get
            {
                if (_done) return false;
                string w = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("warm:", StringComparison.Ordinal));
                return w != null && float.TryParse(w.Substring(5), NumberStyles.Float, CultureInfo.InvariantCulture, out _days) && _days > 0f;
            }
        }

        /// <summary>From the autotest's tick on the campaign map; true when the days have run and the world may open.</summary>
        public static bool Tick()
        {
            Campaign c = Campaign.Current;
            if (c == null) return false;
            if (!_on)
            {
                _on = true;
                _start = CampaignTime.Now.ToDays;
                _speedWas = c.SpeedUpMultiplier;
                _modeWas = c.TimeControlMode;
                _pacingWas = Pacing.RealTimePacing.Override;
                Pacing.RealTimePacing.Override = false;
                Log.Info($"campaign warm-up: {_days:F1} days before the world opens");
            }
            // The test party takes no part: nobody meets it, and no menu or question holds the clock.
            MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
            if (InformationManager.IsAnyInquiryActive()) InformationManager.HideInquiry();
            if (MobileParty.MainParty.ItemRoster.TotalFood < 50) MobileParty.MainParty.ItemRoster.AddToCounts(DefaultItems.Grain, 200);
            // The open world's main-thread road work, as LivingWorld does once a frame: without it the legs the workers ask for are never
            // built on the map, the ask rings overflow, and the world opens with every party on native's path (run 20261123_141122:
            // 3,396 "waiting for a leg" in the first minute, 43 on roads).
            try { CalradiaWorldEngine.Gameplay.Roads.RoadRouting.MainTick(); } catch (Exception e) { Log.Info($"campaign warm-up: road routing {e.GetType().Name}: {e.Message}"); }
            try { CalradiaWorldEngine.Gameplay.Party.MarchCampaign.MainTick(); } catch (Exception e) { Log.Info($"campaign warm-up: march campaign {e.GetType().Name}: {e.Message}"); }
            if (CampaignTime.Now.ToDays - _start < _days)
            {
                c.SpeedUpMultiplier = 16f;
                c.TimeControlMode = CampaignTimeControlMode.UnstoppableFastForward;
                return false;
            }
            c.SpeedUpMultiplier = _speedWas;
            c.TimeControlMode = _modeWas;
            Pacing.RealTimePacing.Override = _pacingWas;
            _done = true;
            int villagers = MobileParty.All.Count(p => p.IsActive && p.IsVillager && p.CurrentSettlement == null), caravans = MobileParty.All.Count(p => p.IsActive && p.IsCaravan && p.CurrentSettlement == null);
            Log.Info($"campaign warm-up: done, day {CampaignTime.Now.ToDays - _start:F2}; {MobileParty.All.Count} parties, {villagers} villager parties and {caravans} caravans out");
            return true;
        }
    }
}
