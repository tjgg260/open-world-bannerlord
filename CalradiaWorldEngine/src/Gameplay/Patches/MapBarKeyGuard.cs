using System;
using HarmonyLib;
using SandBox.View.Missions;
using TaleWorlds.InputSystem;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Patches
{
    /// <summary>
    /// Keys our features share with the native map-bar keys of the open world (integration review, 2026-10-17). The world
    /// adds native MissionSingleplayerViewHandler, whose tick opens a screen for each GenericCampaignPanels key with no
    /// regard for what else the key does:
    /// <list type="bullet">
    /// <item>Ctrl+B / Ctrl+G (Naval/ShoreLaunch: launch or go ashore, haul) also opened the Banner window (B);</item>
    /// <item>the single-order pad button (Party/SingleOrders, default View/Back = ControllerLOption) also opened the
    /// Encyclopedia -- native binds that button to it;</item>
    /// <item>the notice panel's key (KingdomClan/NoticeView, notices_key U) also opened War Sails' fleet screen (U).</item>
    /// <item>Ctrl+K / Ctrl+Shift+K in the player's siege camp (Sieges/Breach: a breach point) would open the Kingdom screen
    /// (K); elsewhere Ctrl+K opens it as before.</item>
    /// </list>
    /// A prefix on the handler's tick skips its keys for the frame in which one of ours takes the press; any other
    /// press opens its screen as before (the Encyclopedia on the pad when no man of yours is under the aim or picked).
    /// </summary>
    internal static class MapBarKeyGuard
    {
        public static int Skipped { get; private set; }
        public static string LastSkip { get; private set; }

        public static void Apply(Harmony h)
        {
            try
            {
                var target = AccessTools.Method(typeof(MissionSingleplayerViewHandler), nameof(MissionSingleplayerViewHandler.OnMissionScreenTick));
                h.Patch(target, prefix: new HarmonyMethod(typeof(MapBarKeyGuard), nameof(Prefix)));
                GameplayHost.Patched.Add("MissionSingleplayerViewHandler.OnMissionScreenTick (prefix, shared keys)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"MissionSingleplayerViewHandler.OnMissionScreenTick: {e.Message}");
                Log.Info($"map-bar key guard: patch failed: {e.Message}");
            }
        }

        private static bool Prefix()
        {
            try
            {
                string why = Ours();
                if (why == null) return true;
                Skipped++;
                LastSkip = why;
                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>Which of our features takes this frame's press (null: none -- the native keys run).</summary>
        internal static string Ours()
        {
            if (!GameplayHost.IsOpenWorld(Mission.Current)) return null;
            bool ctrl = Input.IsKeyDown(InputKey.LeftControl) || Input.IsKeyDown(InputKey.RightControl);
            if (ctrl && (BattleSettings.EmbarkAnywhere || BattleSettings.Portage) && (Input.IsKeyPressed(InputKey.B) || Input.IsKeyPressed(InputKey.G)))
                return "shore launch (Ctrl+B / Ctrl+G)";
            if (ctrl && BattleSettings.SiegeBreachPoints && TaleWorlds.CampaignSystem.Party.MobileParty.MainParty?.BesiegedSettlement != null && Input.IsKeyPressed(InputKey.K))
                return "breach point (Ctrl+K / Ctrl+Shift+K in the siege camp)";
            if (Naval.NavalFlags.FleetKeyAtSea()) return "the fleet screen at sea (Naval/NavalAtSea)";
            Party.SingleOrders orders = Mission.Current.GetMissionBehavior<Party.SingleOrders>();
            if (orders != null && BattleSettings.SingleOrders && orders.TakesPadPress()) return "single order (pad)";
            if (KingdomClan.NoticeView.Current != null && KingdomClan.KingdomBuild.On &&
                WorldMap.CweMapKeys.Pressed(WorldMap.CweMapKeys.Notices)) return "notice panel";
            return null;
        }
    }
}
