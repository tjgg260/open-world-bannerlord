using System.Collections.Generic;
using CalradiaWorldEngine;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>physx_uncached_sets: when a tracked shape set may be released (PhysxShapeSetRules; no engine here).</summary>
    public class PhysxShapeSetRulesTests
    {
        private const int G = PhysxShapeSetRules.GraceMs, C = PhysxShapeSetRules.ConfirmMs;
        private const long Set = 0x1000, Cache = 0x9000;

        [Fact]
        public void AYoungSetIsNeverLookedAtOrReleased()
        {
            var r = new PhysxShapeSetRules(false);
            r.OnMade(Set, Cache, 0);
            Assert.Equal(0, r.NextDue(G - 1, out _));
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G - 1));   // (made a moment before its shapes are attached)
            Assert.False(r.Look(Set, ShapeSetLook.Gone, G - 1));
            Assert.Equal(1, r.Tracked);
        }

        [Fact]
        public void ReleasedOnlyAfterTwoUnusedLooksTheConfirmTimeApart()
        {
            var r = new PhysxShapeSetRules(false);
            r.OnMade(Set, Cache, 0);
            Assert.Equal(Set, r.NextDue(G, out long cache));
            Assert.Equal(Cache, cache);
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G));           // first unused look: only noted
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G + C - 1));   // not yet
            Assert.True(r.Look(Set, ShapeSetLook.Unused, G + C));
            r.OnReleased(Set, 3);
            Assert.Equal(0, r.Tracked);
            Assert.Equal(1, r.Released);
            Assert.Equal(3, r.ReleasedShapes);
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G + 5 * C));   // gone from the table: nothing twice
        }

        [Fact]
        public void InUseBetweenTwoUnusedLooksStartsTheWaitAgain()
        {
            var r = new PhysxShapeSetRules(false);
            r.OnMade(Set, Cache, 0);
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G));
            Assert.False(r.Look(Set, ShapeSetLook.InUse, G + 100));      // the make-then-attach gap: not "back in use"
            Assert.Equal(0, r.BackInUse);
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G + C + 50));  // unused again: the wait starts here
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G + C + 100));
            Assert.True(r.Look(Set, ShapeSetLook.Unused, G + 2 * C + 50));
        }

        [Fact]
        public void ObserveModeReleasesNothingAndCountsASetUsedAgain()
        {
            var r = new PhysxShapeSetRules(true);
            r.OnMade(Set, Cache, 0);
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G));
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G + C));       // would be released here
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G + 2 * C));
            Assert.Equal(1, r.Released);                                 // counted once
            Assert.Equal(1, r.Tracked);
            Assert.False(r.Look(Set, ShapeSetLook.InUse, G + 3 * C));    // the answer the observe run is for
            Assert.Equal(1, r.BackInUse);
            Assert.Equal(3 * C, r.BackInUseLongestMs);
        }

        [Fact]
        public void TheEnginesOwnDestroyAndAGoneLookDropTheSet()
        {
            var r = new PhysxShapeSetRules(false);
            r.OnMade(Set, Cache, 0);
            r.OnMade(Set + 0x40, Cache, 0);
            r.OnDestroyed(Set);
            r.OnDestroyed(0x7777);                                       // a set we never tracked (a cached one): ignored
            Assert.Equal(1, r.EngineFreed);
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G + 5 * C));
            Assert.False(r.Look(Set + 0x40, ShapeSetLook.Gone, G));      // its world ended, or it is no set any more
            Assert.Equal(1, r.Dropped);
            Assert.Equal(0, r.Tracked);
        }

        [Fact]
        public void ASetMadeAgainAtATrackedAddressIsYoungAgain()
        {
            var r = new PhysxShapeSetRules(false);
            r.OnMade(Set, Cache, 0);
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G));
            r.OnMade(Set, Cache + 8, G + 5);                             // (the engine freed and reused the block without a destroy we saw)
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G + C + 5));   // young: not looked at
            Assert.Equal(0, r.NextDue(G + C + 5, out _));
            Assert.Equal(Set, r.NextDue(2 * G + 5, out long cache));
            Assert.Equal(Cache + 8, cache);
        }

        [Fact]
        public void ARoundVisitsEveryDueSetOnce()
        {
            var r = new PhysxShapeSetRules(false);
            for (int i = 0; i < 100; i++) r.OnMade(Set + 0x40 * i, Cache, i < 50 ? 0 : G);   // half of them still young at G
            var seen = new HashSet<long>();
            for (long s; (s = r.NextDue(G, out _)) != 0;) Assert.True(seen.Add(s));
            Assert.Equal(50, seen.Count);
            var again = new HashSet<long>();
            for (long s; (s = r.NextDue(2 * G, out _)) != 0;) Assert.True(again.Add(s));   // a new round: all are due now
            Assert.Equal(100, again.Count);
        }

        [Fact]
        public void TheWrapOfTheTickCountDoesNotAgeOrFreezeASet()
        {
            var r = new PhysxShapeSetRules(false);
            int made = int.MaxValue - 5000;
            r.OnMade(Set, Cache, made);
            Assert.False(r.Look(Set, ShapeSetLook.Unused, unchecked(made + G - 1)));
            Assert.False(r.Look(Set, ShapeSetLook.Unused, unchecked(made + G)));           // past the wrap
            Assert.True(r.Look(Set, ShapeSetLook.Unused, unchecked(made + G + C)));
        }

        private const long Actor = 0x7000, Actor2 = 0x7100, Bone = 0x7800;

        [Fact]
        public void DrainDecodesGivenAndDiedEvents()
        {
            const int slots = 16;
            long[] ring = { Set, Cache, 0x500, 0, Actor | 3, Set, 0, 0, Actor | 2, Set, 0, 0, 0, 0, 0, 0 };
            var r = new PhysxShapeSetRules(true);
            long read = r.Drain(i => ring[i], 0, 12, slots, 0, out _);
            Assert.Equal(12, read);
            Assert.Equal(1, r.Made);
            Assert.Equal(1, r.Given);
            Assert.Equal(1, r.GivenTracked);
            Assert.Equal(1, r.ActorDeaths);
            Assert.Equal(1, r.NewRuleCandidates);
            Assert.True(r.PassesNewRule(Set));
            Assert.Equal(1, r.Tracked);   // a death does not untrack: the destroyed event does
        }

        [Fact]
        public void NewRuleNeedsOneOwnerDeadWithNoBone()
        {
            var r = new PhysxShapeSetRules(true);
            r.OnMade(Set, Cache, 0);
            r.OnGiven(Actor, Set);
            r.OnActorDied(Actor, Set, Bone);                  // the skeleton kind: never a candidate
            Assert.False(r.PassesNewRule(Set));
            Assert.Equal(1, r.BoneDeaths);

            r.OnMade(Set + 0x40, Cache, 0);
            r.OnGiven(Actor, Set + 0x40);
            r.OnGiven(Actor2, Set + 0x40);                    // two owners: never a candidate
            r.OnActorDied(Actor2, Set + 0x40, 0);
            Assert.False(r.PassesNewRule(Set + 0x40));
            Assert.Equal(2, r.MostGiven);

            r.OnMade(Set + 0x80, Cache, 0);
            r.OnActorDied(Actor, Set + 0x80, 0);              // a death whose hand-over was never seen
            Assert.False(r.PassesNewRule(Set + 0x80));
            Assert.Equal(1, r.DeathsOwnerUnseen);

            r.OnMade(Set + 0xC0, Cache, 0x500, true, 0);
            r.OnGiven(Actor, Set + 0xC0);
            r.OnActorDied(Actor, Set + 0xC0, 0);              // the cached kind: never a candidate
            Assert.False(r.PassesNewRule(Set + 0xC0));
            Assert.Equal(0, r.NewRuleCandidates);
        }

        [Fact]
        public void ADeathOfAnotherActorDoesNotCountForTheOwner()
        {
            var r = new PhysxShapeSetRules(true);
            r.OnMade(Set, Cache, 0);
            r.OnGiven(Actor, Set);
            r.OnActorDied(Actor2, Set, 0);
            Assert.False(r.PassesNewRule(Set));
        }

        [Fact]
        public void TheOldRulesSetsAreSplitByTheirOwner()
        {
            var r = new PhysxShapeSetRules(true);
            r.OnMade(Set, Cache, 0); r.OnGiven(Actor, Set);                                   // owner alive
            r.OnMade(Set + 0x40, Cache, 0); r.OnGiven(Actor2, Set + 0x40); r.OnActorDied(Actor2, Set + 0x40, 0);   // owner dead
            r.OnMade(Set + 0x80, Cache, 0);                                                   // never seen
            foreach (long s in new[] { Set, Set + 0x40, Set + 0x80 })
            {
                r.Look(s, ShapeSetLook.Unused, G);
                r.Look(s, ShapeSetLook.Unused, G + C);
            }
            Assert.Equal(3, r.Released);
            Assert.Equal(1, r.OldRuleOwnerAlive);
            Assert.Equal(1, r.OldRuleOwnerDead);
            Assert.Equal(1, r.OldRuleOwnerUnseen);
        }

        [Fact]
        public void DrainReadsMadeAndDestroyedEventsInOrder()
        {
            const int slots = 16;
            long[] ring = { Set, Cache, 0x500, 0, Set + 0x40, Cache, 0x500, 0, Set | 1, 0, 0, 0, 0, 0, 0, 0 };
            var r = new PhysxShapeSetRules(false);
            long read = r.Drain(i => ring[i], 0, 12, slots, 0, out long lost);
            Assert.Equal(12, read);
            Assert.Equal(0, lost);
            Assert.Equal(2, r.Made);
            Assert.Equal(1, r.EngineFreed);
            Assert.Equal(1, r.Tracked);
            // the ring wraps: the events at 12 and 16 live in slots 12..15 and 0..3
            ring[12] = Set + 0x80; ring[13] = Cache; ring[14] = 0x500; ring[15] = 0; ring[0] = (Set + 0x40) | 1;
            read = r.Drain(i => ring[i], read, 20, slots, 0, out lost);
            Assert.Equal(20, read);
            Assert.Equal(3, r.Made);
            Assert.Equal(2, r.EngineFreed);
            Assert.Equal(1, r.Tracked);
        }

        [Fact]
        public void DrainSkipsEventsOverwrittenByAFullRing()
        {
            const int slots = 8;
            long[] ring = { Set, Cache, 0, 0, Set + 0x40, Cache, 0, 0 };
            var r = new PhysxShapeSetRules(false);
            long read = r.Drain(i => ring[i], 0, 24, slots, 0, out long lost);   // 6 events written, the ring holds the last 2
            Assert.Equal(24, read);
            Assert.Equal(4, lost);
            Assert.Equal(2, r.Made);
        }

        [Fact]
        public void ACachedSetIsReleasedLikeAnyOtherAndKeepsItsBodyForTheRecord()
        {
            var r = new PhysxShapeSetRules(false);
            r.OnMade(Set, Cache, 0x500, true, 0);
            r.OnMade(Set + 0x40, Cache, 0x600, true, 0);
            Assert.Equal(0x500, r.BodyOf(Set));
            Assert.True(r.IsCooked(Set));
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G));
            Assert.True(r.Look(Set, ShapeSetLook.Unused, G + C));
            r.OnReleased(Set, 2);
            Assert.Equal(1, r.CookedReleased);
            Assert.Equal(0, r.Released);
            r.OnNoRecord(Set + 0x40);                                    // its record was not found: left alone, not tracked
            Assert.Equal(1, r.CookedNoRecord);
            Assert.Equal(0, r.Tracked);
            Assert.Equal(0, r.BodyOf(Set));
        }

        [Fact]
        public void ObservingACachedSetCountsItAndALookUpHit()
        {
            var r = new PhysxShapeSetRules(true);
            long asked = 0;
            r.OnCookedMade = (cache, body) => asked = body;
            r.OnMade(Set, Cache, 0x500, true, 0);
            Assert.Equal(0x500, asked);
            Assert.Equal(1, r.CookedMade);
            Assert.Equal(0, r.Made);
            r.OnMade(Set, Cache, 0x500, true, 50);                       // the look-up found it again
            Assert.Equal(1, r.CookedHits);
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G));
            Assert.False(r.Look(Set, ShapeSetLook.Unused, G + C));       // unused for the confirm time: counted, not released
            Assert.Equal(1, r.CookedUnused);
            Assert.Equal(0, r.Released);
            Assert.False(r.Look(Set, ShapeSetLook.InUse, G + 2 * C));
            Assert.Equal(1, r.CookedBackInUse);
            Assert.Equal(0, r.BackInUse);
            Assert.Equal(0, r.UnusedNow());
        }
    }
}
