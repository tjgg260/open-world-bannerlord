using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>incidents_in_world (Logic/IncidentRoutes; tools/design/INCIDENTS_IN_WORLD.md): who is asked for a native incident,
    /// in what order, and the one resolution a taken incident gets.</summary>
    public class IncidentRoutesTests
    {
        private sealed class H
        {
            public readonly string Name;
            public H(string name) { Name = name; }
            public override string ToString() => Name;
        }

        private static List<H> Ask(IncidentRoutes<H> r, string id, string type, params string[] triggers)
        {
            var into = new List<H> { new H("stale") };
            r.Candidates(id, t => System.Array.IndexOf(triggers, t) >= 0, type, into);
            return into;
        }

        [Fact]
        public void The_switch_is_off_in_the_profile() => Assert.True(BattleSettings.IncidentsInWorld);   // 0.2 fold: ships on

        [Fact]
        public void Nothing_registered_asks_nobody()
        {
            var r = new IncidentRoutes<H>();
            Assert.Empty(Ask(r, "incident_broken_wagon", "TroopSettlementRelation", "LeavingEncounter"));
        }

        [Fact]
        public void Id_then_trigger_then_type()
        {
            var r = new IncidentRoutes<H>();
            H byType = new H("type"), byTrigger = new H("trigger"), byId = new H("id");
            r.Add("Illness", "camp", byType);
            r.Add("trigger:DuringSiege", "siege", byTrigger);
            r.Add("incident_bloody_flux", "surgeon", byId);
            Assert.Equal(new[] { byId, byTrigger, byType }, Ask(r, "incident_bloody_flux", "Illness", "DuringSiege"));
        }

        [Fact]
        public void Only_matching_keys_are_asked()
        {
            var r = new IncidentRoutes<H>();
            H camp = new H("camp"), siege = new H("siege"), wagon = new H("wagon");
            r.Add("PartyCampLife", "camp", camp);
            r.Add("trigger:DuringSiege", "siege", siege);
            r.Add("incident_broken_wagon", "wild", wagon);
            Assert.Equal(new[] { camp }, Ask(r, "incident_sleeping_sentry", "PartyCampLife", "LeavingEncounter"));
            Assert.Empty(Ask(r, "incident_rooster_theft", "TroopSettlementRelation", "LeavingVillage"));
        }

        [Fact]
        public void Within_a_key_the_order_of_registration()
        {
            var r = new IncidentRoutes<H>();
            H first = new H("first"), second = new H("second");
            r.Add("PostBattle", "a", first);
            r.Add("PostBattle", "b", second);
            Assert.Equal(new[] { first, second }, Ask(r, "incident_souvenirs", "PostBattle", "LeavingBattle"));
        }

        [Fact]
        public void The_same_owner_again_replaces_and_keeps_its_place()
        {
            var r = new IncidentRoutes<H>();
            H old = new H("old"), other = new H("other"), fresh = new H("fresh");
            r.Add("PartyCampLife", "camp", old);
            r.Add("PartyCampLife", "other", other);
            Assert.True(r.Add("PartyCampLife", "camp", fresh));   // a campaign reload registers again
            Assert.Equal(2, r.Count);
            Assert.Equal(new[] { fresh, other }, Ask(r, "incident_donative_demand", "PartyCampLife"));
        }

        [Fact]
        public void A_handler_under_two_matching_keys_is_asked_once()
        {
            var r = new IncidentRoutes<H>();
            H camp = new H("camp");
            r.Add("Illness", "camp", camp);
            r.Add("incident_lice_and_fleas", "camp", camp);
            Assert.Equal(new[] { camp }, Ask(r, "incident_lice_and_fleas", "Illness", "LeavingEncounter"));
        }

        [Fact]
        public void Trigger_keys_follow_their_first_registration()
        {
            var r = new IncidentRoutes<H>();
            H leaving = new H("leaving"), village = new H("village");
            r.Add("trigger:LeavingTown", "a", leaving);
            r.Add("trigger:LeavingVillage", "b", village);
            Assert.Equal(new[] { leaving, village }, Ask(r, "incident_veterans_demand_privileges", "PartyCampLife", "LeavingVillage", "LeavingTown"));
        }

        [Fact]
        public void Remove_takes_only_that_owner()
        {
            var r = new IncidentRoutes<H>();
            H a = new H("a"), b = new H("b");
            r.Add("Siege", "a", a);
            r.Add("Siege", "b", b);
            Assert.True(r.Remove("Siege", "a"));
            Assert.False(r.Remove("Siege", "a"));
            Assert.False(r.Remove("Nope", "b"));
            Assert.Equal(1, r.Count);
            Assert.Equal(new[] { b }, Ask(r, "incident_mining", "Siege", "DuringSiege"));
        }

        [Fact]
        public void Empty_keys_owners_and_handlers_are_refused()
        {
            var r = new IncidentRoutes<H>();
            Assert.False(r.Add("", "a", new H("x")));
            Assert.False(r.Add(null, "a", new H("x")));
            Assert.False(r.Add("Siege", null, new H("x")));
            Assert.False(r.Add("Siege", "a", null));
            Assert.False(r.Add("trigger:", "a", new H("x")));
            Assert.Equal(0, r.Count);
        }

        [Fact]
        public void Clear_forgets_everything()
        {
            var r = new IncidentRoutes<H>();
            r.Add("trigger:DuringSiege", "a", new H("a"));
            r.Add("Siege", "b", new H("b"));
            r.Clear();
            Assert.Equal(0, r.Count);
            Assert.Empty(Ask(r, "incident_mining", "Siege", "DuringSiege"));
        }

        [Fact]
        public void Null_id_type_or_trigger_test_are_safe()
        {
            var r = new IncidentRoutes<H>();
            H a = new H("a");
            r.Add("trigger:DuringSiege", "a", a);
            var into = new List<H>();
            r.Candidates(null, null, null, into);
            Assert.Empty(into);
        }

        // ------------------------------------------------------------------ the held global cooldown

        [Fact]
        public void A_held_incident_holds_native_from_rolling_again()
        {
            // the cooldown passed long ago: held for 2.1 days from now
            Assert.Equal(100.0 + 2.1 * 24.0, IncidentHold.CooldownAfterTake(10.0, 100.0, false), 6);
        }

        [Fact]
        public void The_hold_never_shortens_a_longer_cooldown()
        {
            Assert.Equal(500.0, IncidentHold.CooldownAfterTake(500.0, 100.0, false), 6);
        }

        [Fact]
        public void A_handler_that_resolved_at_once_keeps_natives_cooldown()
        {
            // IncidentResolved already set native's own (a short incidents_world_pace one included)
            Assert.Equal(112.0, IncidentHold.CooldownAfterTake(112.0, 100.0, true), 6);
        }

        // ------------------------------------------------------------------ the one resolution

        [Theory]
        [InlineData(0, 3, 0)]
        [InlineData(2, 3, 2)]
        [InlineData(7, 3, 2)]     // past the last option: the last
        [InlineData(-1, 3, -1)]   // unseen: native's cooldown, no effect
        [InlineData(-5, 3, -1)]
        [InlineData(0, 0, -1)]    // no options: unseen
        public void The_option_run(int index, int options, int expected)
        {
            var once = new IncidentResolveOnce();
            Assert.True(once.TryResolve(index, options, out int option));
            Assert.Equal(expected, option);
            Assert.True(once.Done);
            Assert.Equal(expected, once.Chosen);
        }

        [Fact]
        public void Only_the_first_resolution_counts()
        {
            var once = new IncidentResolveOnce();
            Assert.False(once.Done);
            Assert.True(once.TryResolve(1, 4, out _));
            Assert.False(once.TryResolve(-1, 4, out int option));
            Assert.Equal(IncidentResolveOnce.Unseen, option);
            Assert.Equal(1, once.Chosen);
        }
    }
}
