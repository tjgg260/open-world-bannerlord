using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Menus;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:getaway (vanilla completeness: native's "Try to get away", leaving soldiers behind): bandits attack the
        /// player's party of 40; once the fight is on the player rides 260 m clear of every enemy while their men fight on.
        /// After Battle.LeaveBehind.Seconds native's acceptance runs (men and baggage lost), the fight ends in place with
        /// the rearguard left behind, native's debrief menu shows over the world and its Continue ends the encounter.
        /// </summary>
        private IEnumerable<float> GetAwayTest()
        {
            GoHome();
            yield return 2f;
            int healthy = MobileParty.MainParty.MemberRoster.TotalHealthyCount;
            if (healthy < 40) MobileParty.MainParty.MemberRoster.AddToCounts(Hero.MainHero.Culture.BasicTroop, 40 - healthy);
            Hero.MainHero.HitPoints = Hero.MainHero.MaxHitPoints;
            MobileParty bandits = BringBandits(60);
            if (bandits == null) { Fail("no bandits"); yield break; }
            yield return 2f;
            Agent me = _world.MainAgent;
            me.SetMortalityState(Agent.MortalityState.Invulnerable);
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try { EncounterManager.StartPartyEncounter(bandits.Party, PartyBase.MainParty); }   // they attack: the player's side defends
            finally { OpenWorldConversations.ForceSkipHostileMeetings = false; }
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.InPlayerFight && PartyBase.MainParty.Side == BattleSideEnum.Defender,
                  $"{bandits.Name} ({bandits.MemberRoster.TotalHealthyCount}) attack the player's {MobileParty.MainParty.MemberRoster.TotalHealthyCount}: in-place battle (player side {PartyBase.MainParty.Side})");
            if (!OpenWorldCampaignContext.InPlayerFight) yield break;
            // The lines meet: some of the player's men at the enemy (run 20261021_074217 rode off before any contact, a
            // plain escape).
            for (int i = 0; i < 90; i++)
            {
                List<Agent> theirs = _world.Agents.Where(IsFoeOfPlayer).ToList();
                bool contact = _world.Agents.Any(a => a.IsActive() && a.IsHuman && a != _world.MainAgent && a.Team != null && a.Team == _world.PlayerTeam &&
                                                      theirs.Any(e => (e.Position.AsVec2 - a.Position.AsVec2).LengthSquared < 15f * 15f));
                if (contact) { Record($"  the lines met after {i * 0.5f:F0} s"); break; }
                yield return 0.5f;
            }
            yield return 3f;
            int men = MobileParty.MainParty.MemberRoster.TotalManCount;
            int got = Battle.LeaveBehind.GotAway;
            // Ride clear: 260 m from the nearest bandit, away from the fight.
            List<Agent> foes = _world.Agents.Where(IsFoeOfPlayer).ToList();
            Vec2 foesAt = foes.Count > 0 ? foes.Aggregate(Vec2.Zero, (v, a) => v + a.Position.AsVec2) * (1f / foes.Count) : me.Position.AsVec2;
            Vec2 away = (me.Position.AsVec2 - foesAt).LengthSquared > 1f ? (me.Position.AsVec2 - foesAt).Normalized() : new Vec2(1f, 0f);
            foreach (float w in MountTrace.Dismount(me, Record)) yield return w;
            DateTime wall = DateTime.Now.AddSeconds(40);
            while (DateTime.Now < wall && Battle.LeaveBehind.GotAway == got && OpenWorldCampaignContext.InPlayerFight)
            {
                foes = _world.Agents.Where(IsFoeOfPlayer).ToList();
                me = _world.MainAgent ?? me;
                if (me == null || !me.IsActive()) break;
                float nearest = foes.Select(a => (a.Position.AsVec2 - me.Position.AsVec2).Length).DefaultIfEmpty(999f).Min();
                if (nearest < 220f) me.TeleportToPosition(Ground(foesAt + away * 260f));
                yield return 1f;
            }
            string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            Check(Battle.LeaveBehind.GotAway == got + 1 && !OpenWorldCampaignContext.InPlayerFight,
                  $"got away leaving men behind: {Battle.LeaveBehind.Last} (fighting {OpenWorldCampaignContext.InPlayerFight}; {_world.GetMissionBehavior<OpenWorldBattles>()?.LastOutcome})");
            Check(menu == "try_to_get_away_debrief" && OpenWorldMenuView.Instance?.MenuViewContext != null && MobileParty.MainParty.MemberRoster.TotalManCount < men,
                  $"native's debrief over the world (menu {menu ?? "none"}, shown {OpenWorldMenuView.Instance?.MenuViewContext != null}); party {men} -> {MobileParty.MainParty.MemberRoster.TotalManCount}");
            yield return 3f;
            Check(!OpenWorldCampaignContext.InPlayerFight, $"no new fight under the debrief (fighting {OpenWorldCampaignContext.InPlayerFight})");
            if (menu == "try_to_get_away_debrief") NativeMenuOption.Run(Campaign.Current.CurrentMenuContext, "try_to_get_away_continue", out _);
            yield return 2f;
            // The battle's encounter is over; standing in a town's walk-in area afterwards starts its (unseen) visit, which
            // is no part of it (integration run 20261021_173341: home is EN1's gate).
            Check(MobileParty.MainParty.MapEvent == null && (PlayerEncounter.Current == null || Settlements.SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext)),
                  $"the encounter is over (encounter {(PlayerEncounter.Current != null ? "open" : "closed")}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            me.SetMortalityState(Agent.MortalityState.Mortal);
            if (bandits.IsActive) bandits.Ai.SetDoNotMakeNewDecisions(false);
            GoHome();
            yield return 2f;
        }
    }
}
