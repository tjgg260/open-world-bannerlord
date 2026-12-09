using System;
using CalradiaWorldEngine.Gameplay.Enlisted;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// R-112, enlisting in a lord's army (tools/design/ENLISTED.md sections 4.1 to 4.6): the rank ladder's thresholds both ways, promotion
    /// barred by offences, the pay table (native's wage table by tier), arrears, the loot share by rank, the offence ladder, desertion
    /// against discharge, the refuse rules. Enlisted/ServiceRules.cs, no game types.
    /// </summary>
    public class ServiceRulesTests
    {
        private static ServiceRecord Rec(Rank rank = Rank.Recruit, int days = 0, int fights = 0, int kills = 0, int deeds = 0, int command = 0,
                                         int drills = 0, int watches = 0)
            => new ServiceRecord { Rank = rank, DaysServed = days, Fights = fights, Kills = kills, Deeds = deeds, CommandDeeds = command,
                                   Drills = drills, Watches = watches, DayEnlisted = 1 };

        // ---------------------------------------------------------------- pay: native's wage table

        [Theory]
        [InlineData(0, 1)]
        [InlineData(1, 2)]
        [InlineData(2, 3)]
        [InlineData(3, 5)]
        [InlineData(4, 8)]
        [InlineData(5, 12)]
        [InlineData(6, 17)]
        [InlineData(7, 23)]
        [InlineData(9, 23)]
        [InlineData(-1, 1)]
        public void NativeWage_IsTheGamesTable(int tier, int gold) => Assert.Equal(gold, ServiceRules.NativeWage(tier));

        [Theory]
        [InlineData(Rank.Recruit, 0, 1, 2)]
        [InlineData(Rank.Soldier, 5, 2, 3)]
        [InlineData(Rank.Soldier, 14, 2, 3)]
        [InlineData(Rank.Soldier, 15, 3, 5)]
        [InlineData(Rank.Veteran, 40, 4, 8)]
        [InlineData(Rank.Sergeant, 70, 5, 12)]
        [InlineData(Rank.Officer, 130, 6, 17)]
        public void RankIsPaidAtItsTier(Rank rank, int days, int tier, int perDay)
        {
            Assert.Equal(tier, ServiceRules.Tier(rank, days));
            Assert.Equal(perDay, ServiceRules.PayPerDay(rank, days));
            Assert.Equal(ServiceRules.NativeWage(tier), ServiceRules.PayPerDay(rank, days));
        }

        [Fact]
        public void PayNeverFallsGoingUpTheLadder()
        {
            int last = 0;
            foreach (Rank r in new[] { Rank.Recruit, Rank.Soldier, Rank.Veteran, Rank.Sergeant, Rank.Officer })
            {
                int p = ServiceRules.PayPerDay(r, 20);
                Assert.True(p >= last);
                last = p;
            }
        }

        [Fact]
        public void EarnDay_CountsTheDayAndEarnsTheRanksPay()
        {
            ServiceRecord r = Rec(Rank.Recruit);
            ServiceRules.EarnDay(r);
            ServiceRules.EarnDay(r);
            Assert.Equal(2, r.DaysServed);
            Assert.Equal(4, r.PayOwed);                 // 2 a day at tier 1
        }

        // ---------------------------------------------------------------- arrears and pay day

        [Fact]
        public void PayDay_PaysInFullWhenTheLordCan()
        {
            ServiceRecord r = Rec();
            r.PayOwed = 14;
            Assert.Equal(14, ServiceRules.PayDay(r, 8, lordGold: 500));
            Assert.Equal(0, r.PayOwed);
            Assert.Equal(0, r.PayDaysMissed);
            Assert.Equal(8, r.LastPayDay);
        }

        [Fact]
        public void PayDay_ShortPayBuildsArrearsAndTheCampMutters()
        {
            ServiceRecord r = Rec();
            r.PayOwed = 14;
            Assert.Equal(5, ServiceRules.PayDay(r, 8, lordGold: 5));
            Assert.Equal(9, r.PayOwed);
            Assert.Equal(1, r.PayDaysMissed);
            Assert.Equal(1, ServiceRules.PayMood(r));   // grumbling
            r.PayOwed += 14;
            Assert.Equal(0, ServiceRules.PayDay(r, 15, lordGold: 0));
            Assert.Equal(2, r.PayDaysMissed);
            Assert.Equal(2, ServiceRules.PayMood(r));   // muttering: past two pay days
        }

        [Fact]
        public void PayDay_PaidInFullClearsTheArrears()
        {
            ServiceRecord r = Rec();
            r.PayOwed = 30; r.PayDaysMissed = 2;
            ServiceRules.PayDay(r, 22, lordGold: 1000);
            Assert.Equal(0, r.PayDaysMissed);
            Assert.Equal(0, ServiceRules.PayMood(r));
        }

        [Fact]
        public void PayDay_NegativeGoldPaysNothingAndNothingOwedIsNotAMiss()
        {
            ServiceRecord r = Rec();
            r.PayOwed = 10;
            Assert.Equal(0, ServiceRules.PayDay(r, 8, lordGold: -50));
            Assert.Equal(10, r.PayOwed);
            ServiceRecord n = Rec();
            n.PayDaysMissed = 1;
            Assert.Equal(0, ServiceRules.PayDay(n, 8, lordGold: 0));
            Assert.Equal(0, n.PayDaysMissed);
        }

        [Fact]
        public void IsPayDay_AWeekAfterEnlistingAndAfterEachPayDay()
        {
            ServiceRecord r = Rec();                    // enlisted day 1
            Assert.False(ServiceRules.IsPayDay(r, 7));
            Assert.True(ServiceRules.IsPayDay(r, 8));
            ServiceRules.PayDay(r, 8, 100);
            Assert.False(ServiceRules.IsPayDay(r, 14));
            Assert.True(ServiceRules.IsPayDay(r, 15));
        }

        // ---------------------------------------------------------------- loot share by rank

        [Fact]
        public void LootShare_ARecruitTakesOneShareOfTheMensPool()
        {
            // 1000 taken; 25% to the men = 250; 101 men all one share: 250 / 101
            Assert.Equal(2, ServiceRules.LootShare(1000, 101, Rank.Recruit));
        }

        [Fact]
        public void LootShare_GrowsWithRankAndNeverExceedsThePool()
        {
            int last = -1;
            foreach (Rank r in new[] { Rank.Recruit, Rank.Soldier, Rank.Veteran, Rank.Sergeant, Rank.Officer })
            {
                int s = ServiceRules.LootShare(10000, 20, r);
                Assert.True(s >= last, r.ToString());
                Assert.True(s <= 10000 * ServiceRules.MenPoolFraction);
                last = s;
            }
        }

        [Fact]
        public void LootShare_OfficerFourSharesToARecruitsOne()
        {
            Assert.Equal(4f, ServiceRules.Shares(Rank.Officer) / ServiceRules.Shares(Rank.Recruit));
        }

        [Theory]
        [InlineData(0, 100)]
        [InlineData(-5, 100)]
        [InlineData(1000, 0)]
        public void LootShare_NothingTakenOrNoMenIsNothing(int takings, int men) => Assert.Equal(0, ServiceRules.LootShare(takings, men, Rank.Soldier));

        [Fact]
        public void LootShare_TheOnlyManInTheArmyTakesThePool()
        {
            Assert.Equal(250, ServiceRules.LootShare(1000, 1, Rank.Recruit));
        }

        // ---------------------------------------------------------------- the rank ladder

        [Fact]
        public void Soldier_NeedsFiveDaysAFightTwoDrillsAndFiveCleanDays()
        {
            Assert.True(ServiceRules.Qualifies(Rec(Rank.Recruit, days: 5, fights: 1, drills: 2), 6, 0));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Recruit, days: 4, fights: 1, drills: 2), 6, 0));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Recruit, days: 5, fights: 0, drills: 2), 6, 0));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Recruit, days: 5, fights: 1, drills: 1), 6, 0));
            ServiceRecord offended = Rec(Rank.Recruit, days: 5, fights: 1, drills: 2);
            offended.Offences.Add(3);                   // an offence on day 3, today day 6: inside five days
            Assert.False(ServiceRules.Qualifies(offended, 6, 0));
            Assert.True(ServiceRules.Qualifies(offended, 8, 0));   // five days on, clean again
        }

        [Fact]
        public void Veteran_NeedsTwentyFiveDaysFourFightsAWatchAndKillsOrADeed()
        {
            Assert.True(ServiceRules.Qualifies(Rec(Rank.Soldier, 25, 4, kills: 15, watches: 1), 30, 0));
            Assert.True(ServiceRules.Qualifies(Rec(Rank.Soldier, 25, 4, kills: 5, deeds: 1, watches: 1), 30, 0));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Soldier, 25, 4, kills: 14, watches: 1), 30, 0));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Soldier, 25, 4, kills: 5, deeds: 0, watches: 1), 30, 0));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Soldier, 24, 4, kills: 15, watches: 1), 30, 0));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Soldier, 25, 3, kills: 15, watches: 1), 30, 0));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Soldier, 25, 4, kills: 15, watches: 0), 30, 0));
        }

        [Fact]
        public void Sergeant_NeedsSixtyDaysEightFightsADeedAndLeadershipTwentyFive()
        {
            Assert.True(ServiceRules.Qualifies(Rec(Rank.Veteran, 60, 8, deeds: 1), 70, 25));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Veteran, 59, 8, deeds: 1), 70, 25));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Veteran, 60, 7, deeds: 1), 70, 25));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Veteran, 60, 8, deeds: 0), 70, 25));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Veteran, 60, 8, deeds: 1), 70, 24));
        }

        [Fact]
        public void Officer_NeedsAHundredAndTwentyDaysTwelveFightsACommandDeedAndLeadershipFifty()
        {
            Assert.True(ServiceRules.Qualifies(Rec(Rank.Sergeant, 120, 12, command: 1), 130, 50));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Sergeant, 119, 12, command: 1), 130, 50));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Sergeant, 120, 11, command: 1), 130, 50));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Sergeant, 120, 12, command: 0, deeds: 5), 130, 50));   // a plain deed is not a command deed
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Sergeant, 120, 12, command: 1), 130, 49));
        }

        [Fact]
        public void NobodyIsPromotedPastOfficer()
        {
            Assert.Null(ServiceRules.NextRank(Rank.Officer));
            Assert.False(ServiceRules.Qualifies(Rec(Rank.Officer, 999, 99, 99, 99, 99, 99, 99), 1000, 100));
        }

        [Fact]
        public void TryPromote_GoesOneStepAtATimeAndStampsTheDay()
        {
            ServiceRecord r = Rec(Rank.Recruit, days: 200, fights: 50, kills: 100, deeds: 5, command: 5, drills: 20, watches: 5);
            Assert.Equal((Rank?)Rank.Soldier, ServiceRules.TryPromote(r, 210, 100));
            Assert.Equal(210, r.LastPromotionDay);
            Assert.Equal((Rank?)Rank.Veteran, ServiceRules.TryPromote(r, 210, 100));
            Assert.Equal((Rank?)Rank.Sergeant, ServiceRules.TryPromote(r, 210, 100));
            Assert.Equal((Rank?)Rank.Officer, ServiceRules.TryPromote(r, 210, 100));
            Assert.Null(ServiceRules.TryPromote(r, 210, 100));
        }

        [Fact]
        public void ThreeOffencesInAWeekBarPromotion()
        {
            ServiceRecord r = Rec(Rank.Soldier, 25, 4, kills: 15, watches: 1);
            Assert.True(ServiceRules.Qualifies(r, 30, 0));
            r.Offences.AddRange(new[] { 24, 26, 28 });
            Assert.True(ServiceRules.PromotionBarred(r, 30));
            Assert.False(ServiceRules.Qualifies(r, 30, 0));
            Assert.False(ServiceRules.PromotionBarred(r, 33));       // only day 28 is inside a week of day 33 (day 26 is exactly 7 back)
            Assert.True(ServiceRules.Qualifies(r, 33, 0));
        }

        // ---------------------------------------------------------------- the offence ladder

        [Fact]
        public void Ladder_WarningThenStoppageThenFloggingThenGuardhouse()
        {
            ServiceRecord r = Rec();
            Assert.Equal(Punishment.Warning, ServiceRules.Offend(r, OffenceKind.Straggling, 10));
            Assert.Equal(Punishment.Stoppage, ServiceRules.Offend(r, OffenceKind.Straggling, 11));
            Assert.Equal(Punishment.Flogging, ServiceRules.Offend(r, OffenceKind.Straggling, 12));
            Assert.Equal(Punishment.Guardhouse, ServiceRules.Offend(r, OffenceKind.Straggling, 13));
            Assert.Equal(Punishment.Guardhouse, ServiceRules.Offend(r, OffenceKind.Straggling, 14));
            Assert.Equal(5, r.Offences.Count);
        }

        [Fact]
        public void TheKindsMinimumHolds()
        {
            Assert.Equal(Punishment.Stoppage, ServiceRules.PunishmentFor(Rec(), OffenceKind.BrokeRanks, 10));
            Assert.Equal(Punishment.Flogging, ServiceRules.PunishmentFor(Rec(), OffenceKind.Ran, 10));
            Assert.Equal(Punishment.Flogging, ServiceRules.PunishmentFor(Rec(), OffenceKind.DrunkOnWatch, 10));
            Assert.Equal(Punishment.Warning, ServiceRules.PunishmentFor(Rec(), OffenceKind.Absence, 10));
        }

        [Fact]
        public void TheLadderForgetsAfterAMonth()
        {
            ServiceRecord r = Rec();
            r.Offences.AddRange(new[] { 1, 2, 3 });
            Assert.Equal(Punishment.Guardhouse, ServiceRules.PunishmentFor(r, OffenceKind.Straggling, 10));
            Assert.Equal(Punishment.Warning, ServiceRules.PunishmentFor(r, OffenceKind.Straggling, 40));   // all older than 30 days
        }

        [Fact]
        public void SixInAMonthIsDismissal()
        {
            ServiceRecord r = Rec();
            for (int d = 10; d < 15; d++) ServiceRules.Offend(r, OffenceKind.Straggling, d);
            Assert.Equal(5, r.Offences.Count);
            Assert.Equal(Punishment.Dismissal, ServiceRules.PunishmentFor(r, OffenceKind.Straggling, 16));
            Assert.False(ServiceRules.BadRecord(r, 16));
            ServiceRules.Offend(r, OffenceKind.Straggling, 16);
            Assert.True(ServiceRules.BadRecord(r, 16));
        }

        [Fact]
        public void AStoppageWithholdsThreeDaysPay()
        {
            ServiceRecord r = Rec();
            ServiceRules.Offend(r, OffenceKind.Straggling, 10);           // warning
            Assert.Equal(Punishment.Stoppage, ServiceRules.Offend(r, OffenceKind.Straggling, 11));
            Assert.Equal(3, r.StoppageDays);
            for (int i = 0; i < 3; i++) ServiceRules.EarnDay(r);
            Assert.Equal(0, r.PayOwed);
            ServiceRules.EarnDay(r);
            Assert.Equal(2, r.PayOwed);
            Assert.Equal(4, r.DaysServed);
        }

        [Fact]
        public void FloggingAndGuardhouseKeepAManOutADay()
        {
            Assert.Equal(0, ServiceRules.DaysOut(Punishment.Warning));
            Assert.Equal(0, ServiceRules.DaysOut(Punishment.Stoppage));
            Assert.Equal(1, ServiceRules.DaysOut(Punishment.Flogging));
            Assert.Equal(1, ServiceRules.DaysOut(Punishment.Guardhouse));
        }

        // ---------------------------------------------------------------- the refuse rules

        private static EnlistContext Ok() => new EnlistContext
        {
            LordHasArmy = true, LordIsArmyLeader = true, PlayerKingdomId = null, LordKingdomId = "empire",
            ArmyParties = 4, ArmyPartyCap = 10,
        };

        [Fact]
        public void AFreeManMayServeALordWithAnArmy() => Assert.Equal(Refusal.None, ServiceRules.Refuse(Ok()));

        [Fact]
        public void AVassalOfThatKingdomMayServe()
        {
            EnlistContext c = Ok(); c.PlayerKingdomId = "empire";
            Assert.Equal(Refusal.None, ServiceRules.Refuse(c));
        }

        [Fact]
        public void EachRefusalHasItsOwnReason()
        {
            EnlistContext c;
            c = Ok(); c.AlreadyServing = true; Assert.Equal(Refusal.AlreadyServing, ServiceRules.Refuse(c));
            c = Ok(); c.PlayerIsPrisoner = true; Assert.Equal(Refusal.Prisoner, ServiceRules.Refuse(c));
            c = Ok(); c.LordHasArmy = false; Assert.Equal(Refusal.NoArmy, ServiceRules.Refuse(c));
            c = Ok(); c.LordIsArmyLeader = false; Assert.Equal(Refusal.NotLeader, ServiceRules.Refuse(c));
            c = Ok(); c.PlayerKingdomId = "battania"; Assert.Equal(Refusal.OtherKingdom, ServiceRules.Refuse(c));
            c = Ok(); c.AtWarWithLordKingdom = true; Assert.Equal(Refusal.AtWar, ServiceRules.Refuse(c));
            c = Ok(); c.CrimeRating = 30; Assert.Equal(Refusal.Wanted, ServiceRules.Refuse(c));
            c = Ok(); c.ArmyParties = 10; Assert.Equal(Refusal.ArmyFull, ServiceRules.Refuse(c));
            c = Ok(); c.MenUnderPlayer = 1; Assert.Equal(Refusal.LeadsMen, ServiceRules.Refuse(c));
        }

        [Fact]
        public void JustUnderTheLimitsIsFine()
        {
            EnlistContext c = Ok(); c.CrimeRating = 29; c.ArmyParties = 9;
            Assert.Equal(Refusal.None, ServiceRules.Refuse(c));
        }

        [Fact]
        public void TheFirstReasonInOrderWins()
        {
            EnlistContext c = Ok(); c.AtWarWithLordKingdom = true; c.CrimeRating = 90; c.MenUnderPlayer = 50; c.ArmyParties = 10;
            Assert.Equal(Refusal.AtWar, ServiceRules.Refuse(c));
        }

        [Fact]
        public void NoCapMeansNoLimit()
        {
            EnlistContext c = Ok(); c.ArmyPartyCap = 0; c.ArmyParties = 99;
            Assert.Equal(Refusal.None, ServiceRules.Refuse(c));
        }

        // ---------------------------------------------------------------- leaving: desertion against discharge

        [Fact]
        public void LeavingTheLeashWithoutLeaveIsDesertionWhateverTheRecord()
        {
            ServiceRecord r = Rec(Rank.Sergeant, 90, 10, deeds: 3);
            Assert.Equal(Leaving.Desertion, ServiceRules.Decide(LeaveCause.LeftWithoutLeave, r, 100, armyInSettlement: true));
        }

        [Fact]
        public void AskedDischarge_AfterTheTermIsHonourable_BeforeIt_ReleasedInTownAndRefusedInTheField()
        {
            ServiceRecord served = Rec(Rank.Soldier, ServiceRules.TermDays);
            Assert.Equal(Leaving.Honourable, ServiceRules.Decide(LeaveCause.AskedDischarge, served, 40, armyInSettlement: false));
            ServiceRecord fresh = Rec(Rank.Recruit, ServiceRules.TermDays - 1);
            Assert.Equal(Leaving.Released, ServiceRules.Decide(LeaveCause.AskedDischarge, fresh, 40, armyInSettlement: true));
            Assert.Equal(Leaving.Refused, ServiceRules.Decide(LeaveCause.AskedDischarge, fresh, 40, armyInSettlement: false));
        }

        [Fact]
        public void ABadRecordIsDismissedWhateverHeAsks()
        {
            ServiceRecord r = Rec(Rank.Soldier, 50);
            for (int d = 30; d < 36; d++) r.Offences.Add(d);
            Assert.Equal(Leaving.Dismissal, ServiceRules.Decide(LeaveCause.AskedDischarge, r, 36, true));
            Assert.Equal(Leaving.Dismissal, ServiceRules.Decide(LeaveCause.ArmyEnded, r, 36, true));
            Assert.Equal(Leaving.Dismissal, ServiceRules.Decide(LeaveCause.BadRecord, Rec(), 36, true));
        }

        [Fact]
        public void TheArmyEndingOrTheLordFallingIsNoBlame()
        {
            Assert.Equal(Leaving.Honourable, ServiceRules.Decide(LeaveCause.ArmyEnded, Rec(Rank.Soldier, 5), 10, false));
            Assert.Equal(Leaving.Released, ServiceRules.Decide(LeaveCause.LordFell, Rec(Rank.Recruit, 4), 10, false));
        }

        [Fact]
        public void PayAtLeaving_HonourableDischargeRelease_DismissalAndDesertionPayNothing()
        {
            ServiceRecord r = Rec(Rank.Veteran, 40);            // tier 4: 8 a day
            r.PayOwed = 20;
            Assert.Equal(8 * 7 + 8 * 4, ServiceRules.DischargePay(r));   // a week's pay, and a day's for each ten days served
            Assert.Equal(20 + 88, ServiceRules.PayAtLeaving(Leaving.Honourable, r));
            Assert.Equal(20, ServiceRules.PayAtLeaving(Leaving.Released, r));
            Assert.Equal(0, ServiceRules.PayAtLeaving(Leaving.Dismissal, r));
            Assert.Equal(0, ServiceRules.PayAtLeaving(Leaving.Desertion, r));
            Assert.Equal(0, ServiceRules.PayAtLeaving(Leaving.Refused, r));
        }

        [Fact]
        public void KitIsKeptOnlyOnADecoratedHonourableDischarge()
        {
            Assert.True(ServiceRules.KeepsKit(Leaving.Honourable, Rec(Rank.Soldier, 40, deeds: 1)));
            Assert.True(ServiceRules.KeepsKit(Leaving.Honourable, Rec(Rank.Sergeant, 70)));
            Assert.False(ServiceRules.KeepsKit(Leaving.Honourable, Rec(Rank.Soldier, 40)));
            Assert.False(ServiceRules.KeepsKit(Leaving.Released, Rec(Rank.Officer, 200, deeds: 5)));
            Assert.False(ServiceRules.KeepsKit(Leaving.Desertion, Rec(Rank.Officer, 200, deeds: 5)));
        }

        [Fact]
        public void DesertionCostsMoreThePlainerTheRank()
        {
            Assert.Equal(20, ServiceRules.DesertionCrimeRating(Rank.Recruit));
            Assert.Equal(40, ServiceRules.DesertionCrimeRating(Rank.Officer));
            Assert.Equal(-10, ServiceRules.DesertionRelation(Rank.Recruit));
            Assert.Equal(-30, ServiceRules.DesertionRelation(Rank.Officer));
            // never a fall going up the ranks, and a sergeant's desertion alone makes him wanted (the refuse rule reads 30)
            Assert.True(ServiceRules.DesertionCrimeRating(Rank.Sergeant) >= ServiceRules.WantedCrimeRating);
            Assert.True(ServiceRules.DesertionCrimeRating(Rank.Recruit) < ServiceRules.WantedCrimeRating);
        }

        [Fact]
        public void OffencesWithin_CountsOnlyTheWindow()
        {
            ServiceRecord r = Rec();
            r.Offences.AddRange(new[] { 1, 5, 9 });
            Assert.Equal(3, r.OffencesWithin(10, 30));
            Assert.Equal(2, r.OffencesWithin(10, 6));      // days 5 and 9 (10-5=5 < 6; 10-1=9 not)
            Assert.Equal(0, r.OffencesWithin(10, 1));
        }
    }
}
