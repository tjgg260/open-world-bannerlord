using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Routines;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Festivals
{
    /// <summary>
    /// Market days, holy days and tournament crowds (tools/design/WISHLIST_WORLD.md 5), and the hour's crowd for
    /// <see cref="Townsfolk.CrowdScale"/>. Decisions taken (D9, the doc's lightweight options):
    /// - market days are visual only: each town has one weekday (a stable hash of its id against the campaign week)
    ///   when its square is crowded from dawn to noon; prices and supply are untouched;
    /// - holy days are invented and lore-neutral: one feast day a season per culture (a stable hash of the culture
    ///   against the day of the season), "the Vlandian feast day" and so on -- bells at dawn and noon, crowds all day;
    /// - a town holding a tournament (Town.HasTournament, native's calendar) is crowded all day.
    /// Fairs on campgrounds, stalls and holy-day processions wait for the world rebuild's stall slots and Wilderness C
    /// campgrounds (WISHLIST_WORLD 5 dependencies).
    /// </summary>
    public static class Festivals
    {
        /// <summary>Tests: towns that keep market day today whatever the weekday (and feast days, by culture id).</summary>
        public static readonly HashSet<string> ForcedMarketDays = new HashSet<string>();
        public static readonly HashSet<string> ForcedHolyDays = new HashSet<string>();

        private static readonly Dictionary<string, string> CultureAdjective = new Dictionary<string, string>
        {
            { "empire", "Imperial" }, { "vlandia", "Vlandian" }, { "sturgia", "Sturgian" }, { "battania", "Battanian" },
            { "khuzait", "Khuzait" }, { "aserai", "Aserai" }, { "nord", "Nord" },
        };

        /// <summary>A hash that is the same on every run (string.GetHashCode is not guaranteed to be).</summary>
        public static int Stable(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in s ?? "") h = (h ^ c) * 16777619;
                return (int)(h & 0x7FFFFFFF);
            }
        }

        public static bool IsMarketDay(Settlement s)
        {
            if (s == null || !s.IsTown || !BattleSettings.MarketDays) return false;
            if (ForcedMarketDays.Contains(s.StringId)) return true;
            return IsMarketDayOn(s, CampaignTime.Now.GetDayOfWeek);
        }

        /// <summary>Whether the town keeps market on this weekday (0-6).</summary>
        public static bool IsMarketDayOn(Settlement s, int dayOfWeek) => s != null && s.IsTown && Stable(s.StringId) % 7 == dayOfWeek % 7;

        /// <summary>The feast a settlement's culture keeps today, or null.</summary>
        public static string HolyDay(Settlement s)
        {
            if (s?.Culture == null || !BattleSettings.HolyDays) return null;
            string id = s.Culture.StringId;
            bool today = ForcedHolyDays.Contains(id) || Stable("feast " + id) % Math.Max(1, CampaignTime.DaysInSeason) == CampaignTime.Now.GetDayOfSeason;
            if (!today) return null;
            return CultureAdjective.TryGetValue(id, out string adj) ? $"the {adj} feast day" : $"the feast day of {s.Culture.Name}";
        }

        public static bool HasTournament(Settlement s) => s != null && s.IsTown && s.Town != null && s.Town.HasTournament;

        /// <summary>The share of its usual crowd a settlement has out now (Townsfolk).</summary>
        public static float CrowdScale(string settlementId, string kind, DayPhase phase)
        {
            if (!BattleSettings.Routines) return 1f;
            bool village = kind == "village";
            float f;
            switch (phase)
            {
                case DayPhase.Night: f = village ? 0.15f : 0.25f; break;
                case DayPhase.Dawn: f = village ? 0.8f : 0.6f; break;
                case DayPhase.Morning: f = village ? 0.9f : 1.2f; break;
                case DayPhase.Afternoon: f = 1f; break;
                default: f = village ? 0.7f : 0.8f; break;
            }
            Settlement s = Settlement.Find(settlementId);
            if (s == null || phase == DayPhase.Night) return f;
            if ((phase == DayPhase.Dawn || phase == DayPhase.Morning) && IsMarketDay(s)) f *= 1.8f;
            if (HolyDay(s) != null) f *= 1.4f;
            if (HasTournament(s)) f *= 1.5f;
            return Math.Min(2.5f, f);
        }

        /// <summary>The occasions' share alone, without the hour's: market day mornings 1.8, a feast day 1.4, a tournament 1.5
        /// (1: nothing special). A visited town's native cast already fills its streets; on these days the strollers beside
        /// it are this much more of the usual crowd (Townsfolk.Target).</summary>
        public static float OccasionScale(string settlementId, DayPhase phase)
        {
            if (!BattleSettings.Routines) return 1f;
            Settlement s = Settlement.Find(settlementId);
            if (s == null || phase == DayPhase.Night) return 1f;
            float f = 1f;
            if ((phase == DayPhase.Dawn || phase == DayPhase.Morning) && IsMarketDay(s)) f *= 1.8f;
            if (HolyDay(s) != null) f *= 1.4f;
            if (HasTournament(s)) f *= 1.5f;
            return Math.Min(2.5f, f);
        }

        /// <summary>What is on in a settlement today, for the message as the player arrives (null: nothing).</summary>
        public static string Occasion(Settlement s)
        {
            if (s == null) return null;
            var parts = new List<string>();
            if (IsMarketDay(s)) parts.Add("it is market day: the square is busy until noon");
            string feast = HolyDay(s);
            if (feast != null) parts.Add(BattleSettings.AliveContestsFeast && BattleSettings.AliveContests && s.IsTown ? $"{s.Name} keeps {feast}, with contests on the field outside the gate" : $"{s.Name} keeps {feast}");
            if (HasTournament(s)) parts.Add("a tournament is being held: the streets are crowded");
            return parts.Count == 0 ? null : $"{s.Name}: {string.Join("; ", parts)}.";
        }

        private static int _bellEvent = -2;
        public static int BellsRung { get; private set; }

        /// <summary>The holy-day bells over a settlement (nothing if the configured event does not exist).</summary>
        public static bool RingBells(Vec3 at)
        {
            if (_bellEvent == -2)
            {
                _bellEvent = SoundEvent.GetEventIdFromString(BattleSettings.HolyDayBells);
                if (_bellEvent < 0) Log.Info($"festivals: no sound event {BattleSettings.HolyDayBells} -- holy days ring no bells (holy_day_bells)");
            }
            if (_bellEvent < 0) return false;
            SoundManager.StartOneShotEvent(BattleSettings.HolyDayBells, in at);
            BellsRung++;
            return true;
        }
    }
}
