using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Companions
{
    /// <summary>One deed fact as a settlement has heard it (R-150 deeds_spoken): plain values, filled from a Knowledge fact.</summary>
    public struct HeardDeed
    {
        public int FactId;
        /// <summary>The DeedKind name (Victory, Defeat, Raid, Execution, Helped, Contest, Job, Crime); null or unknown: no tone.</summary>
        public string Kind;
        /// <summary>The faction id of the other side (the beaten party's realm, the raided village's, the victim's town's); may be null.</summary>
        public string Against;
        /// <summary>Told with the player's name (else "a stranger").</summary>
        public bool Named;
        /// <summary>Hours since this place heard it.</summary>
        public double AgeHours;
        public bool Regional, Distorted;
    }

    /// <summary>
    /// R-150 deeds_spoken: what a place thinks of the player from the deeds it has heard (tools/design/DEEDS_SPOKEN.md section 3.2).
    /// Pure: no game types, no allocation; xUnit DeedStandingRulesTests.
    /// </summary>
    public static class DeedStandingRules
    {
        /// <summary>A deed's weight halves every 10 days after the place heard it.</summary>
        public const double HalfLifeHours = 240.0;
        /// <summary>A deed is spoken of when its |tone x weight| reaches this.</summary>
        public const double SpeakAt = 0.5;
        /// <summary>Price shift per unit of standing, and its cap.</summary>
        public const double PriceShare = 0.04, PriceCap = 0.05;
        /// <summary>A gate guard questions the player at this standing or worse (with a crime or raid known).</summary>
        public const double SuspectAt = -0.35;
        /// <summary>Standing = tanh(sum / Scale).</summary>
        public const double Scale = 3.0;

        /// <summary>A deed's tone seen from a place of realm <paramref name="placeRealm"/>: + praised, - feared or resented.</summary>
        public static double Tone(string kind, string against, string placeRealm)
        {
            bool ours = against != null && placeRealm != null && against == placeRealm;
            switch (kind)
            {
                case "Victory": return ours ? -1.5 : 1.0;
                case "Helped": return 1.0;
                case "Job": return 1.0;
                case "Contest": return 0.5;
                case "Raid": return ours ? -2.0 : -0.5;
                case "Execution": return -1.0;
                case "Crime": return ours ? -2.0 : -1.5;
                default: return 0.0;   // (a fight lost is talked of, with no tone; an unknown or old fact has none)
            }
        }

        /// <summary>How much a heard deed still counts: half-life <see cref="HalfLifeHours"/>, regional news x1.3, a distorted telling x0.6.</summary>
        public static double Weight(double ageHours, bool regional, bool distorted)
        {
            if (double.IsNaN(ageHours) || ageHours < 0) ageHours = 0;
            double w = Math.Pow(0.5, ageHours / HalfLifeHours);
            if (regional) w *= 1.3;
            if (distorted) w *= 0.6;
            return w;
        }

        /// <summary>A deed is put on this player when it was told with their name, or the speaker knows their face.</summary>
        public static bool PutOnPlayer(bool named, bool recognised) => named || recognised;

        /// <summary>The place's standing, -1..1, and the index of the deed a person there would speak of (-1: none strong enough).</summary>
        public static double Standing(IList<HeardDeed> heard, int count, string placeRealm, bool recognised, out int spoken)
        {
            spoken = -1;
            if (heard == null) return 0;
            if (count > heard.Count) count = heard.Count;
            double sum = 0, best = 0;
            for (int i = 0; i < count; i++)
            {
                HeardDeed d = heard[i];
                if (!PutOnPlayer(d.Named, recognised)) continue;
                double s = Tone(d.Kind, d.Against, placeRealm) * Weight(d.AgeHours, d.Regional, d.Distorted);
                sum += s;
                double a = Math.Abs(s);
                if (a >= SpeakAt && a > best) { best = a; spoken = i; }
            }
            return Math.Tanh(sum / Scale);
        }

        /// <summary>The player's price factor in a place: buying, a good name pays less; selling, it gets more. Never past 5 %.</summary>
        public static double PriceFactor(double standing, bool playerBuying)
        {
            if (double.IsNaN(standing)) return 1.0;
            double shift = Clamp(PriceShare * standing, -PriceCap, PriceCap);
            return playerBuying ? 1.0 - shift : 1.0 + shift;
        }

        /// <summary>A price shifted by the name, to the nearest denar (never under 1). Rounding up when buying (as first built) ate
        /// any shift under a denar: at standing +0.32 a 67-denar horse stayed 67 (run 20261203_093208, 0 prices shifted).</summary>
        public static int ShiftedPrice(int price, double standing, bool playerBuying)
        {
            if (price <= 1 || standing == 0 || double.IsNaN(standing)) return price;
            int n = (int)Math.Round(price * PriceFactor(standing, playerBuying), MidpointRounding.AwayFromZero);
            return n < 1 ? 1 : n;
        }

        /// <summary>A gate guard steps out to question the player: a bad name with a crime or raid known, not already stopped today,
        /// and not past the arrest line (Law's arrest owns that case).</summary>
        public static bool GuardStops(double standing, bool holdsCrimeOrRaid, float crimeRating, float arrestLine, bool stoppedToday)
            => !stoppedToday && holdsCrimeOrRaid && standing <= SuspectAt && crimeRating < arrestLine;

        /// <summary>The toll a questioning guard takes to let a bad name pass.</summary>
        public const int Toll = 20;

        /// <summary>The chance that "only passing through" is believed: 0.3 at no Charm, +1/3 per 100 Charm, at most 0.9.</summary>
        public static double AnswerChance(int charm)
        {
            if (charm < 0) charm = 0;
            return Clamp(0.3 + charm / 300.0, 0.3, 0.9);
        }

        /// <summary>A stable variant for one person and one deed (the same person tells it the same way; another tells it otherwise).</summary>
        public static int Variant(int factId, int personHash, int count)
        {
            if (count <= 1) return 0;
            unchecked
            {
                uint h = (uint)factId * 2654435761u ^ (uint)personHash * 2246822519u;
                h ^= h >> 15;
                return (int)(h % (uint)count);
            }
        }

        /// <summary>A key for "this person spoke of this deed" (once per person per deed).</summary>
        public static long SpokenKey(int factId, int personHash) => ((long)factId << 32) | (uint)personHash;

        /// <summary>A string hash that is the same in every process (FNV-1a), for <see cref="Variant"/>.</summary>
        public static int StableHash(string s)
        {
            if (s == null) return 0;
            unchecked
            {
                uint h = 2166136261u;
                for (int i = 0; i < s.Length; i++) { h ^= s[i]; h *= 16777619u; }
                return (int)h;
            }
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
