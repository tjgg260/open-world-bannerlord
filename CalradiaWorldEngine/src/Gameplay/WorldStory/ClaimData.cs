using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>Why someone says a throne is theirs. Plain strings in the save.</summary>
    internal static class ClaimKinds
    {
        public const string Blood = "blood", Marriage = "marriage", Conquest = "conquest", Deposed = "deposed", Bastard = "bastard", FalseHeir = "falseheir", ElectedRival = "rival";
    }

    /// <summary>How far a claim has gone. Each step is seen in the world before the next can come.</summary>
    internal static class ClaimStages
    {
        public const string Latent = "latent", Whispered = "whispered", Declared = "declared", Pressed = "pressed", Ended = "ended";
    }

    /// <summary>
    /// One person's claim on one realm, saved as data by string id, so a dead claimant or a fallen realm is a fact to react to. The hero is a real one: an existing lord where the
    /// claim allows it; a bastard or a false heir is a hero made for it, unspawned until the day they step out.
    /// </summary>
    public sealed class Claim
    {
        public int Id;
        public string Kind, Hero, HeroName, Realm, RealmName, Stage = ClaimStages.Latent;
        /// <summary>How good it sounds, 0 to 1: moved by witnesses and letters.</summary>
        public float Strength;
        /// <summary>How close it is to being acted on, 0 to 100: moved by what happens in the realm.</summary>
        public float Ripeness;
        public double Since, StageSince, NotBefore;
        /// <summary>When pressed: "secession", "rising", "coup"; the realm it founded; how it ended.</summary>
        public string Route, NewRealm, Outcome;
        public double PressedAt;
        /// <summary>A rising's clan until the realm is proclaimed.</summary>
        public string RisingClan;
        /// <summary>What the player has done for (above 0) or against it.</summary>
        public int PlayerBacking;
        public bool PlayerSpoke;

        public string ContestId => "claim:" + Id;
    }

    /// <summary>The rival: one named lord on the way up, whose rise is told so the player can watch it.</summary>
    public sealed class RivalState
    {
        public string Hero, HeroName, Clan, ClanName;
        public int Stage;
        public double Since, NextStep;
        public bool PlayerSpoke;
    }

    /// <summary>
    /// The pacing, in hours of play, because a year is 66 real hours and nobody plays 66 hours waiting for a king to die of age. All tunable; story:soak reports against them. A play hour
    /// is taken as world_story_days_per_play_hour campaign days: 47 real minutes a day when walking is 1.28, and resting at camp makes it more.
    /// </summary>
    internal static class ClaimTargets
    {
        public static float DaysPerPlayHour => BattleSettings.WorldStoryDaysPerPlayHour;
        public static float EarliestCrisisHours => BattleSettings.WorldStoryEarliestCrisisHours;
        public static float FirstCrisisHours => BattleSettings.WorldStoryFirstCrisisHours;
        public static float CrisisGapHours => BattleSettings.WorldStoryCrisisGapHours;
        public static float RulerFallsPer100Hours => BattleSettings.WorldStoryRulerFallsPer100Hours;

        public static double PlayHours(double campaignHours) => campaignHours / 24.0 / Math.Max(0.1f, DaysPerPlayHour);
    }
}
