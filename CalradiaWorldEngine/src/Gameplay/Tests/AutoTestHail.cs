using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:hail (vanilla completeness: meeting a party at will): a peaceful party brought by -- "Hail" at one of its
        /// men opens the native meeting with its leader, and leaving closes it; bandits -- "Confront" at one of theirs is
        /// offered; striking one of them starts the fight in place, won and played through.
        /// </summary>
        private IEnumerable<float> Hail()
        {
            var handler = new PartyHail.Handler();
            // Men are shown only out of the player's view; the parties are brought close for the test (run 20261021_000724:
            // the caravan came into view 32 s later).
            PartyPresence.TestIgnoreView = true;
            try
            {
            foreach (float w in HailSteps(handler)) yield return w;
            }
            finally
            {
                PartyPresence.TestIgnoreView = false;
            }
        }

        /// <summary>The cheat's blow (the main agent's), or none when it can't be dealt (run 20261021_000724 threw here).</summary>
        private void KillSafe(Agent a)
        {
            try { _world.KillAgentCheat(a); }
            catch (Exception e) { Record($"  (a cheat blow at #{a.Index} failed: {e.GetType().Name})"); }
        }

        /// <summary>An active man hostile to the player's team (an invalid team's IsEnemyOf threw: run 20261021_051953).</summary>
        private bool IsFoeOfPlayer(Agent a)
        {
            try { return a != null && a.IsActive() && a.IsHuman && a.Team != null && a.Team.IsValid && _world.PlayerTeam != null && a.Team.IsEnemyOf(_world.PlayerTeam); }
            catch (Exception) { return false; }
        }

        /// <summary>Villagers or a caravan at peace with the player, nearest: one out on the map first, else one taken out of its
        /// settlement (at a campaign's first day they are all inside: run 20261104_221838, the Mini save).</summary>
        private static MobileParty PeacefulParty(Vec2 here)
        {
            MobileParty p = MobileParty.All
                .Where(x => x.IsActive && x != MobileParty.MainParty && (x.IsVillager || x.IsCaravan) && x.MapEvent == null && x.SiegeEvent == null && !x.IsCurrentlyAtSea
                            && x.MapFaction != null && !x.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction) && x.MemberRoster.TotalHealthyCount > 0)
                .OrderBy(x => x.CurrentSettlement == null ? 0 : 1).ThenBy(x => (x.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (p != null && p.CurrentSettlement != null) TaleWorlds.CampaignSystem.Actions.LeaveSettlementAction.ApplyForParty(p);
            return p;
        }

        private IEnumerable<float> HailSteps(PartyHail.Handler handler)
        {
            Check(InteractionHub.Registered.Any(h => h.Id == "hail"), "the hail handler registered");
            GoHome();
            yield return 2f;
            Vec2 here = MobileParty.MainParty.Position.ToVec2();

            // 1. A peaceful party: hailed.
            MobileParty friend = PeacefulParty(here);
            if (friend == null) Fail("no villagers or caravan at peace near home");
            else
            {
                friend.Position = new CampaignVec2(here + new Vec2(0.25f, 0.25f), true);
                friend.Ai.SetDoNotMakeNewDecisions(true);
                friend.SetMoveModeHold();
                List<Agent> men = new List<Agent>();
                for (int i = 0; i < 40 && men.Count == 0; i++) { yield return 0.5f; men = PartyPresence.Instance?.MenOf(friend).Where(a => !(a.Character is CharacterObject c && c.IsHero)).ToList() ?? new List<Agent>(); }
                Agent man = men.FirstOrDefault();
                Check(man != null, $"{friend.Name}'s men shown ({men.Count})");
                if (man != null)
                {
                    _world.MainAgent.TeleportToPosition(man.Position + (man.LookDirection.AsVec2.LengthSquared > 0.01f ? man.LookDirection.AsVec2.Normalized() : new Vec2(1f, 0f)).ToVec3() * 2f);
                    yield return 1f;
                    bool can = handler.CanInteract(_world.MainAgent, man, out TextObject verb);
                    Check(can && verb.ToString().StartsWith("Hail"), $"the prompt at one of them: \"{verb}\"");
                    bool met = can && handler.Interact(_world.MainAgent, man);
                    for (int i = 0; i < 10 && !Campaign.Current.ConversationManager.IsConversationInProgress; i++) yield return 0.5f;
                    Check(met && PlayerEncounter.Current != null && Campaign.Current.ConversationManager.IsConversationInProgress,
                          $"hailed: the native meeting with {friend.Name}'s leader ({OpenWorldConversations.Instance?.LastPartner})");
                    if (BattleSettings.HailNoMenu)
                    {
                        // hail_no_menu (audit item 13): the talk closed with no choice taken, as Escape closes it; no menu may come up after.
                        int quiet0 = PartyHail.HailsLeftQuietly;
                        yield return 2f;
                        Campaign.Current.ConversationManager.EndConversation();
                        string menuSeen = null;
                        for (int i = 0; i < 12; i++)
                        {
                            var mc = Campaign.Current.CurrentMenuContext;
                            if (mc != null && !Settlements.SettlementPresence.IsHiddenVisitMenu(mc)) menuSeen = mc.GameMenu?.StringId;
                            if (PlayerEncounter.Current == null && WorldRunning()) break;
                            yield return 0.5f;
                        }
                        Check(menuSeen == null && PartyHail.HailsLeftQuietly > quiet0, $"hail_no_menu: the talk closed with no choice -- no menu shown ({menuSeen ?? "none"}), the encounter left quietly ({PartyHail.HailsLeftQuietly - quiet0})");
                    }
                    else
                    {
                    foreach (float w in DriveConversation("hail")) yield return w;
                    var seen = new List<string>();
                    foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), seen)) yield return w;
                    foreach (string s in seen) Record("  " + s);
                    }
                    Check(PlayerEncounter.Current == null && WorldRunning(), "left them: the encounter closed, the world running");
                }
                friend.Ai.SetDoNotMakeNewDecisions(false);
            }

            // 2. Bandits: "Confront" offered; a blow starts the fight.
            foreach (float w in Settle()) yield return w;
            GoHome();
            yield return 2f;
            // A shipped road ambush may already hold the band brought here, and it springs before the prompt is read (run
            // 20261203_124817: "Looters sprang at site 27", the prompt "" in the battle). This meeting is staged: no lure, no lurk.
            CalradiaWorldEngine.Gameplay.Ambush.Ambushes.TestNoLures = true;
            CalradiaWorldEngine.Gameplay.Ambush.Ambushes.Instance?.Release("the hail word stages its own meeting");
            MobileParty bandits = BringBandits(6);
            if (bandits == null) { Fail("no bandits"); yield break; }
            List<Agent> theirs = new List<Agent>();
            for (int i = 0; i < 40 && theirs.Count == 0; i++) { yield return 0.5f; theirs = PartyPresence.Instance?.MenOf(bandits).ToList() ?? new List<Agent>(); }
            Agent bandit = theirs.FirstOrDefault();
            Check(bandit != null, $"{bandits.Name}'s men shown ({theirs.Count})");
            if (bandit == null) yield break;
            _world.MainAgent.TeleportToPosition(bandit.Position + new Vec3(2f, 0f, 0.2f));
            yield return 0.5f;
            bool canB = handler.CanInteract(_world.MainAgent, bandit, out TextObject verbB);
            Check(canB && verbB.ToString().StartsWith("Confront"), $"the prompt at a bandit: \"{verbB}\"");
            int strikes0 = PartyHail.Strikes;
            _world.MainAgent.SetMortalityState(Agent.MortalityState.Invulnerable);
            _world.KillAgentCheat(bandit);   // (the player's blow: the cheat's blow is the main agent's)
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(PartyHail.Strikes > strikes0 && OpenWorldCampaignContext.InPlayerFight, $"a blow at one of them: the fight in place ({PartyHail.Last})");
            for (int i = 0; i < 240 && OpenWorldCampaignContext.InPlayerFight; i++)
            {
                if (i % 20 == 19)
                {
                    foreach (Agent a in _world.Agents.ToList())
                        if (_world.MainAgent != null && IsFoeOfPlayer(a)) KillSafe(a);
                }
                yield return 0.5f;
            }
            var seen2 = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), seen2)) yield return w;
            Check(!OpenWorldCampaignContext.InPlayerFight && PlayerEncounter.Current == null && WorldRunning(), $"won and played through ({string.Join("; ", seen2)})");
            if (_world.MainAgent != null) _world.MainAgent.SetMortalityState(Agent.MortalityState.Mortal);

            // 3. Another party's battle: joined on one side through native's join menu.
            foreach (float w in Settle()) yield return w;
            GoHome();
            yield return 2f;
            here = MobileParty.MainParty.Position.ToVec2();
            MobileParty raiders = BringBandits(8);
            MobileParty victims = PeacefulParty(here);
            if (raiders == null || victims == null) { Fail("no bandits or villagers for a battle to join"); yield break; }
            raiders.Position = new CampaignVec2(here + new Vec2(0.3f, 0.3f), true);
            victims.Position = new CampaignVec2(here + new Vec2(0.31f, 0.3f), true);
            victims.Ai.SetDoNotMakeNewDecisions(true);
            TaleWorlds.CampaignSystem.Actions.StartBattleAction.Apply(raiders.Party, victims.Party);
            var ev = raiders.MapEvent;
            Agent fighter = null;
            for (int i = 0; i < 60 && fighter == null; i++)
            {
                yield return 0.5f;
                fighter = _world.Agents.FirstOrDefault(a => a.IsActive() && Battle.JoinBattleHandler.Joinable(a) == ev && ev != null);
            }
            Check(ev != null && fighter != null, $"{raiders.Name} fall on {victims.Name} near the player: a battle shown ({(fighter != null ? "a fighter found" : "no fighter shown")})");
            if (fighter == null) yield break;
            _world.MainAgent.TeleportToPosition(fighter.Position + new Vec3(3f, 0f, 0.2f));
            yield return 0.5f;
            var join = new Battle.JoinBattleHandler();
            bool canJ = join.CanInteract(_world.MainAgent, fighter, out TextObject verbJ);
            Check(canJ, $"the prompt at one of its fighters: \"{verbJ}\"");
            bool joined = canJ && join.Interact(_world.MainAgent, fighter);
            for (int i = 0; i < 10 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "join_encounter"; i++) yield return 0.5f;
            string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            Check(joined && menu == "join_encounter", $"the native join menu over the world ({menu})");
            string why = null;
            bool helped = Campaign.Current.CurrentMenuContext != null && Menus.NativeMenuOption.Run(Campaign.Current.CurrentMenuContext, "join_encounter_help_defenders", out why);
            _world.MainAgent.SetMortalityState(Agent.MortalityState.Invulnerable);
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(helped && OpenWorldCampaignContext.InPlayerFight && MobileParty.MainParty.MapEvent == ev, $"helping {victims.Name}: the battle is the player's, in place ({why})");
            for (int i = 0; i < 240 && OpenWorldCampaignContext.InPlayerFight; i++)
            {
                if (i % 20 == 19)
                    foreach (Agent a in _world.Agents.ToList())
                        if (_world.MainAgent != null && IsFoeOfPlayer(a)) KillSafe(a);
                yield return 0.5f;
            }
            var seen3 = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), seen3)) yield return w;
            Check(!OpenWorldCampaignContext.InPlayerFight && PlayerEncounter.Current == null && WorldRunning(), $"won and played through ({string.Join("; ", seen3)})");
            victims.Ai.SetDoNotMakeNewDecisions(false);
            if (_world.MainAgent != null) _world.MainAgent.SetMortalityState(Agent.MortalityState.Mortal);
            GoHome();
        }
    }
}
