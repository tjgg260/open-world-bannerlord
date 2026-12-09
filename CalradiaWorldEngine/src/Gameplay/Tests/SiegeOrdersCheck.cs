using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.InputSystem;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// Orders in a siege (playtest 2026-10-21: "I can't command them"), run by siegecampaign once the assault is up:
    /// the player's role on their team, then the order key (F1, the real binding, through SimInput) must bring up the
    /// order menu with formations selected, and the first order of the first set must change their orders.
    /// </summary>
    internal static class SiegeOrdersCheck
    {
        public static IEnumerable<float> Run(Mission mission, Action<string> record, Action<bool, string> check)
        {
            yield return 3f;   // (the first men in their formations)
            Team t = mission.PlayerTeam;
            Agent me = mission.MainAgent;
            if (t == null || me == null) { check(false, "siege orders: no player team or agent"); yield break; }
            int owned = t.FormationsIncludingEmpty.Count(f => f.PlayerOwner == me && f.CountOfUnits > 0);
            check(t.IsPlayerGeneral || t.IsPlayerSergeant,
                $"siege orders: the player's team {t.TeamIndex} ({t.Side}) has the player as general {t.IsPlayerGeneral} / sergeant {t.IsPlayerSergeant}; " +
                $"{owned} formations with men owned by the player, order controller owner is the player {t.PlayerOrderController.Owner == me}");

            MissionBehavior ui = mission.MissionBehaviors.FirstOrDefault(b => b.GetType().Name == "MissionGauntletSingleplayerOrderUIHandler");
            object vm = ui == null ? null : AccessTools.Field(ui.GetType(), "_dataSource")?.GetValue(ui);
            if (vm == null) { check(false, "siege orders: no order view in the mission"); yield break; }
            SimInput sim = SimInput.Install();
            if (sim == null) { check(false, "siege orders: simulated input not installed"); yield break; }
            sim.Gamepad = false; sim.KeyboardMouse = true;
            InputKey f1 = HotKeyManager.GetCategory("MissionOrderHotkeyCategory")?.GetGameKey(69)?.KeyboardKey?.InputKey ?? InputKey.F1;
            string Orders() => string.Join(", ", t.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0)
                .Select(f => $"{f.FormationIndex} {f.GetReadonlyMovementOrderReference().OrderEnum}/{f.ArrangementOrder.OrderEnum}"));
            string before = Orders();

            sim.Press(f1, 2);
            yield return 0.6f;
            bool shown = (bool)(AccessTools.Property(vm.GetType(), "IsToggleOrderShown")?.GetValue(vm) ?? false);
            int selected = t.PlayerOrderController.SelectedFormations.Count;
            check(shown && selected > 0, $"siege orders: {f1} brings up the order menu {(shown ? "up" : "NOT up")}, {selected} formations selected");
            sim.Press(f1, 2);   // the first set
            yield return 0.6f;
            sim.Press(f1, 2);   // its first order
            yield return 1.5f;
            string after = Orders();
            check(after != before, $"siege orders: {f1} three times gives an order -- {before} -> {after}");
            if ((bool)(AccessTools.Property(vm.GetType(), "IsToggleOrderShown")?.GetValue(vm) ?? false))
                AccessTools.Method(vm.GetType(), "TryCloseToggleOrder")?.Invoke(vm, new object[] { false });
            sim.ReleaseAll();
            yield return 0.3f;
            SimInput.Uninstall();
            // Back to what the siege AI was doing: the player's formations under the team's AI again as before the check.
            record("  siege orders: checked; the player's formations keep the order given (the assault test watches on)");
        }
    }
}
