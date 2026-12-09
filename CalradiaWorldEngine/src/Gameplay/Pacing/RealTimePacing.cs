using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Pacing
{
    /// <summary>
    /// Real-time pacing (battle_settings.txt "pacing=1"): the campaign clock runs so mirrored parties march at walking
    /// speed through the 1:1 world, and waiting is the only time skip.
    /// <para>The arithmetic (Campaign.TickMapTime, MobileParty.ComputeNextMoveDistance): at play speed the campaign
    /// advances 0.25 campaign-dt units a real second (one unit is 4320 campaign seconds, so 0.3 hours a second, a day in
    /// 80 s), and a party moves Speed x dt map units. The world is <see cref="MetersPerMapUnit"/> (50) metres a map unit,
    /// so at time scale T a party walks Speed x 0.25 x T x 50 = 12.5 x Speed x T metres a second. The native party speed
    /// model gives a 100-man foot party 4.6 x (200/300)^0.4 = 3.9 by day, so walking pace (1.4 m/s) is T = 0.029: a
    /// campaign day lasts 47 real minutes.</para>
    /// <para>Only the clock is slowed. Party speed, daily ticks, recruitment, wages, food, sieges and healing all stay
    /// native per campaign day, and a party still covers the native distance in a campaign day, so every rate keeps its
    /// native ratio to travel: armies grow as fast as they can walk, no faster and no slower. Nothing in the campaign's
    /// models needs rebalancing for the clock itself (GAMEPLAY_PLAN.md, item 9).</para>
    /// <para>Waiting is the skip: a native wait menu (town "Wait here for some time", the camp from <see cref="CampRest"/>,
    /// captivity, a siege camp, an army's wait) runs at <see cref="WaitScale"/> times the map's own fast-forward, as on the
    /// campaign map (a day in 20 s). Every other frame the clock is held at play (OpenWorldCampaignContext forces
    /// UnstoppablePlay), so nothing else fast-forwards.</para>
    /// </summary>
    public static class RealTimePacing
    {
        /// <summary>Campaign-dt units a real second at play speed (Campaign.TickMapTime).</summary>
        public const float PlayDtPerSecond = 0.25f;

        /// <summary>Campaign hours per campaign-dt unit (MapTimeTracker.Tick(4320 x dt) seconds).</summary>
        public const float HoursPerDt = 4320f / 3600f;

        /// <summary>Tests: on or off for this run whatever battle_settings.txt says (null = the file).</summary>
        public static bool? Override;

        public static bool Enabled => Override ?? BattleSettings.Pacing;

        /// <summary>Whether pacing has the clock now, and whether it is running a wait.</summary>
        public static bool Applied { get; private set; }
        public static bool Waiting { get; private set; }
        public static int WaitsStarted { get; private set; }

        private static float _base = 1f, _walk = -1f;
        /// <summary>The campaign the clock was worked out for (a load or a new campaign brings other start options).</summary>
        private static Campaign _walkFor;
        private static float _walkFactor = 1f;

        /// <summary>Metres of the world per campaign map unit (native_scene_map_*.txt "scale").</summary>
        public static float MetersPerMapUnit => (LivingWorld.MapToScene(new Vec2(1f, 0f)) - LivingWorld.MapToScene(new Vec2(0f, 0f))).Length;

        /// <summary>A 100-man party on foot by day, no modifiers: the native speed model's base for its size.</summary>
        public static float ReferenceSpeed
        {
            get
            {
                float baseSpeed = Campaign.Current?.Models?.PartySpeedCalculatingModel?.BaseSpeed ?? 4.6f;
                return baseSpeed * (float)Math.Pow(200.0 / 300.0, 0.4);
            }
        }

        /// <summary>Metres a real second of a party of this campaign speed at this time scale.</summary>
        public static float MetersPerSecond(float partySpeed, float timeScale) => partySpeed * PlayDtPerSecond * timeScale * MetersPerMapUnit;

        /// <summary>Real seconds of a campaign day at this time scale, at play speed.</summary>
        public static float DaySeconds(float timeScale) => 24f / (PlayDtPerSecond * HoursPerDt * timeScale);

        /// <summary>The time scale at which the reference party walks at pacing_walk_speed.</summary>
        public static float WalkScale
        {
            get
            {
                float factor = TravelFactor;   // (a settings look-up and an option bool: read each tick, so a set: word takes effect at once)
                if (_walk <= 0f || !ReferenceEquals(_walkFor, Campaign.Current) || factor != _walkFactor)
                {
                    _walkFor = Campaign.Current;
                    _walkFactor = factor;
                    _walk = PacingRules.WalkScale(BattleSettings.PacingWalkSpeed, Campaign.Current?.Models?.PartySpeedCalculatingModel?.BaseSpeed ?? PacingRules.NativeBaseSpeed,
                        PlayDtPerSecond, MetersPerMapUnit, factor);
                }
                return _walk;
            }
        }

        /// <summary>Native's factor on every party's speed the clock takes out (pacing_swift_travel): 1.25 in a campaign started with
        /// Swift Travel, else 1 (PacingRules).</summary>
        public static float TravelFactor => PacingRules.GlobalTravelFactor(BattleSettings.PacingSwiftTravel && (Campaign.Current?.Options?.IsIncreasedGlobalMovementSpeedEnabled ?? false));

        /// <summary>The time scale while a wait runs (the wait menu's own fast-forward multiplies it).</summary>
        public static float WaitScale => BattleSettings.PacingWaitScale;

        /// <summary>OpenWorldCampaignContext.BeforeCampaignTick, after it has set the time mode: the scale the campaign
        /// ticks at this frame (CampaignTicker.TimeScale, read right after).</summary>
        public static void OnBeforeTick(Campaign c, bool waiting)
        {
            if (!Enabled)
            {
                if (Applied)
                {
                    Applied = false;
                    Waiting = false;
                    CampaignTicker.TimeScale = _base;
                    Log.Info($"pacing: off -- time scale back to {_base}");
                }
                return;
            }
            if (!Applied)
            {
                Applied = true;
                _base = CampaignTicker.TimeScale;
                _walk = -1f;
                float walk = WalkScale;
                Log.Info($"pacing: on -- time scale {walk:F4} ({MetersPerMapUnit:F0} m a map unit; Swift Travel {(c.Options?.IsIncreasedGlobalMovementSpeedEnabled ?? false ? "on" : "off")}, factor taken out {TravelFactor:F2}): " +
                         $"a 100-man foot party walks {MetersPerSecond(ReferenceSpeed * PacingRules.GlobalTravelFactor(c.Options?.IsIncreasedGlobalMovementSpeedEnabled ?? false), walk):F2} m/s, " +
                         $"mounted (+30%) {MetersPerSecond(ReferenceSpeed * 1.3f * PacingRules.GlobalTravelFactor(c.Options?.IsIncreasedGlobalMovementSpeedEnabled ?? false), walk):F2} m/s; a campaign day lasts {DaySeconds(walk) / 60f:F1} min; " +
                         $"waits run at {WaitScale} x the map's fast-forward (a day in {DaySeconds(WaitScale * c.SpeedUpMultiplier):F0} s)");
            }
            if (waiting != Waiting)
            {
                Waiting = waiting;
                if (waiting) WaitsStarted++;
                Log.Info($"pacing: {(waiting ? "waiting -- time skips" : "back to walking time")} ({c.CurrentMenuContext?.GameMenu?.StringId ?? "no menu"}, {CampaignTime.Now})");
            }
            // mod_time_speedup_cap (R-163 B1): a mod that raised the map's fast-forward multiplier past the cap is held to it in a wait.
            CampaignTicker.TimeScale = waiting ? ModTimeRules.WaitTimeScale(WaitScale, (float)c.SpeedUpMultiplier, BattleSettings.ModTimeSpeedUpCap) : WalkScale;
        }
    }
}
