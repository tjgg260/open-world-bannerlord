using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Party;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        // ---------------------------------------------------------------- play:witnesses, play:callhelp, play:haillords

        /// <summary>A party of this kind at peace with the player, free, nearest home (one out on the map first; else one in a settlement,
        /// taken out of it: at a campaign's first day caravans and villagers are all inside, run 20261104_221838); brought to stand at a
        /// point near the player (scene metres off) and held there. Its men are shown anywhere for the moment (TestIgnoreView).</summary>
        private MobileParty BringPeaceful(Func<MobileParty, bool> kind, Vec2 offMetres)
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            MobileParty p = MobileParty.All
                .Where(x => x.IsActive && x != MobileParty.MainParty && kind(x) && x.MapEvent == null && x.SiegeEvent == null && !x.IsCurrentlyAtSea && x.Army == null
                            && x.MapFaction != null && !x.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction) && x.MemberRoster.TotalHealthyCount > 0)
                .OrderBy(x => x.CurrentSettlement == null ? 0 : 1).ThenBy(x => x.IsCaravan ? 0 : 1).ThenBy(x => (x.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (p == null || _world.MainAgent == null) return null;
            if (p.CurrentSettlement != null) LeaveSettlementAction.ApplyForParty(p);
            Record($"  {p.Name} ({(p.IsCaravan ? "caravan" : p.IsVillager ? "villagers" : p.IsLordParty ? "lord's party" : "party")}, {p.MemberRoster.TotalHealthyCount} men) brought {offMetres.Length:F0} m from the player");
            p.Position = new CampaignVec2(LivingWorld.SceneToMap(_world.MainAgent.Position.AsVec2 + offMetres), true);
            p.Ai.SetDoNotMakeNewDecisions(true);
            p.SetMoveModeHold();
            p.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
            return p;
        }

        private IEnumerable<float> WaitShown(MobileParty p, int atLeast)
        {
            PartyPresence.TestIgnoreView = true;
            for (int i = 0; i < 40 && (PartyPresence.Instance?.ShownOf(p) ?? 0) < atLeast; i++) yield return 0.5f;
        }

        /// <summary>The player's fight with these bandits, in place, their talk skipped; the player stands, invulnerable.</summary>
        private IEnumerable<float> StartFightWith(MobileParty bandits)
        {
            Agent me = _world.MainAgent;
            me.SetMortalityState(Agent.MortalityState.Invulnerable);
            me.Controller = AgentControllerType.None;
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try { EncounterManager.StartPartyEncounter(PartyBase.MainParty, bandits.Party); }
            finally { OpenWorldConversations.ForceSkipHostileMeetings = false; }
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.InPlayerFight, $"the fight with {bandits.Name} in place");
        }

        /// <summary>The player's fight won (the enemy's men struck down) and played through.</summary>
        private IEnumerable<float> WinFight(string tag)
        {
            for (int i = 0; i < 240 && OpenWorldCampaignContext.InPlayerFight; i++)
            {
                if (i % 10 == 9) foreach (Agent a in _world.Agents.Where(IsFoeOfPlayer).ToList()) KillSafe(a);
                yield return 0.5f;
            }
            var seen = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), seen)) yield return w;
            Check(!OpenWorldCampaignContext.InPlayerFight && WorldRunning(), $"{tag}: the fight won and played through ({string.Join("; ", seen)})");
            Agent me = _world.MainAgent;
            if (me != null && me.IsActive()) { me.Controller = AgentControllerType.Player; me.SetMortalityState(Agent.MortalityState.Mortal); }
        }

        /// <summary>A party with guards that the witnesses' rule sends against bandits: a caravan first, else a lord's party (also bound to,
        /// at a bar of 1.2), when the campaign has no caravan out yet.</summary>
        private static bool ArmedCaravan(MobileParty p) => p.IsCaravan || (p.IsLordParty && p.LeaderHero != null && p.LeaderHero != Hero.MainHero);

        /// <summary>
        /// play:witnesses (finish list 17, party_witnesses; not in "all", written 2026-11-04, not yet run): bandits fall on the player
        /// with an armed caravan and a villagers' party standing by in sight. The caravan's guards join the player's side by native's
        /// join (the caravan on the MapEvent's side, its walking men in the fight as they stood); the villagers flee (a march away,
        /// native's avoid initiative). play:witnesses_off: the same with the switch off, must fail (both stand and watch).
        /// </summary>
        private IEnumerable<float> WitnessesTest(bool on)
        {
            string before = BattleSettings.Raw("party_witnesses"), call = BattleSettings.Raw("party_call_help");
            BattleSettings.Override("party_witnesses", on ? "1" : "0");
            BattleSettings.Override("party_call_help", "0");
            var held = new List<MobileParty>();
            try
            {
                foreach (float w in Settle()) yield return w;
                GoHome();
                yield return 2f;
                MobileParty bandits = BringBandits(6);
                MobileParty caravan = BringPeaceful(ArmedCaravan, new Vec2(60f, 30f));
                MobileParty villagers = BringPeaceful(p => p.IsVillager, new Vec2(-50f, 40f));
                if (bandits == null || caravan == null || villagers == null) { Fail($"bandits {bandits != null}, caravan {caravan != null}, villagers {villagers != null}"); yield break; }
                held.Add(bandits); held.Add(caravan); held.Add(villagers);
                if (caravan.MemberRoster.TotalHealthyCount < 10) caravan.MemberRoster.AddToCounts(caravan.MemberRoster.GetTroopRoster().First(e => !e.Character.IsHero).Character, 10 - caravan.MemberRoster.TotalHealthyCount);
                foreach (float w in WaitShown(caravan, 4)) yield return w;
                foreach (float w in WaitShown(villagers, 2)) yield return w;
                Check(PartyPresence.Instance.ShownOf(caravan) > 0 && PartyPresence.Instance.ShownOf(villagers) > 0, $"{caravan.Name} ({PartyPresence.Instance.ShownOf(caravan)} shown) and {villagers.Name} ({PartyPresence.Instance.ShownOf(villagers)} shown) stand by");
                List<Agent> guards = PartyPresence.Instance.MenOf(caravan).ToList();
                Vec2 villagersAt = LivingWorld.MapToScene(villagers.Position.ToVec2());
                foreach (float w in StartFightWith(bandits)) yield return w;
                PartyPresence.TestIgnoreView = false;
                MapEvent ev = MobileParty.MainParty.MapEvent;
                int joined0 = Witnesses.Joined, fled0 = Witnesses.Fled;
                for (int i = 0; i < 30 && caravan.MapEvent == null; i++) yield return 0.5f;
                Record($"  {caravan.Name}: {Witnesses.Instance?.VerdictOf(caravan, ev)?.ToString() ?? "no verdict"}; {villagers.Name}: {Witnesses.Instance?.VerdictOf(villagers, ev)?.ToString() ?? "no verdict"}");
                Check(ev != null && caravan.MapEvent == ev && caravan.Party.Side == ev.PlayerSide && Witnesses.Joined > joined0,
                      $"switch {(on ? "on" : "off")}: {caravan.Name} joined the player's side of the MapEvent ({caravan.Party.Side})");
                yield return 3f;
                int fighting = guards.Count(a => a.IsActive() && a.Team == _world.PlayerTeam);
                Check(fighting > 0, $"its guards walking by are in the fight on the player's team ({fighting} of {guards.Count})");
                Check(Witnesses.Fled > fled0 && villagers.MapEvent == null && villagers.DefaultBehavior == AiBehavior.GoToPoint, $"switch {(on ? "on" : "off")}: {villagers.Name} flee ({villagers.DefaultBehavior})");
                yield return 6f;
                float moved = (LivingWorld.MapToScene(villagers.Position.ToVec2()) - LivingWorld.MapToScene(ev?.Position.ToVec2() ?? Vec2.Zero)).Length - (villagersAt - LivingWorld.MapToScene(ev?.Position.ToVec2() ?? Vec2.Zero)).Length;
                Check(moved > 2f, $"and they are getting away from it ({moved:F0} m farther)");
                foreach (float w in WinFight($"switch {(on ? "on" : "off")}")) yield return w;
                Check(caravan.IsActive && caravan.MapEvent == null, $"{caravan.Name} on its way again after the fight ({caravan.MemberRoster.TotalHealthyCount} healthy)");
            }
            finally
            {
                PartyPresence.TestIgnoreView = false;
                foreach (MobileParty p in held) if (p.IsActive) p.Ai.SetDoNotMakeNewDecisions(false);
                BattleSettings.Override("party_witnesses", before);
                BattleSettings.Override("party_call_help", call);
            }
        }

        /// <summary>
        /// play:callhelp (finish list 18, party_call_help; not in "all", written 2026-11-04, not yet run): in the player's fight with
        /// bandits, a caravan standing by that does not join of itself (party_witnesses off); "Call ... to help" at one of its men, and
        /// it joins the player's side by native's join. play:callhelp_off: the switch off, must fail (no prompt, nobody comes).
        /// </summary>
        private IEnumerable<float> CallHelpTest(bool on)
        {
            string before = BattleSettings.Raw("party_call_help"), wit = BattleSettings.Raw("party_witnesses");
            BattleSettings.Override("party_call_help", on ? "1" : "0");
            BattleSettings.Override("party_witnesses", "0");
            var held = new List<MobileParty>();
            try
            {
                foreach (float w in Settle()) yield return w;
                GoHome();
                yield return 2f;
                MobileParty bandits = BringBandits(6);
                MobileParty caravan = BringPeaceful(ArmedCaravan, new Vec2(40f, 20f));
                if (bandits == null || caravan == null) { Fail($"bandits {bandits != null}, caravan {caravan != null}"); yield break; }
                held.Add(bandits); held.Add(caravan);
                if (caravan.MemberRoster.TotalHealthyCount < 10) caravan.MemberRoster.AddToCounts(caravan.MemberRoster.GetTroopRoster().First(e => !e.Character.IsHero).Character, 10 - caravan.MemberRoster.TotalHealthyCount);
                foreach (float w in WaitShown(caravan, 4)) yield return w;
                foreach (float w in StartFightWith(bandits)) yield return w;
                PartyPresence.TestIgnoreView = false;
                MapEvent ev = MobileParty.MainParty.MapEvent;
                yield return 4f;
                Check(caravan.MapEvent == null, $"{caravan.Name} stands by, not in the fight of itself");
                Agent man = PartyPresence.Instance.MenOf(caravan).FirstOrDefault(a => !(a.Character is CharacterObject c && c.IsHero));
                if (man == null) { Fail($"{caravan.Name}'s men not shown"); yield break; }
                _world.MainAgent.TeleportToPosition(man.Position + new Vec3(2f, 0f, 0.2f));
                yield return 1f;
                var handler = new CallHelpHandler();
                bool can = handler.CanInteract(_world.MainAgent, man, out TextObject verb);
                Check(can && verb.ToString().StartsWith("Call"), $"switch {(on ? "on" : "off")}: the prompt at one of them: \"{verb}\"");
                int calls0 = CallHelpHandler.Calls;
                bool done = can && handler.Interact(_world.MainAgent, man);
                yield return 1f;
                Record($"  answered: {Witnesses.Last}");
                Check(done && CallHelpHandler.Calls > calls0 && caravan.MapEvent == ev && caravan.Party.Side == ev.PlayerSide, $"switch {(on ? "on" : "off")}: called, {caravan.Name} joined the player's side ({caravan.Party.Side})");
                foreach (float w in WinFight($"switch {(on ? "on" : "off")}")) yield return w;
            }
            finally
            {
                PartyPresence.TestIgnoreView = false;
                foreach (MobileParty p in held) if (p.IsActive) p.Ai.SetDoNotMakeNewDecisions(false);
                BattleSettings.Override("party_call_help", before);
                BattleSettings.Override("party_witnesses", wit);
            }
        }

        /// <summary>
        /// play:haillords (finish list 18, party_hail_lords; not in "all", written 2026-11-04, not yet run): a lord leading his party in
        /// the field, at peace with the player. The prompt at him is the hail's, and it opens the native encounter: the meeting talk with
        /// him (the agent already in the world, none spawned), then leaving closes it. play:haillords_off: the switch off, must fail
        /// (the plain talk takes him, no encounter).
        /// </summary>
        private IEnumerable<float> HailLordsTest(bool on)
        {
            string before = BattleSettings.Raw("party_hail_lords");
            BattleSettings.Override("party_hail_lords", on ? "1" : "0");
            MobileParty lordParty = null;
            try
            {
                foreach (float w in Settle()) yield return w;
                GoHome();
                yield return 2f;
                lordParty = BringPeaceful(p => p.IsLordParty && p.LeaderHero != null && !p.LeaderHero.IsWounded && p.LeaderHero != Hero.MainHero, new Vec2(30f, 20f));
                if (lordParty == null) { Fail("no lord's party at peace near home"); yield break; }
                Hero lord = lordParty.LeaderHero;
                Agent him = null;
                for (int i = 0; i < 40 && him == null; i++)
                {
                    PartyPresence.TestIgnoreView = true;
                    yield return 0.5f;
                    him = PartyPresence.Instance?.MenOf(lordParty).FirstOrDefault(a => a.Character == lord.CharacterObject);
                }
                PartyPresence.TestIgnoreView = false;
                Check(him != null, $"{lord.Name} walking with {lordParty.Name}");
                if (him == null) yield break;
                _world.MainAgent.TeleportToPosition(him.Position + new Vec3(2f, 0f, 0.2f));
                yield return 1f;
                IInteractionHandler h = InteractionHub.Instance?.HandlerFor(him, out TextObject verb);
                Check(h?.Id == "hail", $"switch {(on ? "on" : "off")}: the prompt at {lord.Name} is the hail's ({h?.Id ?? "none"})");
                bool met = h != null && InteractionHub.Instance.TryInteract(him);
                for (int i = 0; i < 10 && !Campaign.Current.ConversationManager.IsConversationInProgress; i++) yield return 0.5f;
                var conv = OpenWorldConversations.Instance;
                Check(met && PlayerEncounter.Current != null && Campaign.Current.ConversationManager.IsConversationInProgress && conv?.PartnerAgent == him && conv?.PartnerSpawned == false,
                      $"switch {(on ? "on" : "off")}: the native encounter, its meeting talk with {lord.Name} himself (encounter {(PlayerEncounter.Current != null ? "on" : "none")}, partner spawned {conv?.PartnerSpawned})");
                foreach (float w in DriveConversation("haillords")) yield return w;
                var seen = new List<string>();
                foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), seen)) yield return w;
                Check(PlayerEncounter.Current == null && WorldRunning(), $"left him: the encounter closed, the world running ({string.Join("; ", seen)})");
            }
            finally
            {
                PartyPresence.TestIgnoreView = false;
                if (lordParty != null && lordParty.IsActive) lordParty.Ai.SetDoNotMakeNewDecisions(false);
                BattleSettings.Override("party_hail_lords", before);
            }
        }
    }
}
