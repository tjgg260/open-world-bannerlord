using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NavalDLC.ViewModelCollection.Port.PortScreenHandlers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// With naval play off (NavalFlags.SailingShut; naval_gate_off_guard) native's way to sea is a trap: "Set sail" leaves the
    /// party at sea on the map with the hero on the quay and no ship under him (NavalAtSea, which boards him, comes with the
    /// gate). So the option stays where it is, disabled, saying why, as native's own "you don't own any ships" does: nothing
    /// else in the menu moves, and GameMenu.GetLeaveMenuOptionIndex skips a disabled option, so the leave key and a walk out
    /// cannot take it. The consequence is held too, in case an option's enabled state is stale.
    /// <para>"Take a ferry" the same way (FerryCampaignBehavior, the village menu shown on the settlement-menu key; the only way
    /// into ferry state: the raft's PlayerDataForNavalAutoTravel names no village). Unguarded it takes the fare, sets the ships
    /// aside, puts the party at sea with its AI off and the map path to the far port; LivingWorld leaves a party in ferry state
    /// alone, so the party rides on the map and lands at the far gate while the hero, whom nothing carries, stands in the
    /// village; the next frame writes the party back to him. A fare paid, hours gone, nowhere reached.</para>
    /// <para>The port screen's Buy button disabled, with the same words (<see cref="NavalGateOffBuy"/>): the screen still shows
    /// the yard, and sells or repairs what a party already owns (an old save).</para>
    /// With the gate open every method here returns at its first line (its one check), and native runs as if unpatched. Applied at
    /// start-up, gate or no gate; a run without the DLC finds no target and touches no War Sails type.
    /// </summary>
    internal static class NavalGateOff
    {
        internal const string Why = "{=!}Your ships are not ready to sail in this world yet.";

        public static void Apply(Harmony h)
        {
            if (h == null) return;
            Type port = AccessTools.TypeByName("NavalDLC.CampaignBehaviors.NavalTransitionCampaignBehavior");
            if (port == null) return;   // (no War Sails)
            var disable = new HarmonyMethod(typeof(NavalGateOff), nameof(SailConditionPostfix));
            h.Patch(AccessTools.Method(port, "set_sail_condition"), postfix: disable);
            h.Patch(AccessTools.Method(port, "set_sail_consequence"), prefix: new HarmonyMethod(typeof(NavalGateOff), nameof(SailConsequencePrefix)));
            // A port castle's or village's own "Set sail" (a leave option, before its plain Leave).
            h.Patch(AccessTools.Method(typeof(TaleWorlds.CampaignSystem.CampaignBehaviors.PlayerTownVisitCampaignBehavior), "game_menu_set_sail_leave_on_condition"), postfix: disable);
            Type ferry = AccessTools.TypeByName("NavalDLC.CampaignBehaviors.FerryCampaignBehavior");
            h.Patch(AccessTools.Method(ferry, "game_menu_ferry_target_on_condition"), postfix: disable);
            h.Patch(AccessTools.Method(ferry, "game_menu_ferry_target_on_consequence"), prefix: new HarmonyMethod(typeof(NavalGateOff), nameof(FerryConsequencePrefix)));
            NavalGateOffBuy.Apply(h);
        }

        /// <summary>"Take a ferry", had it been run anyway: nothing paid, nothing moved.</summary>
        private static bool FerryConsequencePrefix()
        {
            if (!NavalFlags.SailingShut) return true;
            InformationManager.DisplayMessage(new InformationMessage(new TextObject(Why).ToString(), Colors.Yellow));
            Log.Info("naval: the ferry refused, naval play is off");
            return false;
        }

        private static void SailConditionPostfix(MenuCallbackArgs args, ref bool __result)
        {
            if (!NavalFlags.SailingShut || !__result || MobileParty.MainParty == null || MobileParty.MainParty.IsCurrentlyAtSea) return;
            args.IsEnabled = false;
            args.Tooltip = new TextObject(Why);
        }

        /// <summary>The port menu's sail option, had it been run anyway: back to the town. (The same consequence is the "Leave"
        /// of a party already at sea, in castle and village menus: that one goes through.)</summary>
        private static bool SailConsequencePrefix()
        {
            if (!NavalFlags.SailingShut || MobileParty.MainParty == null || MobileParty.MainParty.IsCurrentlyAtSea) return true;
            InformationManager.DisplayMessage(new InformationMessage(new TextObject(Why).ToString(), Colors.Yellow));
            Log.Info("naval: Set sail refused, naval play is off");
            GameMenu.ActivateGameMenu("town");
            return false;
        }
    }

    /// <summary>The Buy button of the port screen (PortScreenHandler.GetCanBuyShip, what PortVM.BuyAction reads), apart from NavalGateOff:
    /// its signature names War Sails' view model type, so it is reached only with the DLC there.</summary>
    internal static class NavalGateOffBuy
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Apply(Harmony h) =>
            h.Patch(AccessTools.Method(typeof(PortScreenHandler), nameof(PortScreenHandler.GetCanBuyShip)), postfix: new HarmonyMethod(typeof(NavalGateOffBuy), nameof(CanBuyPostfix)));

        private static void CanBuyPostfix(ref PortActionInfo __result)
        {
            if (!NavalFlags.SailingShut || !__result.IsRelevant || !__result.IsEnabled) return;
            __result = PortActionInfo.CreateValid(false, 0, __result.ActionName, new TextObject(NavalGateOff.Why));
        }
    }
}
