using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>town_idles (R-94, TOWN_IDLES.md): who plays which idle, where and when, and that every action it plays has a
    /// native clip in the sets of the people it is played on (the fixture tools/anim/town_idles/native_town_actions.tsv, made
    /// from native's action_sets.xml with ours merged in).</summary>
    public class TownIdleRulesTests
    {
        private static readonly IdleHour[] Hours = { IdleHour.Dawn, IdleHour.Day, IdleHour.Evening, IdleHour.Night };

        // -- Who --------------------------------------------------------------------------------------------------------------

        [Theory]
        [InlineData("as_human_villager", "center", false, IdleRole.Townsman)]
        [InlineData("as_human_female_villager", "center", true, IdleRole.Townswoman)]
        [InlineData("as_human_villager_3", "village_center", false, IdleRole.Townsman)]
        [InlineData("as_human_villager_with_backpack", "center", false, IdleRole.Townsman)]
        [InlineData("as_human_guard", "center", false, IdleRole.Guard)]
        [InlineData("as_human_female_guard", "center", true, IdleRole.Guard)]
        [InlineData("as_human_unarmed_guard", "lordshall", false, IdleRole.Guard)]
        [InlineData("as_human_gangleader_bodyguard", "tavern", false, IdleRole.Guard)]
        [InlineData("as_human_beggar", "center", false, IdleRole.Beggar)]
        [InlineData("as_human_female_beggar", "center", true, IdleRole.Beggar)]
        [InlineData("as_human_villager_in_tavern", "tavern", false, IdleRole.TavernGoer)]
        [InlineData("as_human_warrior_in_aserai_tavern", "tavern", false, IdleRole.TavernGoer)]
        [InlineData("as_human_villager", "tavern", false, IdleRole.TavernGoer)]
        public void Role_by_native_action_set(string set, string location, bool female, IdleRole want) =>
            Assert.Equal(want, TownIdleRules.RoleOf(set, location, female));

        [Theory]
        [InlineData("as_human_seller")]
        [InlineData("as_human_female_weaponsmith")]
        [InlineData("as_human_barmaid")]
        [InlineData("as_human_tavern_keeper")]
        [InlineData("as_human_musician")]
        [InlineData("as_human_female_dancer")]
        [InlineData("as_human_villager_carry_on_shoulder")]
        [InlineData("as_human_villager_carry_bucket_on_lefthand")]
        [InlineData("as_human_villager_with_staff")]
        [InlineData("as_human_child")]
        [InlineData("as_human_lord")]
        [InlineData("as_human_villager_ruralnotable")]
        [InlineData("as_human_villager_gangleader")]
        [InlineData("as_human_villager_preacher")]
        [InlineData("as_human_worker_carry_wood_on_shoulder")]
        [InlineData("as_human_warrior")]
        [InlineData("")]
        [InlineData(null)]
        public void People_at_work_or_with_their_arms_full_are_left_alone(string set)
        {
            Assert.Equal(IdleRole.None, TownIdleRules.RoleOf(set, "center", false));
            Assert.Equal(IdleRole.None, TownIdleRules.RoleOf(set, "tavern", true));
        }

        // -- When -------------------------------------------------------------------------------------------------------------

        [Theory]
        [InlineData(4.99f, IdleHour.Night)]
        [InlineData(5f, IdleHour.Dawn)]
        [InlineData(7.99f, IdleHour.Dawn)]
        [InlineData(8f, IdleHour.Day)]
        [InlineData(16.99f, IdleHour.Day)]
        [InlineData(17f, IdleHour.Evening)]
        [InlineData(21.99f, IdleHour.Evening)]
        [InlineData(22f, IdleHour.Night)]
        [InlineData(0f, IdleHour.Night)]
        [InlineData(24f, IdleHour.Night)]
        [InlineData(-1f, IdleHour.Night)]
        [InlineData(32f, IdleHour.Day)]
        public void Hour_of_the_day(float hour, IdleHour want) => Assert.Equal(want, TownIdleRules.HourOf(hour));

        // -- What -------------------------------------------------------------------------------------------------------------

        private static HashSet<string> Names(IdleRole role, IdleHour hour, bool female = false, bool partner = true, bool flat = true, int crowd = 5, bool danceNow = false)
        {
            var s = new HashSet<string>();
            for (int seed = 0; seed < 600; seed++)
            {
                IdlePlan p = TownIdleRules.Pick(role, hour, female, partner, flat, crowd, danceNow, seed);
                if (p != null) s.Add(p.Name);
            }
            return s;
        }

        [Fact]
        public void At_night_the_streets_people_only_stand()
        {
            Assert.Equal(new[] { "stand" }, Names(IdleRole.Townsman, IdleHour.Night).ToArray());
            Assert.Equal(new[] { "stand" }, Names(IdleRole.Townswoman, IdleHour.Night, female: true).ToArray());
        }

        [Fact]
        public void By_day_townsfolk_talk_gossip_and_stand_and_do_not_sit_cheer_or_dance()
        {
            HashSet<string> n = Names(IdleRole.Townsman, IdleHour.Day);
            Assert.Contains("talk", n);
            Assert.Contains("gossip", n);
            Assert.Contains("stand", n);
            Assert.DoesNotContain("rest", n);
            Assert.DoesNotContain("cheer", n);
            Assert.DoesNotContain("dance", n);
            Assert.DoesNotContain("joke", n);
        }

        [Fact]
        public void At_dusk_a_joke_and_a_rest_on_the_ground()
        {
            HashSet<string> n = Names(IdleRole.Townsman, IdleHour.Evening);
            Assert.Contains("joke", n);
            Assert.Contains("rest", n);
        }

        [Fact]
        public void Only_a_plain_stand_or_watch_alone_may_be_drawn_into_a_talk()
        {
            Assert.True(TownIdleRules.CanJoinTalk(IdleKind.Solo, "stand", false));
            Assert.True(TownIdleRules.CanJoinTalk(IdleKind.Solo, "watch", false));
            Assert.False(TownIdleRules.CanJoinTalk(IdleKind.Solo, "beg_stand", false));
            Assert.False(TownIdleRules.CanJoinTalk(IdleKind.Solo, "cheer", false));
            Assert.False(TownIdleRules.CanJoinTalk(IdleKind.Pair, "talk", true));
            Assert.False(TownIdleRules.CanJoinTalk(IdleKind.Floor, "rest", false));
            Assert.False(TownIdleRules.CanJoinTalk(IdleKind.Dance, "dance", false));
        }

        [Fact]
        public void A_stand_whose_clip_ran_out_is_put_back_on_not_cut()
        {
            // Run 20261130_223601: native's lord idle ran out and the engine handed him on; 4 of 4 were cut as "scene".
            Assert.Equal(TownIdleRules.OnForeign.Reloop, TownIdleRules.Foreign(false, false, 4.1f, 4.2f, false, 0));
            Assert.Equal(TownIdleRules.OnForeign.Reloop, TownIdleRules.Foreign(false, true, 1.0f, 4.2f, false, 3));
            // A sit-down that ran on into something else goes on to the sit.
            Assert.Equal(TownIdleRules.OnForeign.Next, TownIdleRules.Foreign(false, false, 2.5f, 2.4f, true, 0));
            Assert.Equal(TownIdleRules.OnForeign.Next, TownIdleRules.Foreign(false, true, 0.7f, 2.4f, true, 0));
        }

        [Fact]
        public void A_foreign_action_while_ours_still_plays_or_a_scene_holding_him_is_a_cut()
        {
            Assert.Equal(TownIdleRules.OnForeign.Cut, TownIdleRules.Foreign(false, false, 1.0f, 4.2f, false, 0));
            Assert.Equal(TownIdleRules.OnForeign.Cut, TownIdleRules.Foreign(true, true, 9f, 4.2f, false, 0));
            // Unknown clip length: only the clip's own hand-on counts as ours.
            Assert.Equal(TownIdleRules.OnForeign.Cut, TownIdleRules.Foreign(false, false, 9f, 0f, false, 0));
            // Something keeps taking him back: past the cap it is a scene.
            Assert.Equal(TownIdleRules.OnForeign.Cut, TownIdleRules.Foreign(false, true, 4.1f, 4.2f, false, TownIdleRules.MaxReloops));
        }

        [Fact]
        public void Why_not_names_the_first_fact_that_refused_him_and_agrees_with_eligible()
        {
            Assert.Equal("walking", TownIdleRules.WhyNot(IdleRole.Townsman, 1f, false, false, true, false, 10f, 999f, 0));
            Assert.Equal("action", TownIdleRules.WhyNot(IdleRole.Townsman, 9f, false, false, false, false, 10f, 999f, 0));
            Assert.Equal("point", TownIdleRules.WhyNot(IdleRole.Townsman, 9f, true, false, false, false, 10f, 999f, 0));
            Assert.Equal("rested", TownIdleRules.WhyNot(IdleRole.Townsman, 9f, false, false, true, false, 10f, 5f, 0));
            Assert.Equal("role", TownIdleRules.WhyNot(IdleRole.None, 9f, false, false, true, false, 10f, 999f, 0));
            var r = new Random(3);
            for (int i = 0; i < 2000; i++)
            {
                var role = (IdleRole)r.Next(Enum.GetValues(typeof(IdleRole)).Length);
                float still = (float)r.NextDouble() * 6f, dist = (float)r.NextDouble() * 60f, since = (float)r.NextDouble() * 40f;
                bool point = r.Next(4) == 0, mount = r.Next(8) == 0, none = r.Next(3) != 0, scr = r.Next(6) == 0;
                int posed = r.Next(10);
                Assert.Equal(TownIdleRules.Eligible(role, still, point, mount, none, scr, dist, since, posed),
                             TownIdleRules.WhyNot(role, still, point, mount, none, scr, dist, since, posed) == null);
            }
        }

        [Fact]
        public void Level_ground_is_paving_or_terrain_within_a_hand_and_no_step()
        {
            // Cobbles 0.4 m over the terrain (Sargot's market): level, the terrain is not asked.
            Assert.True(TownIdleRules.Level(10.4f, new[] { 10.4f, 10.42f, 10.38f, 10.45f, 10.36f }));
            // A step 0.3 m down at one side.
            Assert.False(TownIdleRules.Level(10.4f, new[] { 10.4f, 10.4f, 10.1f, 10.4f, 10.4f }));
            // A slope of ~10 degrees: 0.1 m up one side, 0.1 m down the other.
            Assert.False(TownIdleRules.Level(10f, new[] { 10f, 10.11f, 9.89f, 10f, 10f }));
            // Standing on a crate over the ground.
            Assert.False(TownIdleRules.Level(11f, new[] { 10.5f, 10.5f, 10.5f, 10.5f, 10.5f }));
            Assert.False(TownIdleRules.Level(10f, new[] { 10f, float.NaN, 10f, 10f, 10f }));
            Assert.False(TownIdleRules.Level(10f, new float[0]));
        }

        [Fact]
        public void A_pair_needs_a_partner_and_a_floor_sit_needs_flat_dry_ground()
        {
            foreach (IdleRole role in new[] { IdleRole.Townsman, IdleRole.Townswoman, IdleRole.TavernGoer, IdleRole.Guard, IdleRole.Beggar })
            foreach (IdleHour h in Hours)
            for (int seed = 0; seed < 300; seed++)
            {
                IdlePlan alone = TownIdleRules.Pick(role, h, false, false, true, 5, false, seed);
                if (alone != null) Assert.NotEqual(IdleKind.Pair, alone.Kind);
                IdlePlan sloped = TownIdleRules.Pick(role, h, false, true, false, 5, false, seed);
                if (sloped != null) Assert.NotEqual(IdleKind.Floor, sloped.Kind);
            }
        }

        [Fact]
        public void Guards_watch_and_talk_never_sit_cheer_or_dance()
        {
            foreach (IdleHour h in Hours)
            {
                HashSet<string> n = Names(IdleRole.Guard, h);
                Assert.Contains("watch", n);
                Assert.Empty(n.Except(new[] { "watch", "talk" }));
            }
            Assert.DoesNotContain("talk", Names(IdleRole.Guard, IdleHour.Night));
        }

        [Fact]
        public void Beggars_sit_by_day_and_stand_at_night()
        {
            Assert.Contains("beg_sit", Names(IdleRole.Beggar, IdleHour.Day));
            Assert.Equal(new[] { "beg_stand" }, Names(IdleRole.Beggar, IdleHour.Night).ToArray());
            Assert.Equal(new[] { "beg_stand" }, Names(IdleRole.Beggar, IdleHour.Day, flat: false).ToArray());
        }

        [Fact]
        public void The_tavern_cheers_and_dances_of_an_evening_with_a_crowd_one_dancer_at_a_time_and_only_men()
        {
            Assert.Contains("cheer", Names(IdleRole.TavernGoer, IdleHour.Evening));
            Assert.Contains("dance", Names(IdleRole.TavernGoer, IdleHour.Night));
            Assert.DoesNotContain("dance", Names(IdleRole.TavernGoer, IdleHour.Day));
            Assert.DoesNotContain("cheer", Names(IdleRole.TavernGoer, IdleHour.Day));
            HashSet<string> few = Names(IdleRole.TavernGoer, IdleHour.Evening, crowd: TownIdleRules.DanceCrowd - 1);
            Assert.DoesNotContain("dance", few);
            Assert.DoesNotContain("cheer", few);
            Assert.DoesNotContain("dance", Names(IdleRole.TavernGoer, IdleHour.Evening, danceNow: true));
            Assert.DoesNotContain("dance", Names(IdleRole.TavernGoer, IdleHour.Evening, female: true));
            Assert.Contains("cheer", Names(IdleRole.TavernGoer, IdleHour.Evening, female: true));
        }

        [Fact]
        public void Nobody_with_no_role_gets_an_idle()
        {
            foreach (IdleHour h in Hours) Assert.Empty(Names(IdleRole.None, h));
        }

        [Fact]
        public void The_same_seed_the_same_idle()
        {
            for (int seed = 0; seed < 200; seed++)
            {
                IdlePlan a = TownIdleRules.Pick(IdleRole.Townsman, IdleHour.Evening, false, true, true, 0, false, seed);
                IdlePlan b = TownIdleRules.Pick(IdleRole.Townsman, IdleHour.Evening, false, true, true, 0, false, seed);
                Assert.Equal(a.Name, b.Name);
                Assert.Equal(string.Join(",", a.Steps), string.Join(",", b.Steps));
            }
        }

        [Fact]
        public void A_floor_sit_goes_down_sits_and_gets_up_on_one_clip_number()
        {
            for (int seed = 0; seed < 300; seed++)
            {
                IdlePlan p = TownIdleRules.Pick(IdleRole.Beggar, IdleHour.Day, false, false, true, 0, false, seed);
                if (p == null || p.Kind != IdleKind.Floor) continue;
                Assert.Equal(3, p.Steps.Count);
                char k = p.Steps[0].Action.Last();
                Assert.Equal("act_sit_down_on_floor_" + k, p.Steps[0].Action);
                Assert.Equal("act_sit_idle_on_floor_" + k, p.Steps[1].Action);
                Assert.Equal("act_stand_up_floor_" + k, p.Steps[2].Action);
                Assert.True(p.Steps[0].ClipLength && p.Steps[2].ClipLength && !p.Steps[1].ClipLength);
                Assert.InRange(p.Steps[1].Seconds, 60f, 180f);
            }
        }

        [Fact]
        public void A_pairs_two_people_hold_for_the_same_time()
        {
            foreach (IdleHour h in new[] { IdleHour.Day, IdleHour.Evening })
            for (int seed = 0; seed < 300; seed++)
            {
                IdlePlan p = TownIdleRules.Pick(IdleRole.Townswoman, h, true, true, false, 0, false, seed);
                if (p == null || p.Kind != IdleKind.Pair) continue;
                Assert.NotEmpty(p.PartnerSteps);
                Assert.Equal(p.Steps.Sum(s => s.Seconds), p.PartnerSteps.Sum(s => s.Seconds), 3);
                if (p.Name == "joke") Assert.Equal("act_taunt_15", p.PartnerSteps.Last().Action);
            }
        }

        [Fact]
        public void Men_and_women_stand_on_their_own_clips()
        {
            for (int k = 0; k < 12; k++)
            {
                Assert.StartsWith("act_cwe_idle_m_", TownIdleRules.StandAction(false, k));
                Assert.Matches("^act_stand_(5|6|7|10)$", TownIdleRules.StandAction(true, k));
            }
        }

        [Fact]
        public void Every_idle_is_a_few_seconds_to_a_few_minutes()
        {
            foreach (IdleRole role in new[] { IdleRole.Townsman, IdleRole.Townswoman, IdleRole.TavernGoer, IdleRole.Guard, IdleRole.Beggar })
            foreach (IdleHour h in Hours)
            for (int seed = 0; seed < 300; seed++)
            {
                IdlePlan p = TownIdleRules.Pick(role, h, seed % 2 == 0, true, true, 5, false, seed);
                if (p != null) Assert.InRange(p.Seconds, 3f, 190f);
            }
        }

        // -- When it begins and ends -------------------------------------------------------------------------------------------

        [Fact]
        public void Who_may_begin()
        {
            bool Ok(IdleRole role = IdleRole.Townsman, float still = 5f, bool point = false, bool mounted = false, bool none = true, bool scripted = false, float dist = 10f, float since = 60f, int posed = 0) =>
                TownIdleRules.Eligible(role, still, point, mounted, none, scripted, dist, since, posed);
            Assert.True(Ok());
            Assert.False(Ok(role: IdleRole.None));
            Assert.False(Ok(still: TownIdleRules.StillSeconds - 0.1f));
            Assert.False(Ok(point: true));
            Assert.False(Ok(mounted: true));
            Assert.False(Ok(none: false));
            Assert.False(Ok(scripted: true));
            Assert.False(Ok(dist: TownIdleRules.Radius + 1f));
            Assert.False(Ok(since: TownIdleRules.Cooldown - 1f));
            Assert.False(Ok(posed: TownIdleRules.MaxPosed));
        }

        [Fact]
        public void An_idle_ends_when_he_is_moved_taken_or_left_behind()
        {
            Assert.False(TownIdleRules.ShouldEnd(5f, 10f, 0f, false, false, 10f));
            Assert.True(TownIdleRules.ShouldEnd(10f, 10f, 0f, false, false, 10f));
            Assert.True(TownIdleRules.ShouldEnd(5f, 10f, 0.5f, false, false, 10f));
            Assert.True(TownIdleRules.ShouldEnd(5f, 10f, 0f, true, false, 10f));
            Assert.True(TownIdleRules.ShouldEnd(5f, 10f, 0f, false, true, 10f));
            Assert.True(TownIdleRules.ShouldEnd(5f, 10f, 0f, false, false, TownIdleRules.Radius + 20f));
            Assert.False(TownIdleRules.ShouldEnd(5f, 10f, 0f, false, false, TownIdleRules.Radius + 10f));   // (no flicker at the edge)
        }

        // -- Native clips in the people's own sets ------------------------------------------------------------------------------

        private static string Root()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "tools", "anim", "town_idles", "native_town_actions.tsv"))) return d.FullName;
            throw new DirectoryNotFoundException("tools/anim/town_idles/native_town_actions.tsv not found above " + AppContext.BaseDirectory);
        }

        private static Dictionary<(string Set, string Action), (string Clip, string Source)> Table()
        {
            var t = new Dictionary<(string, string), (string, string)>();
            foreach (string line in File.ReadAllLines(Path.Combine(Root(), "tools", "anim", "town_idles", "native_town_actions.tsv")))
            {
                if (line.StartsWith("#") || line.Length == 0) continue;
                string[] f = line.Split('\t');
                t[(f[0], f[1])] = (f[2], f[3]);
            }
            return t;
        }

        /// <summary>The sets each role's people use (the fixture's), men's and women's.</summary>
        private static readonly (IdleRole Role, bool Female, string[] Sets)[] Cast =
        {
            (IdleRole.Townsman, false, new[] { "as_human_villager", "as_human_villager_2", "as_human_villager_3", "as_human_villager_with_backpack" }),
            (IdleRole.Townswoman, true, new[] { "as_human_female_villager", "as_human_female_villager_2" }),
            (IdleRole.Guard, false, new[] { "as_human_guard", "as_human_unarmed_guard", "as_human_gangleader_bodyguard" }),
            (IdleRole.Guard, true, new[] { "as_human_female_guard" }),
            (IdleRole.Beggar, false, new[] { "as_human_beggar" }),
            (IdleRole.Beggar, true, new[] { "as_human_female_beggar" }),
            (IdleRole.TavernGoer, false, new[] { "as_human_villager_in_tavern", "as_human_warrior_in_tavern", "as_human_villager_in_aserai_tavern" }),
            (IdleRole.TavernGoer, true, new[] { "as_human_female_villager_in_tavern" }),
        };

        [Fact]
        public void Every_action_played_has_a_native_clip_in_the_players_set()
        {
            var t = Table();
            var missing = new List<string>();
            int checkedPairs = 0;
            foreach ((IdleRole role, bool female, string[] sets) in Cast)
            {
                var acts = new SortedSet<string>(StringComparer.Ordinal);
                foreach (IdleHour h in Hours)
                for (int seed = 0; seed < 500; seed++)
                {
                    IdlePlan p = TownIdleRules.Pick(role, h, female, true, true, TownIdleRules.DanceCrowd, false, seed);
                    if (p == null) continue;
                    foreach (IdleStep s in p.Steps) acts.Add(s.Action);
                    foreach (IdleStep s in p.PartnerSteps) acts.Add(s.Action);   // (partners: the same kinds of people round them)
                }
                Assert.NotEmpty(acts);
                foreach (string set in sets)
                foreach (string a in acts)
                {
                    checkedPairs++;
                    if (!t.TryGetValue((set, a), out var c)) missing.Add($"{a} in {set}");
                    else if (c.Source != "native") missing.Add($"{a} in {set}: clip {c.Clip} is not one native plays");
                }
            }
            Assert.True(missing.Count == 0, string.Join("; ", missing));
            Assert.True(checkedPairs > 100, $"only {checkedPairs} checked");
        }

        [Fact]
        public void Our_actions_are_the_lords_idles_and_the_tavern_dance()
        {
            var t = Table();
            for (int k = 1; k <= 6; k++) Assert.Equal("anim_lord_idle_" + k, t[("as_human_villager", "act_cwe_idle_m_" + k)].Clip);
            Assert.Equal("anim_tavern_dance_norse", t[("as_human_villager_in_tavern", "act_cwe_dance_norse")].Clip);
        }

        [Fact]
        public void Our_actions_are_declared_and_set_in_our_module_xml()
        {
            string md = Path.Combine(Root(), "CalradiaWorldEngine", "ModuleData");
            string types = File.ReadAllText(Path.Combine(md, "action_types.xml"));
            string sets = File.ReadAllText(Path.Combine(md, "action_sets.xml"));
            foreach (string a in TownIdleRules.AllActions().Where(x => x.StartsWith("act_cwe_")))
            {
                Assert.Contains($"name=\"{a}\"", types);
                Assert.Contains($"type=\"{a}\"", sets);
            }
            Assert.Contains("act_cwe_dance_norse", TownIdleRules.AllActions());
        }

        // -- Persistent Bannerlord's own clips (town_idles_pb, R-144) -------------------------------------------------------------

        private static readonly string[] PbNames = { "watch", "rest", "beg_sit" };

        [Fact]
        public void Pb_off_plans_are_unchanged_and_pb_changes_only_watch_rest_and_beg_sit()
        {
            int changed = 0;
            foreach ((IdleRole role, bool female, string[] _) in Cast)
            foreach (IdleHour h in Hours)
            for (int seed = 0; seed < 400; seed++)
            {
                IdlePlan off = TownIdleRules.Pick(role, h, female, true, true, TownIdleRules.DanceCrowd, false, seed);
                IdlePlan on = TownIdleRules.Pick(role, h, female, true, true, TownIdleRules.DanceCrowd, false, seed, true);
                if (off == null) { Assert.Null(on); continue; }
                // The same draw: the same idle, the same kind and the same number of steps (the fallback replays it natively).
                Assert.Equal(off.Name, on.Name);
                Assert.Equal(off.Kind, on.Kind);
                Assert.Equal(off.Steps.Count, on.Steps.Count);
                bool differs = false;
                for (int i = 0; i < off.Steps.Count; i++)
                    if (off.Steps[i].Action != on.Steps[i].Action)
                    {
                        differs = true;
                        Assert.True(on.Steps[i].Action.StartsWith("act_cwe_pb_") || on.Name == "watch", on.Steps[i].Action);   // (a PB-mode watch may draw another native stance)
                    }
                if (differs)
                {
                    changed++;
                    Assert.Contains(on.Name, PbNames);
                    Assert.False(female, $"{on.Name} for a woman took a PB clip");
                }
            }
            Assert.True(changed > 50, $"only {changed} plans took a PB clip");
        }

        [Fact]
        public void Pb_floor_sits_keep_natives_sit_down_and_stand_up()
        {
            for (int seed = 0; seed < 400; seed++)
            foreach (IdleRole role in new[] { IdleRole.Beggar, IdleRole.Townsman })
            {
                IdlePlan p = TownIdleRules.Pick(role, IdleHour.Evening, false, false, true, 0, false, seed, true);
                if (p == null || p.Kind != IdleKind.Floor) continue;
                Assert.Equal(3, p.Steps.Count);
                Assert.StartsWith("act_sit_down_on_floor_", p.Steps[0].Action);
                Assert.StartsWith("act_stand_up_floor_", p.Steps[2].Action);
                Assert.Equal(p.Steps[0].Action.Substring(p.Steps[0].Action.Length - 1), p.Steps[2].Action.Substring(p.Steps[2].Action.Length - 1));
            }
        }

        [Fact]
        public void Guards_draw_all_nine_pb_idles_and_still_some_native()
        {
            var seen = new HashSet<string>();
            for (int k = 0; k < 27; k++) seen.Add(TownIdleRules.GuardActionPb(k));
            for (int i = 1; i <= 9; i++) Assert.Contains("act_cwe_pb_guard_idle_" + i, seen);
            Assert.Contains(seen, a => a.StartsWith("act_cwe_idle_m_"));
        }

        [Fact]
        public void Every_pb_action_played_is_declared_and_set_in_the_companion()
        {
            string md = Path.Combine(Root(), "companion", "CalradiaWorldEnginePB", "ModuleData");
            string types = File.ReadAllText(Path.Combine(md, "cwe_pb_idle_types.xml"));
            string sets = File.ReadAllText(Path.Combine(md, "cwe_pb_idle_sets.xml"));
            string mbproj = File.ReadAllText(Path.Combine(md, "project.mbproj"));
            var pb = TownIdleRules.AllActions(true).Where(x => x.StartsWith("act_cwe_pb_")).ToList();
            Assert.True(pb.Count >= 13, $"only {pb.Count} PB actions played");
            foreach (string a in pb)
            {
                Assert.Contains($"name=\"{a}\"", types);
                Assert.Contains($"type=\"{a}\" animation=\"pb_", sets);
            }
            Assert.Contains("name=\"ModuleData/cwe_pb_idle_types.xml\"", mbproj);
            Assert.Contains("name=\"ModuleData/cwe_pb_idle_sets.xml\"", mbproj);
        }
    }
}
