using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Party;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>Audit 1201 item 13 (tools/design/NO_MENU_SWEEP.md): the hail, the hunt's talk and the board's reader.</summary>
    public class NoMenuRulesTests
    {
        [Fact]
        public void A_dead_mule_carried_its_share_of_the_goods_and_never_more()
        {
            // 600 weight over 3 animals is 200 each, capped at 120; over 10 animals 60.
            Assert.Equal(120f, CarcassRules.Share(600f, 3, 120f));
            Assert.Equal(60f, CarcassRules.Share(600f, 10, 120f));
            Assert.Equal(0f, CarcassRules.Share(0f, 3, 120f));
            // All that fit, never more than the party has; heavy goods still give one when nothing else was taken.
            Assert.Equal(6, CarcassRules.Units(50, 10f, 60f, true));
            Assert.Equal(4, CarcassRules.Units(4, 10f, 60f, true));
            Assert.Equal(1, CarcassRules.Units(3, 200f, 60f, true));
            Assert.Equal(0, CarcassRules.Units(3, 200f, 60f, false));
            Assert.Equal(0, CarcassRules.Units(3, 200f, 0f, true));
            Assert.Equal(7, CarcassRules.Units(7, 0f, 0f, false));
        }

        [Fact]
        public void A_first_blow_warns_and_a_second_or_a_man_down_is_an_attack()
        {
            Assert.False(HailRules.StrikeIsAttack(1, false));
            Assert.True(HailRules.StrikeIsAttack(2, false));
            Assert.True(HailRules.StrikeIsAttack(1, true));
        }

        [Fact]
        public void The_hailed_man_speaks_only_for_a_troop_partner_of_his_own_occupation()
        {
            // D171: a caravan's mounted guard speaks for a caravan whose partner is a guard troop.
            Assert.True(HailRules.AddressedSpeaks(false, false, true));
            // A lord (hero partner) is never replaced, a hero never stands in, and a different occupation would break the lines.
            Assert.False(HailRules.AddressedSpeaks(true, false, true));
            Assert.False(HailRules.AddressedSpeaks(false, true, true));
            Assert.False(HailRules.AddressedSpeaks(false, false, false));
        }

        [Fact]
        public void Hail_hides_only_the_meeting_menu_of_a_peaceful_hail()
        {
            Assert.True(HailRules.HideMenu("encounter_meeting", true, true));
            Assert.False(HailRules.HideMenu("encounter_meeting", true, false));   // (a confrontation: native's)
            Assert.False(HailRules.HideMenu("encounter_meeting", false, true));   // (no hail of ours: a quest's or an ambush's meeting)
            Assert.False(HailRules.HideMenu("encounter", true, true));
        }

        [Fact]
        public void Hail_leaves_only_when_nothing_else_was_chosen()
        {
            Assert.True(HailRules.Leave(true, false, false, false, false));
            Assert.False(HailRules.Leave(false, false, false, false, false));   // (the encounter is gone already)
            Assert.False(HailRules.Leave(true, true, false, false, false));     // (a battle started)
            Assert.False(HailRules.Leave(true, false, true, false, false));     // ("Hand over your goods": hostile now)
            Assert.False(HailRules.Leave(true, false, false, true, false));     // ("Carry on, then": native leaves)
            Assert.False(HailRules.Leave(true, false, false, false, true));     // (a quest's party: its menu is the quest's)
        }

        [Fact]
        public void Hunt_answer_by_leave_and_kills()
        {
            Assert.Equal(HuntJoinRules.Line.Already, HuntJoinRules.Answer(true, false, 0));
            Assert.Equal(HuntJoinRules.Line.Refused, HuntJoinRules.Answer(false, false, 2));
            Assert.Equal(HuntJoinRules.Line.Late, HuntJoinRules.Answer(false, true, 1));
            Assert.Equal(HuntJoinRules.Line.Welcome, HuntJoinRules.Answer(false, true, 0));
        }

        [Fact]
        public void Hunt_search_radius_and_give_up()
        {
            Assert.Equal(600f, HuntJoinRules.SearchRadius(true, false, true));
            Assert.Equal(150f, HuntJoinRules.SearchRadius(false, false, true));
            Assert.Equal(300f, HuntJoinRules.SearchRadius(false, true, true));
            Assert.Equal(300f, HuntJoinRules.SearchRadius(false, false, false));
            Assert.False(HuntJoinRules.GiveUp(false, 1000f));
            Assert.False(HuntJoinRules.GiveUp(true, 179f));
            Assert.True(HuntJoinRules.GiveUp(true, 180f));
        }

        [Fact]
        public void Board_reader_prefers_town_people_then_guards_within_reach()
        {
            var c = new List<BoardTalkRules.Candidate>
            {
                new BoardTalkRules.Candidate { Distance = 3f, Guard = true },                  // 8
                new BoardTalkRules.Candidate { Distance = 6f, TownPerson = true },             // 6: picked
                new BoardTalkRules.Candidate { Distance = 1f },                                // 11
                new BoardTalkRules.Candidate { Distance = 2f, TownPerson = true, InTalk = true },
                new BoardTalkRules.Candidate { Distance = 1f, TownPerson = true, Child = true },
                new BoardTalkRules.Candidate { Distance = 0.5f, IsPlayer = true },
                new BoardTalkRules.Candidate { Distance = 2f, TownPerson = true, Hostile = true },
                new BoardTalkRules.Candidate { Distance = 2f, TownPerson = true, Mounted = true },
            };
            Assert.Equal(1, BoardTalkRules.PickReader(c, c.Count));
            Assert.Equal(0, BoardTalkRules.PickReader(c, 1));
        }

        [Fact]
        public void Board_no_reader_beyond_reach()
        {
            var c = new List<BoardTalkRules.Candidate> { new BoardTalkRules.Candidate { Distance = 25.5f, TownPerson = true } };
            Assert.Equal(-1, BoardTalkRules.PickReader(c, 1));
            Assert.Equal(-1, BoardTalkRules.PickReader(new List<BoardTalkRules.Candidate>(), 0));
        }

        [Fact]
        public void Board_offers_notices_first_up_to_the_cap()
        {
            BoardTalkRules.Offered(8, 3, out int n, out int s);
            Assert.Equal(6, n); Assert.Equal(0, s);
            BoardTalkRules.Offered(2, 7, out n, out s);
            Assert.Equal(2, n); Assert.Equal(4, s);
            BoardTalkRules.Offered(0, 0, out n, out s);
            Assert.Equal(0, n); Assert.Equal(0, s);
        }
    }
}
