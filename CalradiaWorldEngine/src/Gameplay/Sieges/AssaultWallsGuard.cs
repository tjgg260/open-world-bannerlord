using System;
using System.Linq;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// siege_assault_walls_guard (default 1; 0 = as before): an attacking formation's wall-assault behaviour never aims at a side
    /// with nothing to take it in.
    /// <list type="bullet">
    /// <item>Why: native's BehaviorAssaultWalls.ResetOrderPositions (from its constructor and from OnValidBehaviorSideChanged) picks
    /// the wall segment of the highest-priority primary siege weapon on the formation's side with MaxBy, unless that side is the
    /// gate lane or has a breached wall. A side with no usable weapon left (each deactivated and not done, or none) leaves an empty
    /// list, and MaxBy throws. In the constructor it throws inside TeamAISiegeAttacker.OnUnitAddedToFormationForTheFirstTime, so
    /// the formation never gets that behaviour or the ones added after it. TacticBreachWalls then sets their weights in the team's
    /// tick, throws MBException "Behavior weight could not be set", and the game ended. Run 20261116_161537's successor, ladcamp7
    /// 20261116_191412: the first assault was repulsed, the second assault's reinforcement made a fresh formation, CRASHED.</item>
    /// <item>How: a prefix on ResetOrderPositions. When native would find nothing (not the gate lane, no breach, no usable weapon
    /// on the side), the behaviour's side is set to the outer gate's lane, so it marches on the gate as a gate-lane formation does.
    /// No outer gate: left as it was. Counted; the first five logged. The tactic may move the formation to another lane later, and
    /// the same check runs again then.</item>
    /// <item>The patch is always made; the switch is read at each call.</item>
    /// </list>
    /// </summary>
    public static class AssaultWallsGuard
    {
        public static int Redirected;

        private static readonly AccessTools.FieldRef<BehaviorComponent, FormationAI.BehaviorSide> SideRef =
            AccessTools.FieldRefAccess<BehaviorComponent, FormationAI.BehaviorSide>("_behaviorSide");
        private static readonly AccessTools.FieldRef<BehaviorAssaultWalls, TeamAISiegeComponent> TeamRef =
            AccessTools.FieldRefAccess<BehaviorAssaultWalls, TeamAISiegeComponent>("_teamAISiegeComponent");

        private static bool _tried;

        /// <summary>OpenWorldBattles' mission start, once a session -- NOT GameplayHost.ApplyPatches: patched at the mod's load, Harmony's
        /// compile of ResetOrderPositions ran native MovementOrder's type initializer before the engine was up; it threw, and every
        /// later use of MovementOrder failed (run 20261116_220914: OpenWorldBattles and OpenWorldPlayer stopped, the player missing).</summary>
        public static void Apply()
        {
            if (_tried) return;
            _tried = true;
            try
            {
                var m = AccessTools.Method(typeof(BehaviorAssaultWalls), "ResetOrderPositions");
                if (m == null) { Log.Info("siege: BehaviorAssaultWalls.ResetOrderPositions not found; the assault-walls guard not patched"); return; }
                new Harmony("calradiaworldengine.assaultwallsguard").Patch(m, prefix: new HarmonyMethod(typeof(AssaultWallsGuard), nameof(ResetPrefix)) { priority = Priority.First });
                Log.Info("siege: an assault-walls behaviour on a side with nothing to take it in aims at the gate lane (siege_assault_walls_guard, read at each call)");
            }
            catch (Exception e) { Log.Info($"siege: patching the assault-walls guard failed: {e.GetType().Name}: {e.Message}"); }
        }

        private static void ResetPrefix(BehaviorAssaultWalls __instance)
        {
            if (!BattleSettings.SiegeAssaultWallsGuard) return;
            try
            {
                TeamAISiegeComponent team = TeamRef(__instance);
                CastleGate gate = team?.OuterGate;
                if (gate == null) return;
                ref FormationAI.BehaviorSide side = ref SideRef(__instance);
                FormationAI.BehaviorSide s = side;
                if (gate.DefenseSide == s) return;
                if (TeamAISiegeComponent.SiegeLanes != null && TeamAISiegeComponent.SiegeLanes.Where(l => l.LaneSide == s).SelectMany(l => l.DefensePoints)
                        .Any(dp => dp is WallSegment w && w.IsBreachedWall)) return;
                if (team.PrimarySiegeWeapons.Any(w => Usable(w, s))) return;
                side = gate.DefenseSide;
                Redirected++;
                if (Redirected <= 5) Log.Info($"siege: an assault-walls behaviour on side {s} had no usable siege weapon, breach or gate there -- aimed at the gate lane ({side}) (siege_assault_walls_guard, #{Redirected})");
            }
            catch (Exception e)
            {
                if (Redirected == 0) Log.Info($"siege: the assault-walls guard failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Native's own filter (ResetOrderPositions): on the side, a siege weapon, and not deactivated-before-done.</summary>
        private static bool Usable(IPrimarySiegeWeapon w, FormationAI.BehaviorSide side) =>
            w != null && w.WeaponSide == side && w is SiegeWeapon sw && !(sw.IsDeactivated && !sw.IsDestroyed && !w.HasCompletedAction());

        public static string Report() => $"assault-walls guard (siege_assault_walls_guard={(BattleSettings.SiegeAssaultWallsGuard ? 1 : 0)}): {Redirected} behaviours aimed at the gate lane";
    }
}
