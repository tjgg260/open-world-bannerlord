using System;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;

namespace CalradiaWorldEngine.Gameplay.Pacing
{
    /// <summary>
    /// The campaign's heartbeat (switch campaign_heartbeat, on; VANILLA_PARITY_AUDIT phase 2). One CampaignEvents.TickEvent handler
    /// that throws aborts Campaign.Tick before the periodic events, and the date moves on with nothing happening: no hourly
    /// or daily tick, no wages, no markets, no notices (it happened on 2026-10-18, and only a read of the log found it).
    /// <para>The hourly and daily events stamp the campaign date; LivingWorld's 10 s log line compares the date with the
    /// stamps, and a tick more than <see cref="HourlyLimit"/> / <see cref="DailyLimit"/> campaign hours late is logged once as
    /// "HEARTBEAT ... STOPPED", then "HEARTBEAT ... back" when it beats again. The clock itself standing still for a minute
    /// with nothing holding it is logged the same way.</para>
    /// <para>Cost: nothing on the per-frame path. The check runs inside the 10 s log block, which LivingWorld has anyway, and
    /// the two listeners write one double an hour and one a day.</para>
    /// </summary>
    public class CampaignHeartbeat : CampaignBehaviorBase
    {
        /// <summary>Campaign hours without a tick before it counts as stopped. A day has its tick 24 h after the last, a little
        /// late on a long frame.</summary>
        public const double HourlyLimit = 3.0, DailyLimit = 26.0;
        /// <summary>Checks (10 s each) of a clock that doesn't move, with nothing holding it, before it counts as stopped.</summary>
        public const int ClockLimit = 6;

        public static bool Enabled => BattleSettings.CampaignHeartbeat;

        public static int HourlyBeats { get; private set; }
        public static int DailyBeats { get; private set; }
        public static int Checks { get; private set; }
        public static bool HourlyStopped { get; private set; }
        public static bool DailyStopped { get; private set; }
        public static bool ClockStopped { get; private set; }
        /// <summary>How many times each was found stopped this session (tests assert none, or the one they caused).</summary>
        public static int HourlyStops { get; private set; }
        public static int DailyStops { get; private set; }
        public static int ClockStops { get; private set; }

        private static double _lastHourly = -1.0, _lastDaily = -1.0, _lastNow = -1.0;
        private static int _clockStill;

        public static bool Healthy => !HourlyStopped && !DailyStopped && !ClockStopped;

        public static string Report => $"{HourlyBeats} hourly, {DailyBeats} daily beats, {Checks} checks; stops: hourly {HourlyStops}, daily {DailyStops}, clock {ClockStops}; " +
                                       $"now {(Healthy ? "healthy" : $"STOPPED (hourly {HourlyStopped}, daily {DailyStopped}, clock {ClockStopped})")}";

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHour);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDay);
            Reset();
        }

        public override void SyncData(IDataStore dataStore)
        {
        }

        /// <summary>A new game or a load: the stamps start again at the next check.</summary>
        private static void Reset()
        {
            _lastHourly = _lastDaily = _lastNow = -1.0;
            _clockStill = 0;
            HourlyStopped = DailyStopped = ClockStopped = false;
        }

        private static void OnHour()
        {
            HourlyBeats++;
            _lastHourly = CampaignTime.Now.ToHours;
        }

        private static void OnDay()
        {
            DailyBeats++;
            _lastDaily = CampaignTime.Now.ToHours;
        }

        /// <summary>LivingWorld's 10 s log line. Never throws: a broken heartbeat must not add to what it watches for.</summary>
        public static void Check()
        {
            if (!Enabled || Campaign.Current == null) return;
            try
            {
                Checks++;
                double now = CampaignTime.Now.ToHours;
                if (_lastHourly < 0.0) _lastHourly = now;
                if (_lastDaily < 0.0) _lastDaily = now;
                double hourAgo = now - _lastHourly, dayAgo = now - _lastDaily;
                if (hourAgo > HourlyLimit && !HourlyStopped)
                {
                    HourlyStopped = true;
                    HourlyStops++;
                    Log.Info($"HEARTBEAT: campaign hourly ticks STOPPED: the date has moved {hourAgo:F1} h since the last one ({CampaignTime.Now}, {HourlyBeats} so far). A tick handler is probably throwing; see 'campaign tick failed' above");
                }
                else if (hourAgo <= HourlyLimit && HourlyStopped)
                {
                    HourlyStopped = false;
                    Log.Info($"HEARTBEAT: campaign hourly ticks back ({CampaignTime.Now}, {HourlyBeats} so far)");
                }
                if (dayAgo > DailyLimit && !DailyStopped)
                {
                    DailyStopped = true;
                    DailyStops++;
                    Log.Info($"HEARTBEAT: campaign daily ticks STOPPED: the date has moved {dayAgo:F1} h since the last one ({CampaignTime.Now}, {DailyBeats} so far). Wages, markets and issues aren't running; see 'campaign tick failed' above");
                }
                else if (dayAgo <= DailyLimit && DailyStopped)
                {
                    DailyStopped = false;
                    Log.Info($"HEARTBEAT: campaign daily ticks back ({CampaignTime.Now}, {DailyBeats} so far)");
                }
                // The clock: only while nothing holds it (a menu, a talk or a screen stops campaign time on purpose).
                Campaign c = Campaign.Current;
                bool held = c.CurrentMenuContext != null || c.ConversationManager.IsConversationInProgress || OpenWorldCampaignContext.InPlayerFight ||
                            !(TaleWorlds.Core.Game.Current?.GameStateManager?.ActiveState is TaleWorlds.MountAndBlade.MissionState);
                if (held || now != _lastNow)
                {
                    _clockStill = 0;
                    if (ClockStopped && now != _lastNow)
                    {
                        ClockStopped = false;
                        Log.Info($"HEARTBEAT: campaign clock moving again ({CampaignTime.Now})");
                    }
                }
                else if (++_clockStill >= ClockLimit && !ClockStopped)
                {
                    ClockStopped = true;
                    ClockStops++;
                    Log.Info($"HEARTBEAT: campaign clock STOPPED: {CampaignTime.Now} for {_clockStill * 10} s with no menu, talk, fight or screen holding it (time mode {c.TimeControlMode})");
                }
                _lastNow = now;
            }
            catch (Exception e)
            {
                Log.Info($"heartbeat: the check failed: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
