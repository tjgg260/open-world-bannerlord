using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>What happened, in the story's own words: every source of politics (vanilla's events, a mod's) comes down to these.</summary>
    public enum WorldEventKind
    {
        RulerDied, LordDied, SuccessionOpened, SuccessionDecided, RulingHouseChanged,
        RebellionRose, RebelsSettled, KingdomRose, KingdomFell,
        ClanDefected, ClanJoined, ClanLeft, ClanExpelled, ClanFell,
        WarBegan, PeaceMade, TownBesieged, TownTaken, TownSacked, VillageRaided, TownStarving, TownEased, TownRestive, TownQuiet,
        ArmyMustered, ArmyDispersed, RulerCaptured, RulerFreed, HeirBorn, HeirOfAge, RoyalMarriage,
        FactionFormed, CivilWarBegan, FactionEnded,   // only from a politics mod (Bellum Civile)
        ClaimWhispered, ClaimDeclared, ClaimPressed, ClaimRealm, ClaimFailed, ClaimLost, ClaimWon, ClaimSettled, ClaimPassed,   // only from the claim layer
        RulerDeposed, RulerFailing, RulerPlot, RealmAbsorbed, RivalRose,
        PlayerDeed,
        PartyRobbed, PartyBeatenInWar,   // R-126 (world_quests): a village's carts or a caravan beaten near the player, by bandits or by a lord at war
    }

    /// <summary>
    /// One thing that happened, captured when it happened: ids to look things up and names for telling it, because a rebel clan
    /// may be gone from the campaign (DestroyClanAction removes it) by the time anyone reads the line. Plain fields only.
    /// </summary>
    public sealed class WorldEvent
    {
        public WorldEventKind Kind;
        public double Hours;
        /// <summary>0 counted only, 1 the region's news, 2 the realm's.</summary>
        public int Weight;
        public string Source = "native";
        public string Hero, HeroName, Other, OtherName, Clan, ClanName, Kingdom, KingdomName, Kingdom2, Kingdom2Name, Settlement, SettlementName;
        public string Party;
        public string Detail;
        public int Number;
        public float X, Y;

        /// <summary>For the JSON reader: a load comes before the campaign clock.</summary>
        public WorldEvent() { }

        public WorldEvent(WorldEventKind kind, int weight)
        {
            Kind = kind;
            Weight = weight;
            Hours = CampaignTime.Now.ToHours;
        }

        public WorldEvent WithHero(Hero h)
        {
            if (h == null) return this;
            Hero = h.StringId;
            HeroName = h.Name?.ToString();
            return At(Knowledge.LogFacts.WhereIs(h));
        }

        public WorldEvent WithOther(Hero h)
        {
            if (h == null) return this;
            Other = h.StringId;
            OtherName = h.Name?.ToString();
            return this;
        }

        public WorldEvent WithClan(Clan c)
        {
            if (c == null) return this;
            Clan = c.StringId;
            ClanName = c.Name?.ToString();
            return this;
        }

        public WorldEvent WithKingdom(Kingdom k)
        {
            if (k == null) return this;
            Kingdom = k.StringId;
            KingdomName = k.Name?.ToString();
            return this;
        }

        public WorldEvent WithKingdom2(Kingdom k)
        {
            if (k == null) return this;
            Kingdom2 = k.StringId;
            Kingdom2Name = k.Name?.ToString();
            return this;
        }

        public WorldEvent WithSettlement(Settlement s)
        {
            if (s == null) return this;
            Settlement = s.StringId;
            SettlementName = s.Name?.ToString();
            return At(s.Position.ToVec2());
        }

        public WorldEvent At(Vec2 at)
        {
            if (at.IsValid) { X = at.x; Y = at.y; }
            return this;
        }
    }

    /// <summary>
    /// Where events come from. The story reads only this, so it does not care who runs the politics: <see cref="NativeWorldEvents"/>
    /// is always there; <see cref="BellumWorldEvents"/> is there when that mod is loaded, with no reference to its assembly.
    /// </summary>
    public interface IWorldEventSource
    {
        string Name { get; }
        bool Available { get; }
        /// <summary>RegisterEvents of the owner behaviour: listen, and pass what happens to <paramref name="emit"/>.</summary>
        void Start(CampaignBehaviorBase owner, Action<WorldEvent> emit);
        /// <summary>Once a campaign day: what has to be noticed rather than heard.</summary>
        void DailyPoll();
    }

    /// <summary>A contest over who rules a realm, however it arose: a council's vote, native rebels holding a town, a mod's faction. The quests
    /// lean on it; nothing here decides how it ends.</summary>
    public sealed class Contest
    {
        public string Id, Kind, Realm, RealmName, Challenger, ChallengerName, Why;
    }

    /// <summary>
    /// The politics engine, as a swappable part: who is contesting what now, and a small push from what the player did. The push is a
    /// change in native relations, which every engine's lords read (native's DiplomacyModel scores through FactionManager.GetRelationBetweenClans).
    /// </summary>
    public interface IWorldPolitics
    {
        string Name { get; }
        List<Contest> Contests();
        /// <summary>The player helped (amount above 0) or hurt (below 0) the challenger in the eyes of this lord.</summary>
        void Nudge(Contest contest, Hero lord, int amount);
    }
}
