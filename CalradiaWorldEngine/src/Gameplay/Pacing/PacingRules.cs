using System;

namespace CalradiaWorldEngine.Gameplay.Pacing
{
    /// <summary>
    /// The arithmetic of real-time pacing with no game types (xUnit: PacingRulesTests). RealTimePacing reads the game for it.
    /// <para>The user, 2026-11-16: "Keep realistic pace". In the installed v1.5.7 (build 125802, decompiled 11-16) the only global
    /// travel factor is the start option Swift Travel (CampaignOptions.IsIncreasedGlobalMovementSpeedEnabled): +25 % on every
    /// party's final speed, land and sea (DefaultPartySpeedCalculatingModel.CalculateFinalSpeed adds it; War Sails'
    /// NavalDLCPartySpeedCalculationModel calls that as its base). There is no unconditional +15 % in that build's models: the
    /// figure from third-party patch notes was not found. A change to the model's BaseSpeed needs nothing here: the reference
    /// speed reads it. With pacing_swift_travel on, the clock is divided by Swift Travel's factor, so parties still walk and sail
    /// at a real pace in the world and the option shows only as more ground a campaign day (R-105: speed options touch the
    /// campaign, not the walk).</para>
    /// </summary>
    public static class PacingRules
    {
        /// <summary>Native's own figures (DefaultPartySpeedCalculatingModel, v1.5.7).</summary>
        public const float NativeBaseSpeed = 4.6f, SwiftTravelBonus = 0.25f;

        /// <summary>A 100-man party on foot by day, no modifiers: native's base speed for its size.</summary>
        public static float ReferenceSpeed(float baseSpeed) => baseSpeed * (float)Math.Pow(200.0 / 300.0, 0.4);

        /// <summary>Native's factor on every party's speed: 1.25 with Swift Travel, else 1.</summary>
        public static float GlobalTravelFactor(bool swiftTravel) => swiftTravel ? 1f + SwiftTravelBonus : 1f;

        /// <summary>Metres a real second of a party of this campaign speed at this time scale.</summary>
        public static float MetersPerSecond(float partySpeed, float timeScale, float playDtPerSecond, float metresPerUnit) =>
            partySpeed * playDtPerSecond * timeScale * metresPerUnit;

        /// <summary>The time scale at which the reference party, with native's global factor on it, walks at walkSpeed m/s.
        /// globalFactor 1 gives the old figure exactly.</summary>
        public static float WalkScale(float walkSpeed, float baseSpeed, float playDtPerSecond, float metresPerUnit, float globalFactor)
        {
            float perScale = MetersPerSecond(ReferenceSpeed(baseSpeed) * Math.Max(0.01f, globalFactor), 1f, playDtPerSecond, metresPerUnit);
            return perScale <= 0f ? 1f : walkSpeed / perScale;
        }
    }
}
