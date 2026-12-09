using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Naval;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using Helpers;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:port (vanilla completeness; a naval world): the harbourmaster at the nearest port town's docks; his prompt
        /// opens native's port menu over the world; the shipyard's screen (Browse shipyard) opens and closes back to it;
        /// trade at the port; repair if native offers it; "Go to the town center" back to the unseen visit; walking off
        /// ends it.
        /// </summary>
        private IEnumerable<float> Port()
        {
            Harbour h = Harbour.Instance;
            Check(h != null, "the harbour in the world (a naval world)");
            if (h == null) yield break;
            GoHome();
            yield return 2f;
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && s.HasPort && !s.IsUnderSiege).OrderBy(s => (s.PortPosition.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (town == null) { Fail("no port town"); yield break; }
            Vec2 port = LivingWorld.MapToScene(town.PortPosition.ToVec2()), gate = LivingWorld.MapToScene(town.GatePosition.ToVec2());
            Vec2 inland = (gate - port).LengthSquared > 1f ? (gate - port).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(port + inland * 60f));
            // He comes on duty out of the player's sight; the test stands right by his place (run 20261021_074217).
            Party.PartyPresence.TestIgnoreView = true;
            Agent master = null;
            try { for (int i = 0; i < 60 && master == null; i++) { yield return 0.5f; master = h.MasterOf(town); } }
            finally { Party.PartyPresence.TestIgnoreView = false; }
            Check(master != null, $"{town.Name}'s harbourmaster at the docks");
            if (master == null) yield break;
            Vec2 fwd = master.LookDirection.AsVec2.LengthSquared > 0.01f ? master.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            Vec2 xy = master.Position.AsVec2 + fwd * 1.5f;
            _world.MainAgent.TeleportToPosition(new Vec3(xy.x, xy.y, master.Position.z + 0.1f));
            _world.MainAgent.LookDirection = new Vec3(-fwd.x, -fwd.y, 0f);
            yield return 1f;
            InteractionHub hub = InteractionHub.Instance;
            string prompt = hub?.Prompt(master);
            bool used = hub != null && hub.TryInteract(master);
            for (int i = 0; i < 20 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "port_menu"; i++) yield return 0.5f;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            Check(used && menu?.GameMenu?.StringId == "port_menu" && Menus.OpenWorldMenuView.Instance?.MenuViewContext != null,
                  $"his prompt \"{prompt}\": native's port menu over the world ({menu?.GameMenu?.StringId}; {Harbour.LastOpen})");
            if (menu?.GameMenu?.StringId != "port_menu") yield break;
            Record($"  port menu options: {string.Join(", ", menu.GameMenu.MenuOptions.Select(o => o.IdString))}");
            GameStateManager gsm = Game.Current.GameStateManager;

            // The shipyard's screen.
            // Native offers "Browse shipyard" while the player's fleet is away, "Manage fleet" (the shipyard: buy, sell,
            // upgrade) otherwise -- a player with no ships gets the latter (run 20261021_094951).
            bool browsed = Menus.NativeMenuOption.Run(menu, "inspect_fleet", out string why1) || Menus.NativeMenuOption.Run(menu, "manage_fleet", out why1);
            for (int i = 0; i < 10 && !(gsm.ActiveState?.GetType().Name ?? "").Contains("Port"); i++) yield return 0.5f;
            string screen = gsm.ActiveState?.GetType().Name;
            Check(browsed && (screen ?? "").Contains("Port"), $"the shipyard (Browse shipyard / Manage fleet): {screen} over the world ({why1})");
            if ((screen ?? "").Contains("Port")) { yield return 2f; gsm.PopState(); }
            for (int i = 0; i < 10 && !WorldRunning(); i++) yield return 0.5f;
            Check(WorldRunning() && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "port_menu", $"back at the port menu ({Campaign.Current.CurrentMenuContext?.GameMenu?.StringId})");

            // Trade at the port.
            menu = Campaign.Current.CurrentMenuContext;
            string why2 = "no menu";
            if (menu != null && Menus.NativeMenuOption.Run(menu, "trade", out why2))
            {
                for (int i = 0; i < 10 && !(gsm.ActiveState is InventoryState); i++) yield return 0.5f;
                Check(gsm.ActiveState is InventoryState, $"trade at the port: {gsm.ActiveState?.GetType().Name}");
                if (gsm.ActiveState is InventoryState) { yield return 1f; InventoryScreenHelper.CloseScreen(true); }
                for (int i = 0; i < 10 && !WorldRunning(); i++) yield return 0.5f;
            }
            else Record($"  trade at the port: not offered ({why2})");

            // Repair, if native offers it (the player's ships damaged and in this port).
            menu = Campaign.Current.CurrentMenuContext;
            if (menu != null)
            {
                bool repaired = Menus.NativeMenuOption.Run(menu, "repair_ships", out string why3);
                Record($"  repair ships: {(repaired ? "done" : "not offered -- " + why3)}");
                yield return 1f;
            }

            // Back to the town (the unseen visit), then away.
            menu = Campaign.Current.CurrentMenuContext;
            if (menu?.GameMenu?.StringId == "port_menu")
            {
                bool back = Menus.NativeMenuOption.Run(menu, "leave_option", out string why4) || Menus.NativeMenuOption.Run(menu, "leave_option_isleave", out why4);
                yield return 1f;
                // The port menu closes into the town visit; the player stands at the docks, outside the town's walls, so
                // the walk-in visit ends there cleanly unless the docks are inside them (run 20261021_094951).
                var after = Campaign.Current.CurrentMenuContext;
                Check(back && (Settlements.SettlementPresence.IsHiddenVisitMenu(after) || after == null && PlayerEncounter.Current == null),
                      $"\"Go to the town center\": the port menu closed, the visit {(after == null ? "ended at the docks (outside the walls)" : "on, its menu unseen")} ({after?.GameMenu?.StringId ?? "no menu"}; {why4})");
            }
            Vec2 centre = LivingWorld.MapToScene(town.Position.ToVec2());
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : inland;
            _world.MainAgent.TeleportToPosition(Ground(gate + outward * 450f));   // (out past the gate: land, away from the walls)
            for (int i = 0; i < 20 && Settlement.CurrentSettlement != null; i++) yield return 0.5f;
            Check(Settlement.CurrentSettlement == null && WorldRunning(), $"walked off: the visit ended ({Settlement.CurrentSettlement?.Name})");
            GoHome();
        }
    }
}
