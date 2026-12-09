using System;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Menus;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    /// <summary>
    /// The camp's two native choices that are not a fight in place (HIDEOUTS_GAMEPLAY 3.7; vanilla completeness), from
    /// the camp's ring (the hidden hideout_place visit):
    /// <list type="bullet">
    /// <item><b>Send the men in</b>: at one of the player's own men, "Send the men in (N%)" runs native's "send_troops"
    /// (its cooldown, wounded and troop-count rules, its success chance). Native's encounter then starts the
    /// HideoutEventComponent battle with IsSendTroops and -- on the map only (ActiveState is MapState) -- switches to
    /// hideout_send_troops_wait; here the encounter menu's init is followed by that switch. The six-hour wait is shown over
    /// the world, time skips, and native's result menus (cleared / failed) end the encounter. OpenWorldBattles leaves that
    /// battle alone (<see cref="Owns"/>).</item>
    /// <item><b>Wait until nightfall / morning</b>: T at the camp (CampRest) runs native's "wait" option: hideout_wait,
    /// shown over the world. At its end native shows hideout_after_wait, whose sneak and assault open the troop screen
    /// and a hideout mission; here the visit's own unseen hideout_place comes back instead (the raid starts physically:
    /// a blow, walking in, the sentries).</item>
    /// </list>
    /// </summary>
    internal static class HideoutOrders
    {
        public static int Sent { get; private set; }
        public static int Waits { get; private set; }
        public static string Last { get; private set; } = "";

        /// <summary>A send-troops battle: native's wait menu decides it (OpenWorldBattles keeps out).</summary>
        public static bool Owns(MapEvent ev) =>
            ev != null && !ev.IsFinalized && ev.Component is HideoutEventComponent h && h.IsSendTroops;

        public static void Apply(Harmony h)
        {
            Patch(h, AccessTools.Method(typeof(HideoutCampaignBehavior), "hideout_wait_menu_on_consequence"), nameof(WaitOverPostfix));
            Patch(h, AccessTools.Method(typeof(EncounterGameMenuBehavior), "game_menu_encounter_on_init"), nameof(EncounterInitPostfix));
        }

        private static void Patch(Harmony h, System.Reflection.MethodBase target, string postfix)
        {
            string name = $"{target?.DeclaringType?.Name}.{target?.Name ?? postfix}";
            try
            {
                if (target == null) throw new MissingMethodException(postfix);
                h.Patch(target, postfix: new HarmonyMethod(typeof(HideoutOrders).GetMethod(postfix, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)));
                GameplayHost.Patched.Add($"{name} (postfix, hideout orders)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"{name}: {e.Message}");
            }
        }

        private static bool InWorld => OpenWorldCampaignContext.Current != null && Mission.Current != null;

        /// <summary>The wait is over: back to the camp's unseen visit, not native's after-wait menu.</summary>
        private static void WaitOverPostfix()
        {
            try
            {
                if (!InWorld || Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "hideout_after_wait") return;
                bool night = CampaignTime.Now.IsNightTime;
                GameMenu.SwitchToMenu("hideout_place");
                Last = $"waited until {(night ? "nightfall" : "morning")} ({CampaignTime.Now})";
                Log.Info($"hideouts: {Last} -- back at the camp (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId})");
                InformationManager.DisplayMessage(new InformationMessage(night ? "Night has fallen over the camp." : "Morning comes over the camp.", Colors.Yellow));
            }
            catch (Exception e)
            {
                Log.Info($"hideouts: after the wait: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>What native's UpdateHideoutHostileActionEncounter does on the map: the send-troops battle's wait.</summary>
        private static void EncounterInitPostfix()
        {
            try
            {
                if (!InWorld || Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "encounter") return;
                MapEvent ev = PlayerEncounter.Battle;
                if (!Owns(ev) || ev.MapEventSettlement == null || !ev.MapEventSettlement.IsHideout || ev.AttackerSide != ev.GetMapEventSide(ev.PlayerSide)) return;
                GameMenu.SwitchToMenu("hideout_send_troops_wait");
                Log.Info($"hideouts: the men go in at {ev.MapEventSettlement.Name} -- {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId} over the world");
            }
            catch (Exception e)
            {
                Log.Info($"hideouts: send troops' wait: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>T at the camp (CampRest): native's "wait"; null when it started, else why not.</summary>
        public static string Wait()
        {
            var menu = Campaign.Current.CurrentMenuContext;
            if (!NativeMenuOption.Run(menu, "wait", out string why)) return why == null ? "Not now." : "You cannot wait here now.";
            Waits++;
            Last = $"waiting at {Settlement()?.Name} ({Campaign.Current.CurrentMenuContext?.GameMenu?.StringId})";
            Log.Info($"hideouts: {Last}");
            return null;
        }

        private static TaleWorlds.CampaignSystem.Settlements.Settlement Settlement() => MobileParty.MainParty.CurrentSettlement;

        /// <summary>The camp the player is at, with its hidden visit menu up and nothing else going on.</summary>
        internal static HideoutPresence.Camp AtCamp()
        {
            HideoutPresence hp = HideoutPresence.Instance;
            HideoutPresence.Camp c = hp?.InsideCamp;
            if (c == null || HideoutRaid.Running || OpenWorldCampaignContext.InPlayerFight || MobileParty.MainParty.MapEvent != null) return null;
            if (Campaign.Current.ConversationManager.IsConversationInProgress) return null;
            return Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "hideout_place" ? c : null;
        }

        /// <summary>Runs native's "send_troops" (tests call it too); why not when it is not offered.</summary>
        public static bool SendTroops(out string why)
        {
            why = null;
            HideoutPresence.Camp c = AtCamp();
            if (c == null)
            {
                why = "not at a camp";
                return false;
            }
            float chance = Campaign.Current.Models.HideoutModel.GetSendTroopsSuccessChance(c.Spot.Settlement.Hideout);
            if (!NativeMenuOption.Run(Campaign.Current.CurrentMenuContext, "send_troops", out why)) return false;
            Sent++;
            Last = $"sent the men into {c.Spot.Id} ({chance:P0} chance); menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, " +
                   $"battle {(Owns(PlayerEncounter.Battle) ? "send troops" : PlayerEncounter.Battle != null ? "other" : "none")}";
            Log.Info($"hideouts: {Last}");
            return true;
        }

        /// <summary>"Send the men in (N%)" at one of the player's own men, in a camp's ring.</summary>
        public sealed class SendHandler : IInteractionHandler
        {
            public string Id => "sendtroops";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=!}");
                if (!(target is Agent a) || player == null || !a.IsHuman || !a.IsActive() || a == player) return false;
                Mission m = Mission.Current;
                if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation) return false;
                HideoutPresence.Camp c = AtCamp();
                if (c == null || Party.PartyPresence.Instance?.PartyOf(a) != MobileParty.MainParty) return false;
                if (!NativeMenuOption.Available(Campaign.Current.CurrentMenuContext, "send_troops", out _)) return false;
                float chance = Campaign.Current.Models.HideoutModel.GetSendTroopsSuccessChance(c.Spot.Settlement.Hideout);
                verb = new TextObject("{=!}Send the men in ({CHANCE}% chance)");
                verb.SetTextVariable("CHANCE", MathF.Round(chance * 100f));
                return true;
            }

            public bool Interact(Agent player, IFocusable target) => SendTroops(out _);
        }
    }
}
