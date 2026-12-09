using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Hideouts;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Menus;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Quests
{
    /// <summary>
    /// The last steps of three vanilla issues are buttons on menus the world keeps unseen (VANILLA_PARITY_AUDIT Q12; the
    /// settlement-menu key shows any of them, these put each at a place):
    /// <list type="bullet">
    /// <item><b>Revenue Farming</b> (a lord's villages): "Collect revenue" on the village's headman
    /// (village / revenue_farming_quest_collect_tax_menu_button; the wait menu, the village events and the completion are shown
    /// natively), "Hand over the revenue" at the keep door of the quest giver's town or castle
    /// (talk_to_steward_for_revenue_town on town, talk_to_steward_for_revenue_castle on castle_guard);</item>
    /// <item><b>Lord Needs Garrison Troops</b>: "Talk to the garrison commander" at the keep door of its town or castle
    /// (talk_to_garrison_commander_town on town, talk_to_garrison_commander_castle on castle_guard);</item>
    /// <item><b>Gang Leader Needs to Offload Stolen Goods</b> (the "hideout boss" issue): "Approach to the meeting point" on a man
    /// of the quest's camp while the player stands in its ring (hideout_place / talk_to_boss). The boss's two dialogue lines test
    /// <c>ActiveState is MapState</c> inside closures; QuestScenes.GateClosures reads the world's map state for them.</item>
    /// </list>
    /// Each runs native's own option, its condition first (NativeMenuAction): every native check and consequence is native's.
    /// The keep door's list is Realm/RealmBridges.KeepOptions. Off with quest_menu_bridges.
    /// </summary>
    public static class QuestMenuBridges
    {
        public static bool Enabled => BattleSettings.QuestMenuBridges && QuestScenes.Enabled;

        public static int Runs { get; private set; }

        private sealed class Step
        {
            public string Id, Text, TownMenu, TownOption, CastleMenu, CastleOption;
        }

        private static readonly Step[] KeepSteps_ =
        {
            new Step
            {
                Id = "quest_revenue", Text = "{=voXpzZdH}Hand over the revenue",
                TownMenu = "town", TownOption = "talk_to_steward_for_revenue_town", CastleMenu = "castle_guard", CastleOption = "talk_to_steward_for_revenue_castle",
            },
            new Step
            {
                Id = "quest_garrison", Text = "{=FirEOQaI}Talk to the garrison commander",
                TownMenu = "town", TownOption = "talk_to_garrison_commander_town", CastleMenu = "castle_guard", CastleOption = "talk_to_garrison_commander_castle",
            },
        };

        /// <summary>The quest steps the keep door offers in this settlement now: a step is offered when its native option is (its
        /// condition holds); a disabled one says why when picked.</summary>
        public static List<(string Id, string Text, Action Run)> KeepSteps(Settlement s)
        {
            var list = new List<(string, string, Action)>();
            if (!Enabled || s == null || Settlement.CurrentSettlement != s || !(s.IsTown || s.IsCastle)) return list;
            foreach (Step st in KeepSteps_)
            {
                string menu = s.IsTown ? st.TownMenu : st.CastleMenu, option = s.IsTown ? st.TownOption : st.CastleOption;
                if (!NativeMenuAction.Offered(menu, option, out bool enabled, out string tooltip)) continue;
                list.Add((st.Id, new TextObject(st.Text).ToString(), () => Take(menu, option, enabled, tooltip)));
            }
            return list;
        }

        private static void Take(string menu, string option, bool enabled, string tooltip)
        {
            if (!enabled)
            {
                InformationManager.DisplayMessage(new InformationMessage(string.IsNullOrEmpty(tooltip) ? "Not now." : tooltip));
                return;
            }
            Runs++;
            NativeMenuAction.Run(menu, option);
        }

        public static void Hook()
        {
            InteractionHub.RegisterFirst(new VillageHeadmanHandler());
            InteractionHub.RegisterFirst(new CampBossHandler());
        }

        // ---------------------------------------------------------------- the offered-now check, once in a while

        private static readonly Dictionary<string, (float At, bool Offered)> Cache = new Dictionary<string, (float, bool)>();

        /// <summary>Whether the option is offered and enabled, asked at most twice a second (a prompt asks every frame).</summary>
        private static bool OfferedNow(string menu, string option)
        {
            float now = Mission.Current?.CurrentTime ?? 0f;
            string key = menu + "/" + option;
            if (Cache.TryGetValue(key, out var c) && now - c.At < 0.5f && now >= c.At) return c.Offered;
            bool offered = NativeMenuAction.Offered(menu, option, out bool enabled, out _) && enabled;
            Cache[key] = (now, offered);
            return offered;
        }

        private static bool Quiet() =>
            Campaign.Current != null && Mission.Current != null && Mission.Current.Mode != MissionMode.Battle && !Campaign.Current.ConversationManager.IsConversationInProgress &&
            !SettlementMenuKey.Shows;

        private static CharacterObject CharacterOf(Agent a) => People.SettlementPeople.Instance?.Of(a)?.Character?.Character as CharacterObject;

        // ---------------------------------------------------------------- Revenue Farming: the village's headman

        private sealed class VillageHeadmanHandler : IInteractionHandler
        {
            public string Id => "questrevenuevillage";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=mcrjFxDQ}Collect revenue");
                if (!Enabled || !(target is Agent a) || a == player || !a.IsActive() || !Quiet()) return false;
                Settlement s = Settlement.CurrentSettlement;
                if (s == null || !s.IsVillage || !Settlements.SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext)) return false;
                return OfferedNow("village", "revenue_farming_quest_collect_tax_menu_button") && CharacterOf(a)?.Occupation == Occupation.Headman;
            }

            public bool Interact(Agent player, IFocusable target)
            {
                Runs++;
                return NativeMenuAction.Run("village", "revenue_farming_quest_collect_tax_menu_button");
            }
        }

        // ---------------------------------------------------------------- Offload Stolen Goods: the camp's men

        private sealed class CampBossHandler : IInteractionHandler
        {
            public string Id => "questcampboss";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=wbSXI6iq}Approach to the meeting point");
                if (!Enabled || !(target is Agent a) || a == player || !a.IsActive() || !Quiet()) return false;
                HideoutPresence.Camp camp = HideoutPresence.Instance?.InsideCamp;
                if (camp == null || !HideoutPresence.IsHiddenMenu(Campaign.Current.CurrentMenuContext)) return false;
                return OfferedNow("hideout_place", "talk_to_boss") && camp.People.Any(p => p.Agent == a);
            }

            public bool Interact(Agent player, IFocusable target)
            {
                Runs++;
                return NativeMenuAction.Run("hideout_place", "talk_to_boss");
            }
        }
    }
}
