using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-163 B3, "the world shows the number" (tools/design/MOD_SHOWN_IN_WORLD.md). Game-free, so xUnit-tested (ShownInWorldRulesTests).
    /// Other authors' mods change campaign numbers -- prosperity, hearths, relations, influence, kingdom decisions, gold -- mostly through
    /// native's own setters and actions. These rules turn the live numbers into what the player meets: how many people walk a place and
    /// how many beasts stand in its pens, who greets or snubs, whether the hall guard waves you in or holds out a hand, what the crier
    /// reads, and who keeps the town's coin. Nothing here is per mod: any mod that moves the native number is shown.
    /// </summary>
    public static class ShownInWorldRules
    {
        // ---------------- wealth: prosperity and hearth as bands ----------------

        public enum Wealth { Poor = 0, Middling = 1, Rich = 2 }

        /// <summary>Town prosperity edges: the same as ambient talk's "poor" and "prosper" tags (AmbientTalk.RefreshTags).</summary>
        public const float TownPoor = 2000f, TownRich = 6000f;
        /// <summary>Village hearth edges: a native village starts at ~300-600 hearths; under 250 is a hamlet in trouble, over 800 a big one.</summary>
        public const float VillagePoor = 250f, VillageRich = 800f;
        /// <summary>Hysteresis: once in a band, the number must pass the edge by this share of the edge to leave it (no flicker at an edge).</summary>
        public const float Margin = 0.05f;
        /// <summary>How often a place's wealth is read again (seconds of mission time): a mod's change shows within this.</summary>
        public const float RereadSeconds = 30f;

        /// <summary>The band of a number with no history.</summary>
        public static Wealth Band(float value, float poor, float rich) =>
            float.IsNaN(value) ? Wealth.Middling : value < poor ? Wealth.Poor : value > rich ? Wealth.Rich : Wealth.Middling;

        /// <summary>The band of a number, keeping the previous band until the number is clearly past its edge.</summary>
        public static Wealth Band(Wealth prev, float value, float poor, float rich)
        {
            Wealth raw = Band(value, poor, rich);
            if (raw == prev || float.IsNaN(value)) return prev;
            switch (prev)
            {
                case Wealth.Poor: if (value < poor * (1f + Margin)) return Wealth.Poor; break;
                case Wealth.Rich: if (value > rich * (1f - Margin)) return Wealth.Rich; break;
                default:
                    if (raw == Wealth.Poor && value > poor * (1f - Margin)) return Wealth.Middling;
                    if (raw == Wealth.Rich && value < rich * (1f + Margin)) return Wealth.Middling;
                    break;
            }
            return raw;
        }

        public static Wealth TownBand(Wealth prev, float prosperity) => Band(prev, prosperity, TownPoor, TownRich);
        public static Wealth VillageBand(Wealth prev, float hearth) => Band(prev, hearth, VillagePoor, VillageRich);

        /// <summary>
        /// The share of a place's usual crowd that walks it (Townsfolk's target times this): a rich place is busier, a poor one thinner,
        /// a looted village nearly empty, a hungry town quieter. Clamped so a place is never deserted by wealth alone nor over-full.
        /// </summary>
        public static float CrowdFactor(Wealth w, bool looted, bool hungry)
        {
            float f = w == Wealth.Rich ? 1.2f : w == Wealth.Poor ? 0.8f : 1f;
            if (looted) f *= 0.45f;
            if (hungry) f *= 0.8f;
            return Math.Max(0.3f, Math.Min(1.25f, f));
        }

        /// <summary>
        /// The beasts a farm row shows (the builder's count is the middling village's): a poor village's pens are thin, a rich one's full
        /// (a quarter more, at most two more), a looted village's empty (the raiders drove them off). Never fewer than one unless looted.
        /// </summary>
        public static int HerdSize(int built, Wealth w, bool looted)
        {
            if (built <= 0 || looted) return 0;
            if (w == Wealth.Poor) return Math.Max(1, (int)Math.Round(built * 0.6, MidpointRounding.AwayFromZero));
            if (w == Wealth.Rich) return built + Math.Min(2, Math.Max(1, (int)Math.Round(built * 0.25, MidpointRounding.AwayFromZero)));
            return built;
        }

        // ---------------- relation: what a place thinks of the player ----------------

        /// <summary>The lord's share of a place's feeling (the rest is its notables': the people's own leaders).</summary>
        public const float LordWeight = 0.6f;

        /// <summary>
        /// What a place thinks of the player, -100..100: its lord's relation and the mean of its notables', weighed 6 to 4. With no
        /// lord (or the player is the lord) the notables alone; with neither, 0. Mods that raise relation with a town's or village's
        /// notables (Raise Relation With Town And Village, Kill Bandits Raise Relations...) move it as much as a lord's.
        /// </summary>
        public static float PlaceRelation(bool hasLord, float lordRelation, int notables, float notableSum)
        {
            float r;
            if (notables <= 0) r = hasLord ? lordRelation : 0f;
            else
            {
                float mean = notableSum / notables;
                r = hasLord ? LordWeight * lordRelation + (1f - LordWeight) * mean : mean;
            }
            return Math.Max(-100f, Math.Min(100f, r));
        }

        // ---------------- the lord's hall door ----------------

        public enum HallCall
        {
            /// <summary>Native's verdict stands.</summary>
            Native,
            /// <summary>The lord's friend: let in although native would bar them by clan tier (or ask a bribe for it).</summary>
            Welcome,
            /// <summary>The lord's enemy: native would let them in, but the guard wants paying first.</summary>
            Cold,
        }

        public const float FriendRelation = 30f, ColdRelation = -40f;

        /// <summary>
        /// The hall door with the lord's feelings in it. Native bars by clan tier, crime and war only; here a friend of the lord (relation
        /// 30 or more) is waved past a tier limit, and an enemy of the lord (-40 or worse) must pay to go where native would let anyone.
        /// War and crime stay native's: a friend at war or wanted is still barred, an enemy at war is barred anyway.
        /// </summary>
        public static HallCall Hall(bool nativeFull, bool barredByTierOnly, bool hostile, bool criminal, float lordRelation)
        {
            if (hostile || criminal) return HallCall.Native;
            if (!nativeFull && barredByTierOnly && lordRelation >= FriendRelation) return HallCall.Welcome;
            if (nativeFull && lordRelation <= ColdRelation) return HallCall.Cold;
            return HallCall.Native;
        }

        /// <summary>What a cold guard asks: more in a richer town and from a worse enemy, in tens, 100..2000.</summary>
        public static int ColdBribe(float prosperity, float lordRelation)
        {
            if (float.IsNaN(prosperity) || prosperity < 0f) prosperity = 0f;
            float hate = Math.Max(0f, -lordRelation - 40f);
            double b = (100.0 + prosperity / 40.0) * (1.0 + hate / 60.0);
            int tens = (int)Math.Round(b / 10.0, MidpointRounding.AwayFromZero) * 10;
            return Math.Max(100, Math.Min(2000, tens));
        }

        /// <summary>The guard's words at the hall door.</summary>
        public static string HallWords(HallCall c, string lord)
        {
            string who = string.IsNullOrEmpty(lord) ? "My lord" : lord;
            switch (c)
            {
                case HallCall.Welcome: return $"{who} speaks well of you. Go on in.";
                case HallCall.Cold: return $"{who} has no love for you. The hall is closed to you -- unless you make it worth my while.";
                default: return "";
            }
        }

        // ---------------- influence and the council: news the crier reads ----------------

        public enum Standing { None, Rising, Disgraced }

        /// <summary>A clan's influence gained in one day that is news (native's own daily gain is a few points; a war's battle a few tens).</summary>
        public const float RiseStep = 150f;
        /// <summary>Or half again what it had, when that is more.</summary>
        public const float RiseShare = 0.5f;
        /// <summary>Below this a clan is in disgrace (native penalises negative influence).</summary>
        public const float DisgraceBelow = -50f;
        /// <summary>One cry per clan per this many days.</summary>
        public const double NewsGapDays = 7.0;

        /// <summary>A clan's influence move from one day to the next, as news: a sharp rise, a fall into disgrace, or nothing.</summary>
        public static Standing InfluenceMove(float before, float now)
        {
            if (float.IsNaN(before) || float.IsNaN(now)) return Standing.None;
            float rise = Math.Max(RiseStep, RiseShare * Math.Abs(before));
            if (now - before >= rise) return Standing.Rising;
            if (before >= DisgraceBelow && now < DisgraceBelow) return Standing.Disgraced;
            return Standing.None;
        }

        /// <summary>Whether a clan may be cried about again (never before, or NewsGapDays since).</summary>
        public static bool NewsDue(double lastDay, double nowDay) => double.IsNaN(lastDay) || nowDay - lastDay >= NewsGapDays;

        /// <summary>The crier's words for a clan's standing; "" for none.</summary>
        public static string InfluenceCry(Standing s, string lord, string clan, string kingdom, bool player)
        {
            if (s == Standing.None || string.IsNullOrEmpty(clan)) return "";
            string who = string.IsNullOrEmpty(lord) ? $"the clan {clan}" : $"{lord} of {clan}";
            string court = string.IsNullOrEmpty(kingdom) ? "the court" : $"the court of {kingdom}";
            if (s == Standing.Rising)
                return player ? $"Let it be known: {who} stands high in {court}. The council listens when {who} speaks."
                              : $"Let it be known: {who} rises in {court}. The council listens when {who} speaks.";
            return $"Let it be known: {who} has fallen from favour in {court}. Their word counts for little in council.";
        }

        /// <summary>The crier's words for a matter put to the council (a kingdom decision proposed: native's or any mod's).</summary>
        public static string CouncilCry(string kingdom, string matter, string proposer)
        {
            if (string.IsNullOrEmpty(kingdom)) return "";
            string what = string.IsNullOrWhiteSpace(matter) ? "a matter of the realm" : matter.Trim().TrimEnd('.', '?', '!');
            string by = string.IsNullOrEmpty(proposer) ? "" : $", put forward by {proposer},";
            return $"The council of {kingdom} is summoned. A matter{by} is to be decided: {what}. The lords gather to vote.";
        }

        // ---------------- money: the money-changer ----------------

        /// <summary>Module ids of the mods that keep money: banks, vaults and estates (their options are offered by the money-changer).</summary>
        public static readonly string[] MoneyMods =
        {
            "BannerLord.Banks", "SimpleBank", "AgricultureEstate", "DynamicWarBanks", "XorberaxLegacy", "BannerKings", "BannerKings-AD1259",
            "BannerKings.Redux",
        };

        /// <summary>The mod-menu-talk kind of the money-changer (ModMenuTalk.RegisterKind; ModMenuTalkRules.IsModKind).</summary>
        public const string MoneyChangerKind = "mod_moneychanger";

        public static bool IsMoneyMod(string moduleId)
        {
            if (string.IsNullOrEmpty(moduleId)) return false;
            foreach (string m in MoneyMods) if (string.Equals(m, moduleId, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Whether any loaded module is a money mod (no money mod: no money-changer, nothing changes).</summary>
        public static bool AnyMoneyMod(IEnumerable<string> loaded)
        {
            if (loaded == null) return false;
            foreach (string id in loaded) if (IsMoneyMod(id)) return true;
            return false;
        }

        public struct Notable
        {
            public string Id;
            public bool Merchant, GangLeader;
            public int Gold;
        }

        /// <summary>
        /// The town's money-changer among its notables: the richest merchant (live gold: a mod that pays a merchant moves the office);
        /// with no merchant, the richest notable who is not a gang leader; ties by id. -1 for none.
        /// </summary>
        public static int PickMoneyChanger(IList<Notable> notables)
        {
            if (notables == null) return -1;
            int best = -1;
            for (int pass = 0; pass < 2 && best < 0; pass++)
                for (int i = 0; i < notables.Count; i++)
                {
                    Notable n = notables[i];
                    if (pass == 0 ? !n.Merchant : n.GangLeader) continue;
                    if (best < 0 || n.Gold > notables[best].Gold || n.Gold == notables[best].Gold && string.CompareOrdinal(n.Id, notables[best].Id) < 0) best = i;
                }
            return best;
        }

        /// <summary>A townsman's answer to "Where would I find a money-changer?".</summary>
        public static string WhereLine(string name, bool female)
        {
            if (string.IsNullOrEmpty(name)) return "There's no one here who'd keep coin for a stranger.";
            return $"{name} keeps the town's coin. You'll find {(female ? "her" : "him")} about the square -- mind you count it twice.";
        }

        /// <summary>The money-changer's greeting, by the purse the player carries.</summary>
        public static string GreetLine(int playerGold)
        {
            if (playerGold >= 50000) return "A purse that heavy wants a strongbox, not a belt. Shall we talk about keeping it?";
            if (playerGold >= 5000) return "Coin kept, coin lent, coin changed. What can I do for you?";
            return "Every fortune starts with a few denars put by. What can I do for you?";
        }
    }
}
