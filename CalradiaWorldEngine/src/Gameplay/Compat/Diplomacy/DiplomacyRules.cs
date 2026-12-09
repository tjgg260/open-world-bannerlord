using System;

namespace CalradiaWorldEngine.Gameplay.Compat.Diplomacy
{
    /// <summary>
    /// Compat workstream 8, Diplomacy in the world (tools/design/COMPAT_DIPLOMACY.md): the pure rules, with no game types
    /// (tests: DiplomacyRulesTests). Whether a lord rides to parley when an envoy reaches him, what he sends back when he can't,
    /// how long he is held to it, and the criers' words for treaties.
    /// </summary>
    public static class DiplomacyRules
    {
        /// <summary>Below this relation a lord will not ride to the player even under a white banner.</summary>
        public const int ParleyMinRelation = -30;
        /// <summary>A lord on his way to parley is held to it no longer than his ride with a half again, plus this.</summary>
        public const double ParleySpareHours = 12;
        public const double ParleyMaxHours = 96;

        /// <summary>What a lord does when the envoy reaches him.</summary>
        public enum Parley { Rides, BusyInSiege, BusyInArmy, BusyInBattle, NoParty, Refuses, Captive }

        public static Parley Decide(bool captive, bool leadsParty, bool inSiege, bool inArmy, bool inBattle, int relation)
        {
            if (captive) return Parley.Captive;
            if (!leadsParty) return Parley.NoParty;
            if (inBattle) return Parley.BusyInBattle;
            if (inSiege) return Parley.BusyInSiege;
            if (inArmy) return Parley.BusyInArmy;
            return relation < ParleyMinRelation ? Parley.Refuses : Parley.Rides;
        }

        /// <summary>The envoy's report. name: the lord; he: he or she; place: where he is (a siege's town, the town he waits in);
        /// army: whose host he rides with.</summary>
        public static string Report(Parley p, string name, string he, string place, string army)
        {
            string He = Cap(string.IsNullOrEmpty(he) ? "they" : he);
            switch (p)
            {
                case Parley.Rides: return $"{name} will come to you under the white banner, to talk.";
                case Parley.BusyInSiege: return $"{name} lies before {Or(place, "a town")} and cannot leave the lines. {He} will hear you there.";
                case Parley.BusyInArmy: return $"{name} rides with {Or(army, "a host")} and cannot leave it. {He} will hear you if you come.";
                case Parley.BusyInBattle: return $"{name} was in the thick of a fight. Seek {Him(he)} out when it is over.";
                case Parley.NoParty: return $"{name} will receive you{(string.IsNullOrEmpty(place) ? "" : " at " + place)}.";
                case Parley.Refuses: return $"{name} sent me away. {He} will not ride to meet you.";
                case Parley.Captive: return $"{name} is held captive. No one would let me near.";
                default: return $"{name} gave no answer.";
            }
        }

        /// <summary>How long the lord is held to the parley ride: the ride with a half again, plus <see cref="ParleySpareHours"/>,
        /// at most <see cref="ParleyMaxHours"/>.</summary>
        public static double HoldHours(float distance, float speed)
        {
            double ride = speed > 0.1f ? distance / speed : ParleyMaxHours;
            return Math.Min(ParleyMaxHours, ride * 1.5 + ParleySpareHours);
        }

        // ---------------------------------------------------------------- the criers' words for treaties

        public enum Treaty { AllianceMade, AllianceEnded, CallToArms, TradePact, NonAggression }

        /// <summary>What the crier reads in the towns of realm <paramref name="realm"/> about a treaty with <paramref name="other"/>.
        /// ruler: "X, King of Y," as the crier names him. third: the enemy of a call to arms.</summary>
        public static string Cry(Treaty t, string ruler, string other, string third)
        {
            switch (t)
            {
                case Treaty.AllianceMade: return $"{ruler} has made alliance with {other}! Their friends are our friends, their foes our foes.";
                case Treaty.AllianceEnded: return $"{ruler} makes it known that the alliance with {other} is at an end.";
                case Treaty.CallToArms: return $"{ruler} answers the call of {other}: the realm rides against {Or(third, "their enemy")}!";
                case Treaty.TradePact: return $"{ruler} has agreed a trade pact with {other}. Their merchants are welcome on our roads.";
                case Treaty.NonAggression: return $"{ruler} and {other} have sworn not to make war upon each other.";
                default: return $"{ruler} has made a treaty with {other}.";
            }
        }

        private static string Or(string s, string fallback) => string.IsNullOrEmpty(s) ? fallback : s;
        private static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
        private static string Him(string he) => he == "she" ? "her" : he == "he" ? "him" : "them";
    }
}
