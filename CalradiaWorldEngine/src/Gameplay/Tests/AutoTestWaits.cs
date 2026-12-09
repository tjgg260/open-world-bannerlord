using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:waits (vanilla completeness: "Wait here for some time" in a castle and a village; a town's is play:pacing).
        /// Under walking-time pacing, for the nearest castle and the nearest village the player may enter: walked into,
        /// T (CampRest) -- the castle's native town_wait_menus, the village's village_wait_menus, shown over the world --
        /// time skips, "Stop waiting" gives back the hidden visit menu with the player still inside (a village's native
        /// stop re-enters the village: VillageWaitPatch), time back to walking, and walked out.
        /// </summary>
        private IEnumerable<float> Waits()
        {
            SettlementPresence presence = SettlementPresence.Instance;
            Check(presence != null && GameplayHost.Patched.Any(p => p.Contains("village wait")),
                  $"settlement presence {(presence != null ? "up" : "MISSING")}; the village wait's stop patched ({GameplayHost.Patched.Any(p => p.Contains("village wait"))})");
            if (presence == null) yield break;
            RealTimePacing.Override = true;
            try
            {
                GoHome();
                yield return 3f;
                double walkRate = RealTimePacing.PlayDtPerSecond * RealTimePacing.HoursPerDt * RealTimePacing.WalkScale;
                IFaction mine = MobileParty.MainParty.MapFaction;
                Vec2 here = MobileParty.MainParty.Position.ToVec2();
                foreach (bool village in new[] { false, true })
                {
                    Settlement s = Settlement.All
                        .Where(x => (village ? x.IsVillage && x.Village.VillageState == Village.VillageStates.Normal : x.IsCastle && !x.IsUnderSiege) &&
                                    x.MapFaction != null && !x.MapFaction.IsAtWarWith(mine) && x.Party.MapEvent == null && presence.GateOf(x, out _, out _))
                        .OrderBy(x => (x.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
                    if (s != null && !village)
                    {
                        // A neutral visitor gets into a castle by request: its guards want a bribe (a pop-up in play; run
                        // 20261021_051953 was refused at castle_outside). The test pays it by battle_settings castle_bribe_auto.
                        BattleSettings.Override("castle_bribe_auto", "1");
                        if (Hero.MainHero.Gold < 5000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 5000 - Hero.MainHero.Gold);
                    }
                    Check(s != null, $"a {(village ? "village" : "castle")} to wait in: {s?.Name} ({s?.MapFaction?.Name})");
                    if (s == null) continue;
                    foreach (float w in WaitIn(s, walkRate, presence)) yield return w;
                    foreach (float w in Settle()) yield return w;
                }
            }
            finally
            {
                RealTimePacing.Override = false;
            }
            GoHome();
            yield return 1f;
        }

        private IEnumerable<float> WaitIn(Settlement s, double walkRate, SettlementPresence presence)
        {
            presence.GateOf(s, out Vec2 centre, out Vec2 gate);
            foreach (float w in MountTrace.Dismount(_world.MainAgent, Record)) yield return w;
            _world.MainAgent.TeleportToPosition(Ground(centre));
            for (int i = 0; i < 40 && presence.Inside != s; i++) yield return 0.5f;
            if (presence.Inside != s)
            {
                Fail($"not inside {s.Name} ({presence.LastRefusal})");
                yield break;
            }
            yield return 2f;
            // A talk someone else started (the evening cast, an alley's men) ends first: T refuses while talking. (Not
            // Settle: it closes the encounter, which is the visit itself -- run 20261021_000724.)
            if (Campaign.Current.ConversationManager.IsConversationInProgress) { Campaign.Current.ConversationManager.EndConversation(); yield return 1f; }
            string want = s.IsVillage ? CampRest.VillageWaitMenu : CampRest.TownWaitMenu;
            string refused = CampRest.TryRest();
            yield return 1f;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            Check(refused == null && menu?.GameMenu?.StringId == want && menu.GameMenu.IsWaitActive && OpenWorldMenuView.Instance?.MenuViewContext != null,
                  $"waiting in {s.Name} (T): menu {menu?.GameMenu?.StringId ?? "none"} {(refused != null ? "refused: " + refused : "")}, shown {OpenWorldMenuView.Instance?.MenuViewContext != null}, " +
                  $"party in {MobileParty.MainParty.CurrentSettlement?.Name?.ToString() ?? "nothing"}");
            foreach (float w in MeasureRate(4f)) yield return w;
            Check(RealTimePacing.Waiting && _rate > 0.5, $"{s.Name}'s wait skips time: {_rate:F2} campaign h/s (talk {Campaign.Current.ConversationManager.IsConversationInProgress})");
            menu = Campaign.Current.CurrentMenuContext;
            if (menu?.GameMenu?.StringId == want)
            {
                int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
                int stop = Enumerable.Range(0, n).FirstOrDefault(k => Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString == "wait_leave");
                menu.InvokeConsequence(stop);   // "Stop waiting"
                yield return 1.5f;
            }
            menu = Campaign.Current.CurrentMenuContext;
            string visit = s.IsVillage ? "village" : "castle";
            foreach (float w in MeasureRate(4f)) yield return w;
            Check(menu?.GameMenu?.StringId == visit && OpenWorldMenuView.Instance?.MenuViewContext == null && !RealTimePacing.Waiting && _rate < walkRate * 1.3 &&
                  presence.Inside == s && MobileParty.MainParty.CurrentSettlement == s,
                  $"stopped waiting: menu {menu?.GameMenu?.StringId ?? "none"} (unseen {OpenWorldMenuView.Instance?.MenuViewContext == null}), {_rate:F4} h/s, " +
                  $"still inside {presence.Inside?.Name?.ToString() ?? "nothing"} (party in {MobileParty.MainParty.CurrentSettlement?.Name?.ToString() ?? "nothing"})");
            foreach (float w in Settle()) yield return w;
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(gate + outward * 120f));
            for (int i = 0; i < 20 && presence.Inside != null; i++) yield return 0.5f;
            Check(presence.Inside == null && Campaign.Current.CurrentMenuContext == null && PlayerEncounter.Current == null,
                  $"walked out of {s.Name} (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, encounter {(PlayerEncounter.Current != null ? "open" : "closed")})");
        }
    }
}
