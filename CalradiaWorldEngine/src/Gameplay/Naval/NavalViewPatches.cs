using System;
using System.Reflection;
using HarmonyLib;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The DLC's ship control HUD (MissionGauntletShipControlView, built with the open world's screen) focuses the
    /// ship under the crosshair while you steer: UpdateFocusedShip -> CheckFocusableShip for every ship, which compares
    /// each ship's side with Mission.PlayerEnemyTeam.Side. The DLC's own missions always have an enemy team; the open
    /// world outside a battle has none (PlayerEnemyTeam null), so with any second ship near the helm the HUD threw a
    /// NullReferenceException every frame and the game crashed (navalplay 2026-10-15). Without an enemy team the check
    /// is skipped: no ship is focused (no boarding or targeting prompt) until a battle gives the player an enemy.
    /// </summary>
    internal static class NavalViewPatches
    {
        private static bool _applied;

        public static void Apply(Harmony h)
        {
            if (_applied || h == null) return;
            _applied = true;
            ApplyCheckFocusable(h);
            ApplyPlayerShipGuard(h);
        }

        private static void ApplyCheckFocusable(Harmony h)
        {
            MethodBase target = AccessTools.Method(AccessTools.TypeByName("NavalDLC.GauntletUI.MissionViews.MissionGauntletShipControlView"), "CheckFocusableShip");
            if (target == null) { Log.Info("naval: ship control HUD's CheckFocusableShip not found; not patched"); return; }
            try
            {
                h.Patch(target, prefix: new HarmonyMethod(typeof(NavalViewPatches), nameof(CheckFocusablePrefix)));
                Log.Info("naval: ship control HUD's ship focus skipped while there is no enemy team");
            }
            catch (Exception e)
            {
                Log.Info("naval: patching CheckFocusableShip failed: " + e.Message);
            }
        }

        private static Action<NavalShipsLogic, MissionShip> _setPlayerShip;

        /// <summary>
        /// naval_player_ship_guard (BattleSettings.NavalPlayerShipGuard, default 0): a ship that is removed stops being War
        /// Sails' player ship.
        /// <list type="bullet">
        /// <item>Why: NavalShipsLogic.PlayerControlledShip is cleared only when the ship's controller changes
        /// (OnShipControllerChanged, from the ship's own tick). RemoveShipAux takes the ship's formation (so its Team is
        /// null), marks it removed and never touches PlayerControlledShip. The DLC removes a ship only after its pilot has
        /// left it; we remove the ship in the frame the hero leaves the deck (ShoreLaunch.GoAshore: a haul, or ashore at
        /// a port), so the removed ship stayed the player's ship for good. The ship control HUD copies it every tick and
        /// reads its team with no null check: NullReferenceException in MissionGauntletShipControlView.RefreshControlKeys
        /// (Team.Side), and the game crashed (play:portage on 1.5.7: runs 20261114_201811, 20261114_195159).</item>
        /// <item>How: a prefix on RemoveShipAux. When the ship going is the player's ship, PlayerControlledShip is set to
        /// null through its own (private) setter. Nothing runs per frame, and no reader of the property is patched (it is a
        /// trivial getter the JIT inlines into its 20-odd readers).</item>
        /// <item>The patch is always made; the switch is read at each removal, so a set: word works inside a run. With it
        /// at 0 the prefix does nothing.</item>
        /// </list>
        /// </summary>
        private static void ApplyPlayerShipGuard(Harmony h)
        {
            MethodBase target = AccessTools.Method(typeof(NavalShipsLogic), "RemoveShipAux");
            MethodInfo setter = AccessTools.PropertySetter(typeof(NavalShipsLogic), "PlayerControlledShip");
            if (target == null || setter == null)
            {
                Log.Info($"naval: the player-ship guard not patched (RemoveShipAux {(target != null ? "found" : "NOT found")}, PlayerControlledShip's setter {(setter != null ? "found" : "NOT found")})");
                return;
            }
            try
            {
                _setPlayerShip = (Action<NavalShipsLogic, MissionShip>)Delegate.CreateDelegate(typeof(Action<NavalShipsLogic, MissionShip>), setter);
                h.Patch(target, prefix: new HarmonyMethod(typeof(NavalViewPatches), nameof(RemoveShipPrefix)));
                Log.Info("naval: a removed ship stops being the player's ship (naval_player_ship_guard, read at each removal)");
            }
            catch (Exception e)
            {
                _setPlayerShip = null;
                Log.Info("naval: patching RemoveShipAux failed: " + e.Message);
            }
        }

        private static bool CheckFocusablePrefix(ref bool directHitFound)
        {
            Mission m = Mission.Current;
            if (m != null && m.PlayerEnemyTeam != null && m.PlayerTeam != null) return true;
            directHitFound = false;
            return false;
        }

        private static void RemoveShipPrefix(NavalShipsLogic __instance, NavalDLC.ShipAssignment __0)
        {
            if (!BattleSettings.NavalPlayerShipGuard) return;   // read at each removal: a set: word takes effect in the run
            MissionShip going = __0?.MissionShip;
            if (going == null || _setPlayerShip == null || !ReferenceEquals(__instance.PlayerControlledShip, going)) return;
            _setPlayerShip(__instance, null);
            Log.Info("naval: the player's ship is being removed: no longer War Sails' player ship (naval_player_ship_guard)");
        }
    }
}
