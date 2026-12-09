using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Compat;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-158 wave 1 (tools/design/AII_BRIDGE.md "Wave 1"): the veto table, the action validator, the budget, the weather and
    /// work text, the innkeeper's leads, local news and the deeds' witnesses.</summary>
    public class AiiWave1Tests
    {
        private static readonly AiiWave1.Switches AllOn = new AiiWave1.Switches { Veto = true, PointWay = true, MarkPlace = true, GiveLead = true, OfferWork = true };

        private static AiiWave1.SpeakerOffers Offers(bool work = false, params AiiWave1.Target[] targets)
        {
            var d = new Dictionary<string, AiiWave1.Target>();
            foreach (AiiWave1.Target t in targets) d[t.Id] = t;
            return new AiiWave1.SpeakerOffers(d, work, false);
        }

        private static AiiWave1.Target Place(string id) => new AiiWave1.Target(id, "the mill", "place", 10f, 20f);
        private static AiiWave1.Target Lead(string id) => new AiiWave1.Target(id, "a robbed carter", "lead", 10f, 20f, "k1");

        // ---------------- world rules ----------------

        [Fact]
        public void World_rules_grow_only_with_the_parts_that_are_on_and_stay_under_the_cap()
        {
            Assert.Equal(AiiRules.WorldRules, AiiWave1.WorldRules(AiiRules.WorldRules, false, false, false));
            string all = AiiWave1.WorldRules(AiiRules.WorldRules, true, true, true);
            Assert.StartsWith(AiiRules.WorldRules, all);
            Assert.Contains("Never invent the weather", all);
            Assert.Contains("make no quests", all);
            Assert.Contains("never say an id aloud", all);
            Assert.True(all.Length <= AiiWave1.WorldRulesCap, all.Length.ToString());
            Assert.DoesNotContain("weather", AiiWave1.WorldRules(AiiRules.WorldRules, false, true, false));
        }

        // ---------------- budget ----------------

        [Fact]
        public void Budget_holds_a_cooldown_and_a_count_per_day()
        {
            var b = new AiiWave1.Budget();
            Assert.True(b.TryTake("a", 10.0, 1.0, 2));
            Assert.False(b.TryTake("a", 10.5, 1.0, 2));     // inside the cooldown
            Assert.True(b.TryTake("a", 11.0, 1.0, 2));
            Assert.False(b.TryTake("a", 13.0, 1.0, 2));     // two today already
            Assert.True(b.TryTake("a", 24.5, 1.0, 2));      // a new day
            Assert.True(b.TryTake("b", 24.5, 1.0, 2));      // another key is its own
            Assert.False(b.Can("", 0, 0, 0));
            Assert.False(b.Can(null, 0, 0, 0));
        }

        [Fact]
        public void Budget_with_no_cooldown_or_no_count_does_not_block_on_it()
        {
            var b = new AiiWave1.Budget();
            for (int i = 0; i < 5; i++) Assert.True(b.TryTake("free", 1.0, 0, 0));
            Assert.True(b.TryTake("c", 1.0, 0, 1));
            Assert.False(b.TryTake("c", 1.0, 0, 1));
        }

        // ---------------- the validator and the veto table ----------------

        [Fact]
        public void A_mod_command_is_parsed_with_lower_case_keys()
        {
            Assert.True(AiiWave1.ParseMod(" mod:CWE_Point_Way, To: village_V3 ,x:1", out string name, out var pars));
            Assert.Equal(AiiWave1.PointWay, name);
            Assert.Equal("village_V3", pars["to"]);
            Assert.Equal("1", pars["x"]);
            Assert.False(AiiWave1.ParseMod("attack:main_hero", out _, out _));
            Assert.False(AiiWave1.ParseMod("mod:", out _, out _));
            Assert.False(AiiWave1.ParseMod(null, out _, out _));
        }

        [Fact]
        public void An_action_is_valid_only_with_an_id_this_speaker_was_offered()
        {
            AiiWave1.SpeakerOffers o = Offers(false, Place("village_v3"), Lead("q_1"));
            Assert.True(AiiWave1.Valid(AiiWave1.PointWay, new Dictionary<string, string> { ["to"] = "[Village_V3]" }, o, AllOn));   // brackets and case forgiven
            Assert.False(AiiWave1.Valid(AiiWave1.PointWay, new Dictionary<string, string> { ["to"] = "the_granary" }, o, AllOn));   // invented
            Assert.False(AiiWave1.Valid(AiiWave1.PointWay, new Dictionary<string, string>(), o, AllOn));                              // no id
            Assert.False(AiiWave1.Valid(AiiWave1.PointWay, new Dictionary<string, string> { ["to"] = "q_1" }, o, AllOn));           // a lead is not a place
            Assert.True(AiiWave1.Valid(AiiWave1.GiveLead, new Dictionary<string, string> { ["lead"] = "q_1" }, o, AllOn));
            Assert.False(AiiWave1.Valid(AiiWave1.GiveLead, new Dictionary<string, string> { ["lead"] = "village_v3" }, o, AllOn));
            Assert.False(AiiWave1.Valid(AiiWave1.OfferWork, null, o, AllOn));                                                         // he is not at work
            Assert.True(AiiWave1.Valid(AiiWave1.OfferWork, null, Offers(true), AllOn));
            var off = AllOn; off.PointWay = false;
            Assert.False(AiiWave1.Valid(AiiWave1.PointWay, new Dictionary<string, string> { ["to"] = "village_v3" }, o, off));      // its switch is off
            Assert.False(AiiWave1.Valid("someone_elses", null, o, AllOn));
        }

        [Fact]
        public void The_veto_drops_invented_ids_repeats_and_a_resident_s_party_orders_and_keeps_the_rest()
        {
            AiiWave1.SpeakerOffers o = Offers(true, Place("village_v3"), Place("p_mill"), Lead("q_1"));
            var cmds = new List<string>
            {
                "relation:main_hero,change:positive",        // AI Influence's own: kept
                "mod:cwe_point_way,to:the_granary",          // invented id: dropped
                "mod:cwe_point_way,to:village_v3",           // kept
                "mod:cwe_point_way,to:p_mill",               // a second point in one reply: dropped
                "attack:main_hero",                          // a resident's attack: dropped
                "mod:other_mods_action,target:main_hero",    // another mod's: kept
                "mod:cwe_give_lead,lead:q_1",                // kept (second of ours)
                "mod:cwe_offer_work",                        // third of ours: dropped
                "create_party",                              // dropped
                "sit_down",                                  // kept
            };
            var removed = new List<string>();
            int n = AiiWave1.Veto(cmds, false, o, AllOn, removed);
            Assert.Equal(5, n);
            Assert.Equal(new[] { "relation:main_hero,change:positive", "mod:cwe_point_way,to:village_v3", "mod:other_mods_action,target:main_hero", "mod:cwe_give_lead,lead:q_1", "sit_down" }, cmds);
            Assert.Equal(5, removed.Count);
        }

        [Fact]
        public void A_hero_s_own_commands_are_never_touched_and_ours_are_not_for_heroes()
        {
            var cmds = new List<string> { "attack:main_hero", "create_party", "mod:cwe_offer_work", "kingdom:raise_army,reason:x" };
            int n = AiiWave1.Veto(cmds, true, Offers(true), AllOn);
            Assert.Equal(1, n);
            Assert.Equal(new[] { "attack:main_hero", "create_party", "kingdom:raise_army,reason:x" }, cmds);
        }

        [Fact]
        public void With_the_veto_switch_off_only_our_own_actions_are_checked()
        {
            var on = AllOn; on.Veto = false;
            var cmds = new List<string> { "attack:main_hero", "mod:cwe_mark_place,place:nowhere" };
            Assert.Equal(1, AiiWave1.Veto(cmds, false, Offers(false, Place("p_mill")), on));
            Assert.Equal(new[] { "attack:main_hero" }, cmds);
            Assert.Equal(0, AiiWave1.Veto(null, false, null, on));
        }

        [Fact]
        public void Commands_that_load_another_scene_are_dropped_for_anyone_and_a_duel_only_in_a_town()
        {
            var cmds = new List<string> { "go_into:tavern", "take_prisoner:main_hero", "hostile_duel:main_hero", "accept_duel", "friendly_duel:main_hero", "sit_down" };
            var hero = new List<string>(cmds);
            Assert.Equal(5, AiiWave1.Veto(hero, true, null, AllOn, null, true));          // a hero in a town: all five
            Assert.Equal(new[] { "sit_down" }, hero);
            var field = new List<string>(cmds);
            Assert.Equal(2, AiiWave1.Veto(field, false, null, AllOn, null, false));       // out of town a duel is fought where they stand
            Assert.Equal(new[] { "hostile_duel:main_hero", "accept_duel", "friendly_duel:main_hero", "sit_down" }, field);
            var off = AllOn; off.Veto = false;
            var untouched = new List<string>(cmds);
            Assert.Equal(0, AiiWave1.Veto(untouched, true, null, off, null, true));
            Assert.True(new AiiWave1.Board(new Dictionary<int, AiiWave1.SpeakerOffers>(), AllOn, true).InTown);
            Assert.False(AiiWave1.Board.Empty.InTown);
        }

        [Fact]
        public void A_robbery_told_of_can_be_pointed_to_marked_or_given_as_a_lead()
        {
            var rob = new AiiWave1.Target("r_120_340", AiiWave1.RobberyWhat("caravan"), "robbery", 120f, 340f, "r_120_340");
            AiiWave1.SpeakerOffers o = Offers(false, rob);
            Assert.Same(rob, o.For(AiiWave1.GiveLead, "r_120_340"));
            Assert.Same(rob, o.For(AiiWave1.MarkPlace, "r_120_340"));
            Assert.Same(rob, o.For(AiiWave1.PointWay, "r_120_340"));
            Assert.True(o.Offers(AiiWave1.GiveLead) && o.Offers(AiiWave1.MarkPlace));
            Assert.Equal("where a caravan was robbed", rob.What);
            Assert.Equal("where a village's carts were robbed", AiiWave1.RobberyWhat("villagers"));
            Assert.Equal("A caravan was robbed on the road near here, today.", AiiWave1.RobberyText("caravan", 0.2));
            Assert.Equal("A village's carts were robbed on the road near here, yesterday.", AiiWave1.RobberyText("villagers", 1.0));
            Assert.Equal("A village's carts were robbed on the road near here, 4 days ago.", AiiWave1.RobberyText("", 4.2));
        }

        [Fact]
        public void The_ways_from_here_are_the_three_nearest_settlements_past_sight_within_15_km()
        {
            var all = new List<AiiWave1.PlaceIn>
            {
                new AiiWave1.PlaceIn("village_v1", "Calioc", 900f, "east"),          // in sight: not a way
                new AiiWave1.PlaceIn("town_v1", "Sargot", 7200f, "north"),
                new AiiWave1.PlaceIn("village_v4", "Echarfurd", 4100f, "east"),
                new AiiWave1.PlaceIn("castle_v2", "Tirby", 14900f, "south-west"),
                new AiiWave1.PlaceIn("village_v9", "Marin", 9000f, "west"),
                new AiiWave1.PlaceIn("town_v7", "Pravend", 15100f, "south"),        // too far
                new AiiWave1.PlaceIn("town_v1", "Sargot again", 3500f, "north"),    // an id twice: the first stands
            };
            var kept = new List<AiiWave1.PlaceIn>();
            string line = AiiWave1.WaysLine(all, kept);
            Assert.Equal("Ways from here, past sight (ids): [village_v4] Echarfurd, about 4 km east; [town_v1] Sargot, about 7 km north; [village_v9] Marin, about 9 km west.", line);
            Assert.Equal(new[] { "village_v4", "town_v1", "village_v9" }, kept.Select(k => k.Id));
            Assert.True(line.Length <= AiiWave1.WaysCap);
            Assert.Equal("", AiiWave1.WaysLine(all.Take(1).ToList(), null));
            Assert.Equal("", AiiWave1.WaysLine(null, null));
        }

        [Fact]
        public void A_job_s_stretch_is_read_as_a_scene_point()
        {
            Assert.True(AiiWave1.TryPoint("1203.5,877.25", out float x, out float y));
            Assert.Equal(1203.5f, x);
            Assert.Equal(877.25f, y);
            Assert.True(AiiWave1.TryPoint("-5, 12", out x, out y));
            Assert.Equal(-5f, x);
            Assert.False(AiiWave1.TryPoint("lurk:10:20", out _, out _));
            Assert.False(AiiWave1.TryPoint("12", out _, out _));
            Assert.False(AiiWave1.TryPoint(null, out _, out _));
        }

        [Fact]
        public void A_board_gives_a_hero_or_a_stranger_nothing()
        {
            var by = new Dictionary<int, AiiWave1.SpeakerOffers> { [7] = Offers(true, Place("p_mill")) };
            var board = new AiiWave1.Board(by, AllOn);
            Assert.True(board.Offers("scene_agent_7", AiiWave1.PointWay));
            Assert.True(board.Offers("scene_agent_7", AiiWave1.OfferWork));
            Assert.False(board.Offers("scene_agent_7", AiiWave1.GiveLead));      // he has no lead
            Assert.False(board.Offers("scene_agent_8", AiiWave1.PointWay));      // not in the board
            Assert.False(board.Offers("lord_1_1", AiiWave1.PointWay));           // a hero
            Assert.False(board.Offers(null, AiiWave1.PointWay));
            var off = AllOn; off.OfferWork = false;
            Assert.False(new AiiWave1.Board(by, off).Offers("scene_agent_7", AiiWave1.OfferWork));
            Assert.False(AiiWave1.Board.Empty.Offers("scene_agent_7", AiiWave1.PointWay));
        }

        [Fact]
        public void Ids_we_hand_out_are_plain_and_survive_a_model_s_decoration()
        {
            Assert.Equal("p_old_timber_mound_2", AiiWave1.MakeId("p_", "Old Timber Mound.2"));
            Assert.Equal("", AiiWave1.MakeId("p_", "!!!"));
            Assert.True(AiiWave1.MakeId("q_", new string('a', 100)).Length <= 40);
            Assert.Equal("village_v3", AiiWave1.CleanId(" [Village_V3]. "));
            foreach (string name in new[] { AiiWave1.PointWay, AiiWave1.MarkPlace, AiiWave1.GiveLead, AiiWave1.OfferWork })
            {
                // AI Influence's rule for an action name: 2-40 chars of lower-case Latin letters, digits and '_'
                Assert.InRange(name.Length, 2, 40);
                Assert.All(name, c => Assert.True((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_'));
            }
        }

        // ---------------- #1 weather and work ----------------

        [Theory]
        [InlineData(AiiWave1.Clear)]
        [InlineData(AiiWave1.Rain)]
        [InlineData(AiiWave1.Snow)]
        public void The_weather_line_never_contradicts_what_falls_now(int now)
        {
            // every history the log could hold in six hours, at one-hour steps over the three kinds (729 histories)
            for (int code = 0; code < 729; code++)
            {
                var log = new AiiWave1.WeatherLog();
                int c = code;
                for (int h = 0; h < 6; h++) { log.Add(100 + h, c % 3, 0.5f); c /= 3; }
                log.Add(106, now, 0.5f);
                string line = AiiWave1.WeatherLine(now, 0.5f, log.Samples, 106);
                Assert.True(line.Length <= AiiWave1.WeatherCap, line);
                Assert.StartsWith("Weather: ", line);
                Assert.Equal(now == AiiWave1.Rain, line.Contains("it is raining"));
                Assert.Equal(now == AiiWave1.Snow, line.Contains("it is snowing"));
                Assert.Equal(now == AiiWave1.Clear, line.Contains("dry"));
            }
        }

        [Fact]
        public void The_weather_line_tells_how_long_and_what_stopped()
        {
            var log = new AiiWave1.WeatherLog();
            log.Add(100, AiiWave1.Clear, 0);
            log.Add(101, AiiWave1.Rain, 0.7f);
            log.Add(102, AiiWave1.Rain, 0.7f);
            log.Add(103, AiiWave1.Rain, 0.7f);
            Assert.Equal("Weather: it is raining hard now, and has been for about 2 hours.", AiiWave1.WeatherLine(AiiWave1.Rain, 0.7f, log.Samples, 103));
            log.Add(103.5, AiiWave1.Clear, 0);
            log.Add(106.5, AiiWave1.Clear, 0);
            Assert.Equal("Weather: dry now; the rain stopped about 3 hours ago.", AiiWave1.WeatherLine(AiiWave1.Clear, 0, log.Samples, 106.5));
        }

        [Fact]
        public void With_no_history_the_weather_line_says_only_what_falls_now()
        {
            Assert.Equal("Weather: dry now.", AiiWave1.WeatherLine(AiiWave1.Clear, 0, null, 50));
            Assert.Equal("Weather: it is snowing now.", AiiWave1.WeatherLine(AiiWave1.Snow, 0.3f, new List<AiiWave1.WeatherSample>(), 50));
            var log = new AiiWave1.WeatherLog();
            for (int i = 0; i <= 24; i++) log.Add(100 + i * 0.25, AiiWave1.Clear, 0);
            Assert.Equal("Weather: dry, as it has been these 6 hours.", AiiWave1.WeatherLine(AiiWave1.Clear, 0, log.Samples, 106));
        }

        [Fact]
        public void The_weather_log_keeps_six_hours_and_starts_again_after_a_load_into_the_past()
        {
            var log = new AiiWave1.WeatherLog();
            for (int i = 0; i < 100; i++) log.Add(i * 0.25, AiiWave1.Clear, 0);
            Assert.True(log.Samples.Count <= 28, log.Samples.Count.ToString());
            Assert.True(log.Samples[0].Hour >= 99 * 0.25 - 6.5);
            log.Add(24.75, AiiWave1.Clear, 0);     // the same quarter hour, same weather: no new sample
            int n = log.Samples.Count;
            log.Add(24.76, AiiWave1.Clear, 0);
            Assert.Equal(n, log.Samples.Count);
            log.Add(24.77, AiiWave1.Rain, 0.5f);   // a change is always a sample (and the oldest, now past six and a half hours, goes)
            Assert.Equal(AiiWave1.Rain, log.Samples[log.Samples.Count - 1].Kind);
            Assert.Equal(24.77, log.Samples[log.Samples.Count - 1].Hour);
            Assert.True(log.Samples.Count >= n);
            log.Add(3.0, AiiWave1.Clear, 0);       // loaded an earlier save
            Assert.Single(log.Samples);
        }

        [Fact]
        public void The_day_s_work_is_the_calendar_s_and_night_has_none()
        {
            var harvestDay = new List<AiiWave1.LabourShare> { new AiiWave1.LabourShare("Harvest", 1f), new AiiWave1.LabourShare("Digging", 0.33f), new AiiWave1.LabourShare("Wood", 0.5f), new AiiWave1.LabourShare("Smith", 1f) };
            Assert.Equal("The day's work around Calioc: the hay and the harvest; cutting wood.", AiiWave1.WorkLine("Calioc", "Summer", harvestDay));
            var night = new List<AiiWave1.LabourShare> { new AiiWave1.LabourShare("Harvest", 0f), new AiiWave1.LabourShare("Digging", 0f) };
            Assert.Equal("No one is at work in the fields at this hour.", AiiWave1.WorkLine("Calioc", "Summer", night));
            Assert.Equal("No one is at work in the fields at this hour.", AiiWave1.WorkLine("Calioc", "Summer", null));
            Assert.Equal("The day's work hereabouts: ploughing and sowing.", AiiWave1.WorkLine(null, "spring", new List<AiiWave1.LabourShare> { new AiiWave1.LabourShare("Digging", 1f) }));
            Assert.True(AiiWave1.WorkLine(new string('x', 300), "Autumn", harvestDay).Length <= AiiWave1.WorkCap);
        }

        [Fact]
        public void A_worker_s_own_line_names_his_labour_by_season_and_site()
        {
            Assert.Equal("Your work today is ploughing; you are at it now.", AiiWave1.OwnWorkLine("Digging", "Autumn", "field", "winter_corn", true));
            Assert.Equal("Your work today is tending the vines; you have left it for the moment.", AiiWave1.OwnWorkLine("Digging", "Summer", "field", "vine", false));
            Assert.Equal("Your work today is work at the quarry; you are at it now.", AiiWave1.OwnWorkLine("Site", "Winter", "quarry", "", true));
            Assert.Equal("You are resting from the day's work.", AiiWave1.OwnWorkLine("Rest", "Summer", null, null, true));
            Assert.Equal("", AiiWave1.OwnWorkLine("Juggling", "Summer", null, null, true));
            Assert.Equal("", AiiWave1.OwnWorkLine(null, "Summer", null, null, true));
        }

        // ---------------- #2 leads ----------------

        [Fact]
        public void Leads_put_troubles_first_untold_before_told_and_nearest_first()
        {
            var all = new List<AiiWave1.LeadIn>
            {
                new AiiWave1.LeadIn("p_far", "A far place.", false, 3000, false),
                new AiiWave1.LeadIn("p_near_told", "A near place, told.", false, 100, true),
                new AiiWave1.LeadIn("p_near", "A near place.", false, 500, false),
                new AiiWave1.LeadIn("q_2", "A second trouble.", true, 900, false),
                new AiiWave1.LeadIn("q_1", "A trouble.", true, 200, false),
                new AiiWave1.LeadIn("p_extra", "Another place.", false, 700, false),
            };
            List<AiiWave1.LeadIn> p = AiiWave1.PickLeads(all, AiiWave1.InnLeads);
            Assert.Equal(new[] { "q_1", "q_2", "p_near", "p_extra" }, p.Select(l => l.Id));   // 2 troubles, then at most 2 places
            Assert.Equal(new[] { "q_1" }, AiiWave1.PickLeads(all, AiiWave1.OtherLeads).Select(l => l.Id));
            var placesOnly = all.Where(l => !l.Trouble).ToList();
            Assert.Equal(new[] { "p_near", "p_extra", "p_far", "p_near_told" }, AiiWave1.PickLeads(placesOnly, 4).Select(l => l.Id));
        }

        [Fact]
        public void Every_lead_picked_is_real_and_none_repeats_inside_the_hour()
        {
            var all = new List<AiiWave1.LeadIn>
            {
                new AiiWave1.LeadIn("", "No id.", true, 1, false),
                new AiiWave1.LeadIn("q_blank", "  ", true, 1, false),
                new AiiWave1.LeadIn("q_1", "A trouble.", true, 200, false),
                new AiiWave1.LeadIn("q_1", "The same trouble again.", true, 200, false),
                new AiiWave1.LeadIn("p_1", "A place.", false, 300, false),
            };
            var real = new HashSet<string> { "q_1", "p_1" };
            var budget = new AiiWave1.Budget();
            List<AiiWave1.LeadIn> first = AiiWave1.PickLeads(all, 4, id => !budget.Can("lead:" + id, 10.0, AiiWave1.LeadRepeatHours, 0));
            Assert.Equal(new[] { "q_1", "p_1" }, first.Select(l => l.Id));
            Assert.All(first, l => Assert.Contains(l.Id, real));
            // the player is given q_1: nobody offers it again for an hour
            Assert.True(budget.TryTake("lead:q_1", 10.0, AiiWave1.LeadRepeatHours, 0));
            Assert.Equal(new[] { "p_1" }, AiiWave1.PickLeads(all, 4, id => !budget.Can("lead:" + id, 10.5, AiiWave1.LeadRepeatHours, 0)).Select(l => l.Id));
            Assert.Equal(new[] { "q_1", "p_1" }, AiiWave1.PickLeads(all, 4, id => !budget.Can("lead:" + id, 11.1, AiiWave1.LeadRepeatHours, 0)).Select(l => l.Id));
        }

        [Fact]
        public void The_leads_line_carries_ids_whole_leads_only_and_stays_under_its_cap()
        {
            var picked = new List<AiiWave1.LeadIn>
            {
                new AiiWave1.LeadIn("q_1", "A carter was robbed on the mill road", true, 200, false),
                new AiiWave1.LeadIn("p_inn", "There's an inn by Wayhyll, an hour's walk north-east.", false, 900, false),
            };
            string line = AiiWave1.LeadsLine(picked, true);
            Assert.StartsWith("You keep the inn", line);
            Assert.Contains("[q_1] A carter was robbed on the mill road.", line);
            Assert.Contains("[p_inn] There's an inn by Wayhyll, an hour's walk north-east.", line);
            Assert.EndsWith("use its id.", line);
            Assert.StartsWith("You have heard, and it is true:", AiiWave1.LeadsLine(picked, false));
            Assert.Equal("", AiiWave1.LeadsLine(new List<AiiWave1.LeadIn>(), true));
            var many = Enumerable.Range(0, 12).Select(i => new AiiWave1.LeadIn("q_" + i, new string('w', 90) + ".", true, i, false)).ToList();
            string big = AiiWave1.LeadsLine(many, true);
            Assert.True(big.Length <= AiiWave1.LeadsCap, big.Length.ToString());
            Assert.EndsWith("use its id.", big);
            Assert.Equal("", AiiWave1.LeadsLine(new List<AiiWave1.LeadIn> { new AiiWave1.LeadIn("q_x", new string('w', 600), true, 1, false) }, true));
        }

        [Fact]
        public void Only_places_in_the_line_may_be_acted_on()
        {
            var places = Enumerable.Range(0, 10).Select(i => new AiiWave1.PlaceIn("p_" + i, "place " + i, 100 * (10 - i), "north")).ToList();
            places.Add(new AiiWave1.PlaceIn("p_9", "a double", 5, "east"));
            places.Add(new AiiWave1.PlaceIn("", "no id", 1, "east"));
            var kept = new List<AiiWave1.PlaceIn>();
            string line = AiiWave1.PlacesLine(places, kept);
            Assert.Equal(AiiWave1.MaxActionPlaces, kept.Count);
            Assert.Equal("p_9", kept[0].Id);   // nearest first (the first p_9, at 100 m)
            Assert.All(kept, k => Assert.Contains("[" + k.Id + "]", line));
            Assert.DoesNotContain("[p_0]", line);
            Assert.DoesNotContain("a double", line);
            Assert.True(line.Length <= AiiWave1.PlacesCap);
            Assert.Equal("", AiiWave1.PlacesLine(null, null));
        }

        // ---------------- local news ----------------

        [Fact]
        public void Only_true_local_happenings_go_out_as_news()
        {
            var b = new AiiWave1.Budget();
            Assert.True(AiiWave1.AdmitNews(b, "Looters robbed a carter on the mill road.", "village_V3", "Bandits", true, 100, out string d));
            Assert.Equal("Looters robbed a carter on the mill road.", d);
            Assert.False(AiiWave1.AdmitNews(b, "A dragon was seen.", "village_V3", "Bandits", false, 100, out _));      // distorted or false
            Assert.False(AiiWave1.AdmitNews(b, "They say there is work.", "village_V3", "Rumour", true, 100, out _));  // a rumour did not happen
            Assert.False(AiiWave1.AdmitNews(b, "War was declared.", "town_V1", "War", true, 100, out _));              // AI Influence's own
            Assert.False(AiiWave1.AdmitNews(b, "A lord rode by.", "village_V3", "Sighting", true, 100, out _));
            Assert.False(AiiWave1.AdmitNews(b, "Something.", null, "Raid", true, 100, out _));                         // nowhere
            Assert.False(AiiWave1.AdmitNews(b, " ", "village_V3", "Raid", true, 100, out _));
            Assert.False(AiiWave1.AdmitNews(null, "x", "village_V3", "Raid", true, 100, out _));
        }

        [Fact]
        public void News_is_not_repeated_and_is_capped_per_settlement_and_per_day()
        {
            var b = new AiiWave1.Budget();
            Assert.True(AiiWave1.AdmitNews(b, "The mill burned.", "village_V3", "Raid", true, 100, out _));
            Assert.False(AiiWave1.AdmitNews(b, "the mill burned.", "village_V4", "Raid", true, 101, out _));            // the same text, anywhere, within 3 days
            Assert.True(AiiWave1.AdmitNews(b, "A second thing.", "village_V3", "Raid", true, 101, out _));
            Assert.False(AiiWave1.AdmitNews(b, "A third thing.", "village_V3", "Raid", true, 102, out _));              // two a settlement a day
            Assert.True(AiiWave1.AdmitNews(b, "A third thing.", "village_V4", "Raid", true, 102, out _));               // (and the refusal took no budget)
            int sent = 3;
            for (int i = 0; i < 20; i++) if (AiiWave1.AdmitNews(b, "Thing " + i, "town_" + i, "Raid", true, 103, out _)) sent++;
            Assert.Equal(AiiWave1.NewsPerDay, sent);
            Assert.True(AiiWave1.AdmitNews(b, "Next day's thing.", "village_V3", "Raid", true, 121, out _));            // day 5 (hours 120-144)
            Assert.True(AiiWave1.AdmitNews(b, "The mill burned.", "village_V3", "Raid", true, 100 + 72, out _));        // after 3 days it may be news again
            Assert.True(AiiWave1.AdmitNews(b, new string('n', 900), "village_V9", "Other", true, 300, out string longOne));
            Assert.True(longOne.Length <= AiiWave1.NewsCap);
        }

        // ---------------- deeds ----------------

        [Fact]
        public void A_deed_note_says_only_what_a_witness_saw()
        {
            Assert.Equal("You were in Calioc when it happened and saw it yourself: a stranger won a fight against looters near Calioc.",
                AiiWave1.DeedNote("a stranger won a fight against looters near Calioc.", "Calioc"));
            Assert.StartsWith("You saw it yourself: ", AiiWave1.DeedNote("a stranger helped travellers", null));
            Assert.Equal("", AiiWave1.DeedNote(" ", "Calioc"));
            Assert.True(AiiWave1.DeedNote(new string('d', 900), "Calioc").Length <= AiiWave1.DeedNoteCap);
        }

        [Fact]
        public void A_deed_goes_to_three_witnesses_by_rank_once_each_and_never_to_the_player()
        {
            var b = new AiiWave1.Budget();
            var present = new List<AiiWave1.Witness>
            {
                new AiiWave1.Witness("notable_b", 1), new AiiWave1.Witness("main_hero", 0), new AiiWave1.Witness("wanderer_1", 2),
                new AiiWave1.Witness("headman_1", 0), new AiiWave1.Witness("notable_a", 1), new AiiWave1.Witness("notable_a", 1), new AiiWave1.Witness("", 0),
            };
            Assert.Equal(new[] { "headman_1", "notable_a", "notable_b" }, AiiWave1.PickWitnesses(present, b, "deed1", 100));
            Assert.Equal(new[] { "wanderer_1" }, AiiWave1.PickWitnesses(present, b, "deed1", 101));   // the first three have it already
            Assert.Empty(AiiWave1.PickWitnesses(present, b, "deed1", 102));
            Assert.Empty(AiiWave1.PickWitnesses(present, null, "deed1", 102));
            Assert.Empty(AiiWave1.PickWitnesses(present, b, "", 102));
        }

        [Fact]
        public void A_hero_holds_at_most_three_of_the_player_s_deeds_in_thirty_days()
        {
            var b = new AiiWave1.Budget();
            var one = new List<AiiWave1.Witness> { new AiiWave1.Witness("headman_1", 0) };
            for (int i = 0; i < AiiWave1.DeedsPerHero; i++) Assert.Single(AiiWave1.PickWitnesses(one, b, "deed" + i, 100 + i));
            Assert.Empty(AiiWave1.PickWitnesses(one, b, "deed9", 200));
            Assert.Single(AiiWave1.PickWitnesses(one, b, "deed9", 100 + AiiWave1.DeedsWindowHours + 1));   // the oldest has aged out
        }

        // ---------------- the stacking check ----------------

        [Fact]
        public void Two_mods_postfixes_stack_and_a_skipping_prefix_or_a_transpiler_does_not()
        {
            var postfixes = new List<AiiWave1.PatchIn> { new AiiWave1.PatchIn("aii", "postfix", false, true), new AiiWave1.PatchIn("cwe", "postfix", false, false) };
            Assert.Equal("", AiiWave1.StackFault(postfixes));
            var voidPrefix = new List<AiiWave1.PatchIn> { new AiiWave1.PatchIn("aii", "prefix", false, true), new AiiWave1.PatchIn("cwe", "postfix", false, false) };
            Assert.Equal("", AiiWave1.StackFault(voidPrefix));
            var skip = new List<AiiWave1.PatchIn> { new AiiWave1.PatchIn("aii", "prefix", true, true), new AiiWave1.PatchIn("cwe", "postfix", false, false) };
            Assert.Contains("aii has a prefix that can skip", AiiWave1.StackFault(skip));
            var trans = new List<AiiWave1.PatchIn> { new AiiWave1.PatchIn("aii", "postfix", false, true), new AiiWave1.PatchIn("cwe", "transpiler", false, false) };
            Assert.Contains("cwe rewrites", AiiWave1.StackFault(trans));
            var alone = new List<AiiWave1.PatchIn> { new AiiWave1.PatchIn("aii", "prefix", true, true) };
            Assert.Equal("", AiiWave1.StackFault(alone));   // one mod alone has nothing to stack with
            Assert.Equal("", AiiWave1.StackFault(null));
        }
    }
}
