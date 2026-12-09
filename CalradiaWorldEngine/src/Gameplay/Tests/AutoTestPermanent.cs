using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        // ---------------------------------------------------------------- play:permanent

        /// <summary>
        /// play:permanent (finish list 16, party_permanent; not in "all", written 2026-11-04, not yet run): nobody of a fight vanishes
        /// in view as it ends. Everything counts as in the camera's view (PartyPresence.TestAllInView), so no man may go at all.
        /// <list type="bullet">
        /// <item>The logged case: bandits fight the player, the player's side gets clear and escapes. Their men stay in the world and
        /// walk back into their party's column: the same men, none spawned again.</item>
        /// <item>A won fight whose last man flees the field: all but one fall; with no blow landing for 80 s the stall rule has the last
        /// one flee (one against the player's one), running, not gone; still in view when his time to go is up (shortened to 10 s for
        /// the run), he walks off. (A morale drop alone makes nobody run in the world without battle_morale: run 20261104_221420.)</item>
        /// </list>
        /// play:permanent_off runs the same with the switch off and must fail (the men fade where they stand).
        /// </summary>
        private IEnumerable<float> PermanentTest(bool on)
        {
            // (Live, everything is on: closing in would keep the enemy on the player so nobody escapes, a general would form them up,
            // a witness could join, a chase could follow. This word is about the fight's end only.)
            Pin("fight_close_in", "0"); Pin("enemy_formations", "0"); Pin("party_witnesses", "0"); Pin("party_pursuit", "0");
            string before = BattleSettings.Raw("party_permanent");
            BattleSettings.Override("party_permanent", on ? "1" : "0");
            OpenWorldBattles.TestLeaveFieldGiveUp = 10f;
            try
            {
                foreach (float w in PermanentEscape(on)) yield return w;
                foreach (float w in PermanentRunners(on)) yield return w;
            }
            finally
            {
                OpenWorldBattles.TestLeaveFieldGiveUp = null;
                PartyPresence.TestAllInView = false;
                PartyPresence.TestIgnoreView = false;
                BattleSettings.Override("party_permanent", before);
                Agent me = _world.MainAgent;
                if (me != null && me.IsActive()) { me.Controller = AgentControllerType.Player; me.SetMortalityState(Agent.MortalityState.Mortal); }
            }
        }

        /// <summary>The bandits' men shown near the player (spawned anywhere: everything unseen for the moment), then the fight in
        /// place, their talk skipped. Returns the men the fight took.</summary>
        private IEnumerable<float> PermanentFight(MobileParty bandits, List<Agent> taken)
        {
            PartyPresence.TestIgnoreView = true;
            List<Agent> shown = new List<Agent>();
            for (int i = 0; i < 80 && shown.Count < Math.Min(4, bandits.MemberRoster.TotalHealthyCount); i++) { yield return 0.5f; shown = PartyPresence.Instance?.MenOf(bandits).ToList() ?? new List<Agent>(); }
            Check(shown.Count > 0, $"{bandits.Name}'s men shown ({shown.Count})");
            Agent me = _world.MainAgent;
            me.SetMortalityState(Agent.MortalityState.Invulnerable);
            me.Controller = AgentControllerType.None;   // (he stands: the fight's end is the test)
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try { EncounterManager.StartPartyEncounter(PartyBase.MainParty, bandits.Party); }
            finally { OpenWorldConversations.ForceSkipHostileMeetings = false; }
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.InPlayerFight, $"the fight with {bandits.Name} in place");
            yield return 2f;
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            taken.AddRange(battles?.PlayerFightEnemies() ?? new List<Agent>());
            // From here on the camera sees everything: nobody may leave the world.
            PartyPresence.TestIgnoreView = false;
            PartyPresence.TestAllInView = true;
            Record($"  {taken.Count} of {bandits.Name} in the fight ({taken.Count(a => shown.Contains(a))} of them the men who were walking)");
        }

        private IEnumerable<float> PermanentEscape(bool on)
        {
            foreach (float w in Settle()) yield return w;
            GoHome();
            yield return 2f;
            MobileParty bandits = BringBandits(10);
            if (bandits == null || _world.MainAgent == null) { Fail("no bandits near home"); yield break; }
            PartyPresence pp = PartyPresence.Instance;
            int inView0 = pp.InViewEvents, walked0 = OpenWorldBattles.EndsWalkedOn;
            var taken = new List<Agent>();
            foreach (float w in PermanentFight(bandits, taken)) yield return w;
            if (!OpenWorldCampaignContext.InPlayerFight || taken.Count == 0) { Fail("no fight to get away from"); yield break; }
            // The player's side gets clear: 300 m off, out of the enemy's reach (150 m) and past the escape distance (160 m).
            Agent me = _world.MainAgent;
            Vec2 from = me.Position.AsVec2;
            Vec2 away = from + new Vec2(300f, 0f);
            foreach (Agent a in _world.Agents.Where(a => a.IsActive() && a.IsHuman && a.Team == _world.PlayerTeam).ToList())
            {
                Vec2 off = a.Position.AsVec2 - from;
                a.TeleportToPosition(Ground(away + (off.LengthSquared < 400f ? off : off.Normalized() * 20f)));
            }
            for (int i = 0; i < 60 && OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            var battles = _world.GetMissionBehavior<OpenWorldBattles>();
            string outcome = battles?.LastOutcome ?? "";
            Check(!OpenWorldCampaignContext.InPlayerFight && outcome.StartsWith("escaped"), $"switch {(on ? "on" : "off")}: the player got away ({outcome})");
            var seen = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), seen)) yield return w;
            yield return 3f;   // (a fade takes a moment)
            int still = taken.Count(a => a.IsActive());
            Check(still == taken.Count, $"switch {(on ? "on" : "off")}: all {taken.Count} of the enemy still in the world after the fight ({still})");
            Check(OpenWorldBattles.EndsWalkedOn - walked0 >= taken.Count, $"they stood down and walked on ({OpenWorldBattles.EndsWalkedOn - walked0})");
            int back = 0, fresh = 0;
            for (int i = 0; i < 30; i++)
            {
                yield return 0.5f;
                List<Agent> column = pp.MenOf(bandits).ToList();
                back = column.Count(a => taken.Contains(a));
                fresh = column.Count(a => !taken.Contains(a));
                if (back >= taken.Count) break;
            }
            Check(back * 10 >= taken.Count * 7 && fresh == 0, $"the same men back in {bandits.Name}'s column: {back} of {taken.Count}, {fresh} new");
            Check(pp.InViewEvents == inView0, $"no man of the parties went in view ({pp.InViewEvents - inView0})");
            PartyPresence.TestAllInView = false;
            bandits.Ai.SetDoNotMakeNewDecisions(false);
            me = _world.MainAgent;
            if (me != null && me.IsActive()) { me.Controller = AgentControllerType.Player; me.SetMortalityState(Agent.MortalityState.Mortal); }
        }

        private IEnumerable<float> PermanentRunners(bool on)
        {
            foreach (float w in Settle()) yield return w;
            GoHome();
            yield return 2f;
            MobileParty bandits = BringBandits(6);
            if (bandits == null || _world.MainAgent == null) { Fail("no bandits near home"); yield break; }
            PartyPresence pp = PartyPresence.Instance;
            int fled0 = OpenWorldBattles.FledRunning, away0 = pp.WalkedAway;
            var taken = new List<Agent>();
            foreach (float w in PermanentFight(bandits, taken)) yield return w;
            if (!OpenWorldCampaignContext.InPlayerFight || taken.Count < 2) { Fail($"no fight with two or more ({taken.Count})"); yield break; }
            // All but one fall, and any who come up from the party's reserve; the last stands. The player stands and strikes no blow,
            // and his own are not counted with fight_close_in off, so after 40 s the stall rule walks them together, 40 s more and
            // the last man flees the field (one against one: the enemy is not the stronger).
            Agent last = taken.FirstOrDefault(a => a.IsActive());
            for (int i = 0; i < 360 && OpenWorldCampaignContext.InPlayerFight; i++)
            {
                if (i % 10 == 0) foreach (Agent a in _world.Agents.Where(IsFoeOfPlayer).Where(a => a != last).ToList()) KillSafe(a);
                yield return 0.5f;
            }
            List<Agent> runners = last != null ? new List<Agent> { last } : new List<Agent>();
            var battles = _world.GetMissionBehavior<OpenWorldBattles>();
            string outcome = battles?.LastOutcome ?? "";
            Check(!OpenWorldCampaignContext.InPlayerFight && outcome.StartsWith("victory"), $"switch {(on ? "on" : "off")}: won, the last man fled the field ({outcome})");
            var seen = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), seen)) yield return w;
            yield return 3f;
            Check(runners.Count > 0 && runners.All(a => a.IsActive()), $"switch {(on ? "on" : "off")}: the one who fled still in the world after the fight ({runners.Count(a => a.IsActive())} of {runners.Count})");
            Check(OpenWorldBattles.FledRunning - fled0 >= 1, $"he fled running, not gone where he stood ({OpenWorldBattles.FledRunning - fled0})");
            for (int i = 0; i < 40 && pp.WalkedAway - away0 < runners.Count; i++) yield return 0.5f;
            Check(pp.WalkedAway - away0 >= 1 && runners.All(a => a.IsActive()), $"in view when his time was up, he walked off ({pp.WalkedAway - away0}), not gone ({runners.Count(a => a.IsActive())} of {runners.Count} still here)");
            PartyPresence.TestAllInView = false;
            bandits.Ai.SetDoNotMakeNewDecisions(false);
            Agent me = _world.MainAgent;
            if (me != null && me.IsActive()) { me.Controller = AgentControllerType.Player; me.SetMortalityState(Agent.MortalityState.Mortal); }
        }
    }
}
