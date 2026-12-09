using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Enlisted
{
    // R-112 (tools/design/ENLISTED.md): serving as a soldier in a lord's army. This file is the game-free part: the service record,
    // the rank ladder, the pay table, the loot share, the offence ladder, the refuse rules and how a soldier leaves. No TaleWorlds
    // types (tools/tests: ServiceRulesTests compiles it directly), so every threshold below is checked offline. The numbers are the
    // design's proposals (sections 4.4-4.6) and live in this one table so they can be tuned without touching the behaviour.

    public enum Rank { Recruit = 1, Soldier = 2, Veteran = 3, Sergeant = 4, Officer = 5 }

    public enum OffenceKind { Straggling, Absence, BrokeRanks, Ran, DrunkOnWatch }

    public enum Punishment { Warning, Stoppage, Flogging, Guardhouse, Dismissal }

    public enum DeedKind { Plain, Command }

    public enum Refusal { None, AlreadyServing, Prisoner, NoArmy, NotLeader, OtherKingdom, AtWar, Wanted, ArmyFull, LeadsMen }

    /// <summary>How a soldier goes (design 4.6).</summary>
    public enum Leaving { Honourable, Released, Dismissal, Desertion, Refused }

    /// <summary>Why the question of leaving came up.</summary>
    public enum LeaveCause { AskedDischarge, LeftWithoutLeave, ArmyEnded, LordFell, BadRecord }

    /// <summary>The service record (design 4.1): one JSON chunk when saved (Newtonsoft, like the other behaviours). Public fields
    /// so it serialises as it stands. Days are campaign days; <see cref="Offences"/> holds the day number of each offence.</summary>
    public sealed class ServiceRecord
    {
        public int Version = 1;
        public string LordStringId = "";    // the lord hero's StringId (a string, not a game type)
        public string ArmyKey = "";
        public string KingdomStringId = "";
        public Rank Rank = Rank.Recruit;
        public int DayEnlisted;
        public int DaysServed;
        public int Fights;
        public int Kills;
        public int Deeds;
        public int CommandDeeds;
        public int Drills;
        public int Watches;
        public int DrillsSincePromotion;
        public int LastPromotionDay;
        public List<int> Offences = new List<int>();
        public int PayOwed;                 // denars earned and not yet paid
        public int PayDaysMissed;           // pay days in a row the lord could not pay in full
        public int StoppageDays;            // days of pay still to be withheld (a "stoppage")
        public int LastPayDay;
        public bool KitIssued;

        public int OffencesWithin(int today, int days)
        {
            int n = 0;
            for (int i = 0; i < Offences.Count; i++) if (today - Offences[i] < days) n++;
            return n;
        }
    }

    /// <summary>What the service needs of the world when someone asks to enlist.</summary>
    public struct EnlistContext
    {
        public bool AlreadyServing;
        public bool PlayerIsPrisoner;
        public bool LordHasArmy;            // the lord leads an army or is in one
        public bool LordIsArmyLeader;       // the army is his (a member's army is led by someone else: serve that army's leader)
        public string PlayerKingdomId;      // null/"" = no kingdom (free); else the player's clan's kingdom
        public string LordKingdomId;
        public bool AtWarWithLordKingdom;   // the player's clan is at war with the lord's kingdom
        public int CrimeRating;             // the player's crime rating with the lord's kingdom
        public int ArmyParties;
        public int ArmyPartyCap;
        public int MenUnderPlayer;          // soldiers (not heroes) in the player's party
    }

    public static class ServiceRules
    {
        // ---- the tuning table ---------------------------------------------------------------------------------------------

        /// <summary>Crime rating at which a kingdom's lords will not take a man (native's "moderate" crime rating is 30).</summary>
        public const int WantedCrimeRating = 30;
        /// <summary>Days of service after which a discharge is honourable on request (before it: released, if the army is in a settlement).</summary>
        public const int TermDays = 30;
        /// <summary>Days between pay days (the paymaster's table).</summary>
        public const int PayDayEvery = 7;
        /// <summary>A stoppage withholds this many days of pay.</summary>
        public const int StoppageDaysWithheld = 3;
        /// <summary>The offences counted for the ladder and for "bars promotion": a week, and a month.</summary>
        public const int BarWindowDays = 7, BarCount = 3, LadderWindowDays = 30;
        /// <summary>Offences in the month past which the record is bad and the soldier is dismissed.</summary>
        public const int DismissalOffences = 6;
        /// <summary>The share of a won fight's takings the lord sets aside for his men (the rest is his).</summary>
        public const float MenPoolFraction = 0.25f;

        // ---- ranks, tiers and pay ---------------------------------------------------------------------------------------------

        /// <summary>Native's party wage by troop tier (DefaultPartyWageModel.GetCharacterWage): 0:1, 1:2, 2:3, 3:5, 4:8, 5:12, 6:17, 7+:23 a day.</summary>
        public static int NativeWage(int tier)
        {
            if (tier <= 0) return 1;
            switch (tier)
            {
                case 1: return 2;
                case 2: return 3;
                case 3: return 5;
                case 4: return 8;
                case 5: return 12;
                case 6: return 17;
                default: return 23;
            }
        }

        /// <summary>The troop tier a rank is paid and kitted at (design 4.5: soldier is tier 2-3, the second after 15 days).</summary>
        public static int Tier(Rank rank, int daysServed)
        {
            switch (rank)
            {
                case Rank.Recruit: return 1;
                case Rank.Soldier: return daysServed >= 15 ? 3 : 2;
                case Rank.Veteran: return 4;
                case Rank.Sergeant: return 5;
                default: return 6;
            }
        }

        /// <summary>Denars a day: native's wage table by the rank's tier (a soldier of a lord's army is not a mercenary, so no 1.5x).</summary>
        public static int PayPerDay(Rank rank, int daysServed) => NativeWage(Tier(rank, daysServed));

        /// <summary>Shares of the men's pool a soldier of this rank takes after a won fight (design 4.4: one for a recruit, up to four for an officer).</summary>
        public static float Shares(Rank rank)
        {
            switch (rank)
            {
                case Rank.Recruit: return 1f;
                case Rank.Soldier: return 1.5f;
                case Rank.Veteran: return 2f;
                case Rank.Sergeant: return 3f;
                default: return 4f;
            }
        }

        /// <summary>The player's loot share: the men's pool (<see cref="MenPoolFraction"/> of the takings) split over the army's men,
        /// each rank-and-file man one share and the player his rank's. <paramref name="armyMen"/> includes the player.</summary>
        public static int LootShare(int takings, int armyMen, Rank rank)
        {
            if (takings <= 0 || armyMen <= 0) return 0;
            double pool = takings * (double)MenPoolFraction;
            double mine = Shares(rank);
            double total = Math.Max(0, armyMen - 1) * 1.0 + mine;
            return (int)Math.Floor(pool * mine / total);
        }

        // ---- promotion ------------------------------------------------------------------------------------------------------

        /// <summary>The next rank up, or null at the top.</summary>
        public static Rank? NextRank(Rank r) => r >= Rank.Officer ? (Rank?)null : (Rank)((int)r + 1);

        /// <summary>Promotion is barred while three offences stand in the last week (design 4.6).</summary>
        public static bool PromotionBarred(ServiceRecord rec, int today) => rec.OffencesWithin(today, BarWindowDays) >= BarCount;

        /// <summary>True when the record meets the next rank's needs (design 4.5's table). One step at a time.</summary>
        public static bool Qualifies(ServiceRecord rec, int today, int leadership)
        {
            Rank? next = NextRank(rec.Rank);
            if (next == null || PromotionBarred(rec, today)) return false;
            switch (next.Value)
            {
                case Rank.Soldier:
                    return rec.DaysServed >= 5 && rec.Fights >= 1 && rec.Drills >= 2 && rec.OffencesWithin(today, 5) == 0;
                case Rank.Veteran:
                    return rec.DaysServed >= 25 && rec.Fights >= 4 && rec.Watches >= 1
                        && (rec.Kills >= 15 || (rec.Kills >= 5 && rec.Deeds >= 1));
                case Rank.Sergeant:
                    return rec.DaysServed >= 60 && rec.Fights >= 8 && rec.Deeds >= 1 && leadership >= 25;
                default:
                    return rec.DaysServed >= 120 && rec.Fights >= 12 && rec.CommandDeeds >= 1 && leadership >= 50;
            }
        }

        /// <summary>Promotes when qualified; returns the new rank, or null.</summary>
        public static Rank? TryPromote(ServiceRecord rec, int today, int leadership)
        {
            if (!Qualifies(rec, today, leadership)) return null;
            rec.Rank = NextRank(rec.Rank).Value;
            rec.LastPromotionDay = today;
            return rec.Rank;
        }

        // ---- days, pay and arrears ------------------------------------------------------------------------------------------

        /// <summary>A day served: counts the day and earns the rank's pay, unless a stoppage withholds it.</summary>
        public static void EarnDay(ServiceRecord rec)
        {
            rec.DaysServed++;
            if (rec.StoppageDays > 0) { rec.StoppageDays--; return; }
            rec.PayOwed += PayPerDay(rec.Rank, rec.DaysServed);
        }

        /// <summary>Pay day: the lord pays what he has, up to what is owed; short pay is arrears and counts a missed pay day.
        /// Returns the denars paid.</summary>
        public static int PayDay(ServiceRecord rec, int today, int lordGold)
        {
            rec.LastPayDay = today;
            if (rec.PayOwed <= 0) { rec.PayDaysMissed = 0; return 0; }
            int paid = Math.Max(0, Math.Min(rec.PayOwed, lordGold));
            rec.PayOwed -= paid;
            if (rec.PayOwed > 0) rec.PayDaysMissed++; else rec.PayDaysMissed = 0;
            return paid;
        }

        /// <summary>The camp's mood about pay: 0 content, 1 grumbling (one pay day short), 2 muttering (two or more, design 4.4).</summary>
        public static int PayMood(ServiceRecord rec) => rec.PayDaysMissed >= 2 ? 2 : rec.PayDaysMissed == 1 ? 1 : 0;

        /// <summary>True when it is a pay day: a week since the last, counted from the enlisting.</summary>
        public static bool IsPayDay(ServiceRecord rec, int today) => today - (rec.LastPayDay > 0 ? rec.LastPayDay : rec.DayEnlisted) >= PayDayEvery;

        // ---- offences -------------------------------------------------------------------------------------------------------

        /// <summary>The lightest punishment a kind of offence earns, whatever the record.</summary>
        public static Punishment Minimum(OffenceKind kind)
        {
            switch (kind)
            {
                case OffenceKind.Straggling: return Punishment.Warning;
                case OffenceKind.Absence: return Punishment.Warning;
                case OffenceKind.BrokeRanks: return Punishment.Stoppage;
                default: return Punishment.Flogging;     // ran, drunk on watch
            }
        }

        /// <summary>The punishment for the next offence: the ladder by offences in the last month (warning, stoppage, flogging,
        /// guardhouse), never below the kind's minimum, and dismissal once <see cref="DismissalOffences"/> stand in the month.</summary>
        public static Punishment PunishmentFor(ServiceRecord rec, OffenceKind kind, int today)
        {
            int prior = rec.OffencesWithin(today, LadderWindowDays);
            if (prior + 1 >= DismissalOffences) return Punishment.Dismissal;
            Punishment ladder = prior <= 0 ? Punishment.Warning : prior == 1 ? Punishment.Stoppage : prior == 2 ? Punishment.Flogging : Punishment.Guardhouse;
            Punishment min = Minimum(kind);
            return ladder >= min ? ladder : min;
        }

        /// <summary>Records the offence and its punishment (a stoppage starts withholding pay).</summary>
        public static Punishment Offend(ServiceRecord rec, OffenceKind kind, int today)
        {
            Punishment p = PunishmentFor(rec, kind, today);
            rec.Offences.Add(today);
            if (p == Punishment.Stoppage) rec.StoppageDays += StoppageDaysWithheld;
            return p;
        }

        /// <summary>Days a punishment keeps the man out of his duties (a flogging heals a day; the guardhouse is a day on bread and water).</summary>
        public static int DaysOut(Punishment p) => p == Punishment.Flogging || p == Punishment.Guardhouse ? 1 : 0;

        // ---- enlisting ------------------------------------------------------------------------------------------------------

        /// <summary>Why a man may not enlist (design 4.1, decisions D1, D2 and D7); None = he may. The first reason in this order wins.</summary>
        public static Refusal Refuse(EnlistContext c)
        {
            if (c.AlreadyServing) return Refusal.AlreadyServing;
            if (c.PlayerIsPrisoner) return Refusal.Prisoner;
            if (!c.LordHasArmy) return Refusal.NoArmy;
            if (!c.LordIsArmyLeader) return Refusal.NotLeader;
            bool free = string.IsNullOrEmpty(c.PlayerKingdomId);
            if (!free && !string.Equals(c.PlayerKingdomId, c.LordKingdomId, StringComparison.Ordinal)) return Refusal.OtherKingdom;
            if (c.AtWarWithLordKingdom) return Refusal.AtWar;
            if (c.CrimeRating >= WantedCrimeRating) return Refusal.Wanted;
            if (c.ArmyPartyCap > 0 && c.ArmyParties >= c.ArmyPartyCap) return Refusal.ArmyFull;
            if (c.MenUnderPlayer > 0) return Refusal.LeadsMen;
            return Refusal.None;
        }

        // ---- leaving --------------------------------------------------------------------------------------------------------

        /// <summary>A bad record: dismissal's ground (design 4.6): <see cref="DismissalOffences"/> offences in the month.</summary>
        public static bool BadRecord(ServiceRecord rec, int today) => rec.OffencesWithin(today, LadderWindowDays) >= DismissalOffences;

        /// <summary>How a soldier leaves. <paramref name="armyInSettlement"/>: the army is halted in a town or castle (a man may be
        /// released there; in the field he may not walk off).</summary>
        public static Leaving Decide(LeaveCause cause, ServiceRecord rec, int today, bool armyInSettlement)
        {
            switch (cause)
            {
                case LeaveCause.LeftWithoutLeave:
                    return Leaving.Desertion;
                case LeaveCause.BadRecord:
                    return Leaving.Dismissal;
                case LeaveCause.ArmyEnded:
                case LeaveCause.LordFell:
                    if (BadRecord(rec, today)) return Leaving.Dismissal;
                    return rec.DaysServed >= 5 ? Leaving.Honourable : Leaving.Released;
                default:   // AskedDischarge
                    if (BadRecord(rec, today)) return Leaving.Dismissal;
                    if (rec.DaysServed >= TermDays) return Leaving.Honourable;
                    return armyInSettlement ? Leaving.Released : Leaving.Refused;
            }
        }

        /// <summary>The pay of an honourable discharge: a week's pay at the rank, and a day's pay more for each ten days served.</summary>
        public static int DischargePay(ServiceRecord rec)
        {
            int perDay = PayPerDay(rec.Rank, rec.DaysServed);
            return perDay * PayDayEvery + perDay * (rec.DaysServed / 10);
        }

        /// <summary>Pay settled at leaving: an honourable discharge pays what is owed and the discharge pay; a release pays what is
        /// owed; dismissal and desertion pay nothing (design 4.6).</summary>
        public static int PayAtLeaving(Leaving how, ServiceRecord rec)
        {
            switch (how)
            {
                case Leaving.Honourable: return rec.PayOwed + DischargePay(rec);
                case Leaving.Released: return rec.PayOwed;
                default: return 0;
            }
        }

        /// <summary>Whether he keeps the army's kit: only on a decorated discharge (an honourable one with a deed to his name, or a sergeant or better).</summary>
        public static bool KeepsKit(Leaving how, ServiceRecord rec) => how == Leaving.Honourable && (rec.Deeds > 0 || rec.Rank >= Rank.Sergeant);

        /// <summary>What desertion costs: crime rating with his kingdom, relation with the lord (design 4.6, D6), and the patrols ride.</summary>
        public static int DesertionCrimeRating(Rank rank) => 20 + 5 * ((int)rank - 1);
        public static int DesertionRelation(Rank rank) => -(10 + 5 * ((int)rank - 1));
    }
}
