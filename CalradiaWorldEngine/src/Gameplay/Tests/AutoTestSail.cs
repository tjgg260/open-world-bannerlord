using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"livingnew &lt;port town&gt; 1 play:sail_embark realpace" (and sail_cross, sail_fight, sail_saveload, sail_raft), on a module
        /// copy with sail_gate.txt for the run: the player's whole way to sea, hard lines only, nothing forced
        /// (Gameplay/Naval/SailTest). Each goes on from where the word before left the party. With the gate shut: one
        /// FAIL that says how to open it, and no War Sails type is touched.</summary>
        private IEnumerable<float> SailWord(string word)
        {
            if (!Naval.NavalWorld.Enabled)
            {
                Fail($"  FAIL the gate is shut ({Naval.NavalWorld.GateHow}): run on a module copy with -RunFiles \"{Naval.NavalWorld.TestGateFile}=1\" -Naval");
                yield break;
            }
            foreach (float w in SailSteps(word)) yield return w;
        }

        /// <summary>An older naval word asked for with the gate shut: one line that says how to open it, not an exception part-way.</summary>
        private bool GateOpen(string word)
        {
            if (Naval.NavalWorld.Enabled) return true;
            Fail($"  FAIL {word}: the gate is shut ({Naval.NavalWorld.GateHow}): run on a module copy with -RunFiles \"{Naval.NavalWorld.TestGateFile}=1\" -Naval");
            return false;
        }

        /// <summary>"livingnew &lt;port town&gt; 1 play:sail_shut realpace set:naval_world=0": the gate SHUT, as a player's game is with the
        /// off line naval_world=0 (ships ship on since 11-15; without the set: word the first check fails and says so). The shipyard's Buy button
        /// disabled, saying why, no gold gone. A party that owns a ship docked at the port (set-up): the port's menu shows Set sail
        /// disabled, saying why; it cannot be run, nor taken by the leave key; the party stays ashore. A ferry village's "Take a ferry"
        /// the same, no fare, no ferry state. No sea work on offer anywhere.</summary>
        private IEnumerable<float> SailShut()
        {
            Check(!Naval.NavalWorld.Enabled, $"the gate is shut ({Naval.NavalWorld.GateHow}){(BattleSettings.NavalWorldOn ? ": add set:naval_world=0, the players' off line, to the mode line" : "")}");
            Check(Naval.NavalFlags.SailingShut, "NavalFlags.SailingShut (naval_gate_off_guard on, the gate shut)");
            if (Naval.NavalWorld.Enabled) yield break;
            Naval.Harbour h = Naval.Harbour.Instance;
            Check(h != null, "the harbour in the world");
            if (h == null) yield break;
            MobileParty mp = MobileParty.MainParty;
            Vec2 here = _world.MainAgent.Position.AsVec2;
            Settlement town = Settlement.All.Where(s => s.IsTown && s.HasPort && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(mp.MapFaction) && s.Town.AvailableShips.Count > 0)
                .OrderBy(s => (Naval.PortQuays.Quay(s) - here).LengthSquared).FirstOrDefault();
            if (town == null) { Fail("  FAIL no friendly port town with a ship in its yard"); yield break; }
            if (Hero.MainHero.Gold < 60000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 60000 - Hero.MainHero.Gold);
            Vec2 quay = Naval.PortQuays.Quay(town), gate = LivingWorld.MapToScene(town.GatePosition.ToVec2());
            Vec2 inland = (gate - quay).LengthSquared > 1f ? (gate - quay).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(quay + inland * 60f));
            Party.PartyPresence.TestIgnoreView = true;
            Agent master = null;
            try { for (int i = 0; i < 90 && master == null; i++) { yield return 0.5f; master = h.MasterOf(town); } }
            finally { Party.PartyPresence.TestIgnoreView = false; }
            Check(master != null, $"{town.Name}'s harbourmaster on the quay");
            if (master == null) yield break;
            Vec2 fwd = master.LookDirection.AsVec2.LengthSquared > 0.01f ? master.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            Vec2 xy = master.Position.AsVec2 + fwd * 1.5f;
            _world.MainAgent.TeleportToPosition(new Vec3(xy.x, xy.y, master.Position.z + 0.1f));
            yield return 1f;
            bool used = InteractionHub.Instance != null && InteractionHub.Instance.TryInteract(master);
            for (int i = 0; i < 20 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "port_menu"; i++) yield return 0.5f;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            Check(used && menu?.GameMenu?.StringId == "port_menu", $"native's port menu over the world ({menu?.GameMenu?.StringId})");
            if (menu?.GameMenu?.StringId != "port_menu") yield break;
            yield return 1f;

            // Buying: the yard to look at, its Buy button disabled, saying why.
            GameStateManager gsm = Game.Current.GameStateManager;
            Ship yard = town.Town.AvailableShips.First();
            int gold = Hero.MainHero.Gold;
            bool opened = Menus.NativeMenuOption.Run(menu, "manage_fleet", out string manage);
            for (int i = 0; i < 16 && (!(gsm.ActiveState is PortState) || Naval.SailTest.PortDriver.Vm() == null); i++) yield return 0.5f;
            object vm = Naval.SailTest.PortDriver.Vm();
            Check(opened && vm != null, $"the shipyard's screen still opens ({gsm.ActiveState?.GetType().Name}; {manage})");
            if (vm == null) yield break;
            yield return 2f;
            Check(Naval.SailTest.PortDriver.Select(vm, yard), $"{yard.Name} selected on the screen");
            yield return 0.5f;
            string buy = Naval.SailTest.PortDriver.BuyTooltip(vm, yard);
            Check(!Naval.SailTest.PortDriver.BuyEnabled(vm) && buy.Contains("not ready"), $"its Buy button disabled, saying why: \"{buy}\"");
            Naval.SailTest.PortDriver.Call(vm, "ExecuteCancelWithoutInquiry");
            for (int i = 0; i < 20 && !WorldRunning(); i++) yield return 0.5f;
            menu = Campaign.Current.CurrentMenuContext;
            Check(WorldRunning() && menu?.GameMenu?.StringId == "port_menu", $"back at the port menu ({menu?.GameMenu?.StringId})");
            Check(mp.Ships.Count == 0 && Hero.MainHero.Gold == gold, $"nothing bought: {mp.Ships.Count} ships, gold {Hero.MainHero.Gold} (was {gold})");
            if (menu?.GameMenu?.StringId != "port_menu") yield break;

            // Set-up: a ship of the party's, docked here (an old save's: Buy is shut).
            ChangeShipOwnerAction.ApplyByProduction(PartyBase.MainParty, yard);
            mp.Anchor.Settlement = town;
            Record($"  set-up: {yard.Name} docked at {town.Name}");
            Campaign.Current.GameMenuManager.RefreshMenuOptions(menu);
            yield return 1f;
            Check(Menus.NativeMenuOption.IndexOf(menu, "sail_option") >= 0, "Set sail still in the menu");
            bool can = Menus.NativeMenuOption.Available(menu, "sail_option", out string why);
            Check(!can && why != null && why.Contains("not ready"), $"Set sail disabled, saying why: \"{why}\"");
            Check(!Menus.NativeMenuOption.Run(menu, "sail_option", out _), "Set sail cannot be run");
            int leave = menu.GameMenu.GetLeaveMenuOptionIndex(Game.Current, menu);
            string leaveId = leave >= 0 ? Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, leave)?.IdString : "none";
            Check(leaveId != "sail_option", $"the leave key does not take it (leave option: {leaveId})");
            yield return 3f;
            Check(!mp.IsCurrentlyAtSea && mp.Anchor.IsAtSettlement(town), $"the party ashore, the fleet still docked (at sea {mp.IsCurrentlyAtSea})");
            Check(Menus.NativeMenuOption.Run(menu, "leave_option", out string back), $"Go to the town center still works ({back})");
            yield return 1f;

            // The ferry: the visit to a ferry village (native's own, the menu unseen) and its option, at once, before the walk-off ends the visit.
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            if (presence?.Inside != null) presence.Leave();
            GoHome();
            for (int i = 0; i < 12 && (PlayerEncounter.Current != null || Settlement.CurrentSettlement != null); i++) yield return 0.5f;
            Settlement village = Settlement.All.Where(s => s.IsVillage && s.FerryTarget != null && !s.IsUnderRaid && !s.IsRaided && !s.MapFaction.IsAtWarWith(mp.MapFaction))
                .OrderBy(s => (s.Position.ToVec2() - mp.Position.ToVec2()).LengthSquared).FirstOrDefault();
            Check(village != null, $"a friendly village with a ferry: {village?.Name}");
            if (village != null && presence != null)
            {
                gold = Hero.MainHero.Gold;
                bool inside = presence.Enter(village);
                MenuContext vm2 = Campaign.Current.CurrentMenuContext;
                Check(inside && Menus.NativeMenuOption.IndexOf(vm2, "ferry_target") >= 0, $"Take a ferry still in {village.Name}'s menu ({vm2?.GameMenu?.StringId})");
                bool ferry = Menus.NativeMenuOption.Available(vm2, "ferry_target", out string noFerry);
                Check(!ferry && noFerry != null && noFerry.Contains("not ready"), $"Take a ferry disabled, saying why: \"{noFerry}\"");
                Check(!Menus.NativeMenuOption.Run(vm2, "ferry_target", out _) && !mp.IsInFerryState && !mp.IsCurrentlyAtSea && Hero.MainHero.Gold == gold, $"it cannot be run: no ferry state, ashore, no fare (gold {Hero.MainHero.Gold}, was {gold})");
                if (inside) presence.Leave();
                yield return 2f;
            }
            // Sea work: none of ours among the issues the new campaign dealt out at its start.
            var sea = Campaign.Current.IssueManager.Issues.Values.Where(i => i.GetType().Namespace == typeof(Naval.Harbour).Namespace).ToList();
            Check(sea.Count == 0, $"no sea work on offer: {sea.Count} of {Campaign.Current.IssueManager.Issues.Count} issues ({string.Join(", ", sea.Take(3).Select(i => i.GetType().Name))})");
            GoHome();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private IEnumerable<float> SailSteps(string word)
        {
            var hooks = new Naval.SailTest.Hooks
            {
                World = () => _world,
                SetWorld = m => _world = m,
                Check = Check,
                Record = Record,
                Ground = Ground,
                Drive = DriveEncounter,
                Running = WorldRunning,
                Shot = SaveLoadShot,
            };
            switch (word)
            {
                case "sail_embark": return Naval.SailTest.Embark(hooks);
                case "sail_cross": return Naval.SailTest.Cross(hooks);
                case "sail_fight": return Naval.SailTest.Fight(hooks);
                case "sail_saveload": return Naval.SailTest.SaveLoad(hooks);
                case "sail_discard": return Naval.SailTest.Discard(hooks);
                default: return Naval.SailTest.Raft(hooks);
            }
        }
    }
}
