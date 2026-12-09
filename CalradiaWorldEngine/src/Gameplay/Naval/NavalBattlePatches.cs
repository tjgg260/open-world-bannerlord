using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NavalDLC.Missions;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using CalradiaWorldEngine.Gameplay.Context;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// VC1 hooks (applied with the ship logics, NavalWorld.AddNavalLogics; each does nothing unless naval battles are on
    /// and the open world is the running state):
    /// - The naval battle openers, CampaignMission.OpenNavalBattleMission (every campaign route: the encounter menu's
    ///   attack, the army and story menus) and NavalDLC's [MissionMethod] NavalMissions.OpenNavalBattleMission (direct
    ///   callers): the battle is fought in the running world (NavalFight) and the running mission is returned, as
    ///   SiegePatches does for sieges. If it cannot be (outside NavalFightGate), the DLC's own mission opens.
    /// - The DLC's ship tutorials (NavalDLC.GauntletUI.Tutorial, IsConditionsMetForActivation): they start on
    ///   Mission.IsNavalBattle, which a fight in the world sets; not in the open world.
    /// - ShipOrder's closest-enemy-ship query (the one lambda of its constructor that returns a MissionShip): it looks
    ///   up the ship of every opposing formation with men and reads its frame unchecked; the open world's land
    ///   formations (OpenWorldBattles' shown battles, the walkers) have none. Same query, skipping those.
    /// </summary>
    internal static class NavalBattlePatches
    {
        private static bool _applied;
        [ThreadStatic] private static bool _declined;

        private static readonly string[] Tutorials =
        {
            "ShipBoardingApproachTutorial", "ShipBoardingAttemptBoardingTutorial", "ShipBoardingTroopChargeTutorial", "ShipCameraTutorial",
            "ShipCloseSailTutorial", "ShipCommandingShipsTutorial", "ShipControlTutorial", "ShipCutLooseTutorial", "ShipOarsmanTutorial",
        };

        private static bool InOpenWorld => OpenWorldCampaignContext.Current != null && Game.Current?.GameStateManager.ActiveState is MissionState;

        public static void Apply(Harmony h)
        {
            if (_applied || h == null) return;
            _applied = true;
            var done = new List<string>();
            Patch(h, AccessTools.Method(typeof(CampaignMission), nameof(CampaignMission.OpenNavalBattleMission)),
                  new HarmonyMethod(typeof(NavalBattlePatches), nameof(CampaignOpenerPrefix)), done, "CampaignMission.OpenNavalBattleMission",
                  postfix: new HarmonyMethod(typeof(NavalBattlePatches), nameof(CampaignOpenerPostfix)));
            Patch(h, AccessTools.Method(AccessTools.TypeByName("NavalDLC.Missions.NavalMissions"), "OpenNavalBattleMission"),
                  new HarmonyMethod(typeof(NavalBattlePatches), nameof(NavalOpenerPrefix)), done, "NavalMissions.OpenNavalBattleMission");
            // The port menu over the world (Harbour): "Take a walk around the port" opens the port as a location mission,
            // which would replace the world -- the player is standing in the real port, so the option is not offered.
            Patch(h, AccessTools.Method(AccessTools.TypeByName("NavalDLC.CampaignBehaviors.NavalTransitionCampaignBehavior"), "enter_port_condition"),
                  null, done, "NavalTransitionCampaignBehavior.enter_port_condition", postfix: new HarmonyMethod(typeof(NavalBattlePatches), nameof(PortWalkPostfix)));
            foreach (string name in Tutorials)
            {
                Type t = AccessTools.TypeByName("NavalDLC.GauntletUI.Tutorial." + name) ?? AccessTools.TypeByName(name);
                Patch(h, t == null ? null : AccessTools.Method(t, "IsConditionsMetForActivation"),
                      new HarmonyMethod(typeof(NavalBattlePatches), nameof(TutorialPrefix)), done, name);
            }
            foreach (MethodInfo m in ClosestEnemyQueries())
            {
                Patch(h, m, new HarmonyMethod(typeof(NavalBattlePatches), nameof(ClosestEnemyPrefix)), done, "ShipOrder closest enemy ship (" + m.Name + ")",
                      finalizer: new HarmonyMethod(typeof(NavalBattlePatches), nameof(ClosestEnemyFinalizer)));
            }
            // A man with no team leaving our world (a walker of PartyPresence fading once unseen): NavalAgentsLogic reads his team's side
            // and threw (first-chance NullReferenceException, run 20261106_180049), and the behaviours after it never heard of his removal.
            Patch(h, AccessTools.Method(typeof(NavalAgentsLogic), nameof(NavalAgentsLogic.OnAgentRemoved)),
                  new HarmonyMethod(typeof(NavalBattlePatches), nameof(TeamlessRemovedPrefix)), done, "NavalAgentsLogic.OnAgentRemoved (no team)");
            Log.Info("naval battles: patched " + string.Join(", ", done));
        }

        /// <summary>Removals NavalAgentsLogic was spared: men with no team, whom its per-team lists never held.</summary>
        public static int TeamlessRemovals { get; private set; }

        private static readonly FieldInfo TeamAgentsData = AccessTools.Field(typeof(NavalAgentsLogic), "_teamAgentsData");
        private static readonly MethodInfo TeamAgentsRemoved = AccessTools.Method(AccessTools.TypeByName("NavalDLC.Missions.MissionLogics.NavalTeamAgents"), "OnAgentRemoved");

        /// <summary>Who has no team here: a man walking on with his party after a field fight (OpenWorldBattles sets him back to no
        /// team) or a scout stood down. Native reads Team.TeamSide and throws; the throw unwound through the engine's FadeOut into
        /// PartyPresence's tick ("parties: tick failed", run 20261106_180049). Its lists hold ships' crews only (AddAgentToShip), so
        /// he is taken out of every team's -- a no-op for a walker, and no stale crewman if a crewman was ever left teamless.</summary>
        private static bool TeamlessRemovedPrefix(NavalAgentsLogic __instance, Agent affectedAgent)
        {
            if (affectedAgent?.Team != null) return true;
            TeamlessRemovals++;
            try
            {
                if (affectedAgent != null && affectedAgent.IsHuman && TeamAgentsRemoved != null && TeamAgentsData?.GetValue(__instance) is System.Collections.IEnumerable teams)
                    foreach (object t in teams) TeamAgentsRemoved.Invoke(t, new object[] { affectedAgent });
            }
            catch (Exception e) { if (TeamlessRemovals <= 3) Log.Info($"naval battles: a teamless man's removal from the crews' lists failed: {e.GetType().Name}"); }
            if (TeamlessRemovals <= 3) Log.Info($"naval battles: #{affectedAgent?.Index} {affectedAgent?.Character?.StringId} removed with no team (NavalAgentsLogic's team read skipped; {TeamlessRemovals} so far)");
            return false;
        }

        private static void Patch(Harmony h, MethodBase target, HarmonyMethod prefix, List<string> done, string what,
                                  HarmonyMethod postfix = null, HarmonyMethod finalizer = null)
        {
            if (target == null) { Log.Info($"naval battles: {what} not found; not patched"); return; }
            try
            {
                h.Patch(target, prefix: prefix, postfix: postfix, finalizer: finalizer);
                done.Add(what);
            }
            catch (Exception e)
            {
                Log.Info($"naval battles: patching {what} failed: {e.GetType().Name}: {e.Message}");
            }
        }

        // ---------------------------------------------------------------- openers

        /// <summary>True = the running world took the battle (__result is its mission); false = go on natively.</summary>
        private static bool TryInWorld(out bool swallow)
        {
            swallow = false;
            if (!BattleSettings.NavalBattles || !InOpenWorld) return false;
            NavalFight fight = NavalFight.Instance;
            if (fight == null) return false;
            try
            {
                return fight.BeginFromOpener(out swallow);
            }
            catch (Exception e)
            {
                Log.Info($"naval battles: the sea battle in the world failed to start: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                return false;
            }
        }

        private static bool CampaignOpenerPrefix(ref IMission __result)
        {
            _declined = false;
            if (TryInWorld(out bool swallow) || swallow)
            {
                __result = Mission.Current;
                return false;
            }
            _declined = true;   // the inner opener lets this call through
            return true;
        }

        private static void CampaignOpenerPostfix() => _declined = false;

        private static void PortWalkPostfix(ref bool __result)
        {
            if (__result && BattleSettings.NavalHarbour && Mission.Current?.SceneName?.StartsWith("cwe_naval") == true) __result = false;
        }

        private static bool NavalOpenerPrefix(ref Mission __result)
        {
            if (_declined) return true;
            if (TryInWorld(out bool swallow) || swallow)
            {
                __result = Mission.Current;
                return false;
            }
            return true;
        }

        // ---------------------------------------------------------------- tutorials

        private static bool TutorialPrefix(ref bool __result)
        {
            if (!InOpenWorld) return true;
            __result = false;
            return false;
        }

        // ---------------------------------------------------------------- ShipOrder's closest enemy ship

        private static IEnumerable<MethodInfo> ClosestEnemyQueries()
        {
            Type order = typeof(ShipOrder);
            var types = new List<Type> { order };
            types.AddRange(order.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public));
            foreach (Type t in types)
            {
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                {
                    if (m.ReturnType != typeof(MissionShip) || m.GetParameters().Length != 0 || !m.Name.Contains("<")) continue;
                    bool getShip = false, frame = false;
                    try
                    {
                        foreach (CodeInstruction ci in PatchProcessor.GetOriginalInstructions(m))
                        {
                            if (!(ci.operand is MethodInfo called)) continue;
                            if (called.Name == "GetShip" && called.DeclaringType == typeof(NavalShipsLogic) && called.GetParameters().Length == 3) getShip = true;
                            if (called.Name == "get_GlobalFrame") frame = true;
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Info($"naval battles: reading {t.Name}.{m.Name} failed: {e.Message}");
                    }
                    if (getShip && frame) yield return m;
                }
            }
        }

        private static readonly AccessTools.FieldRef<ShipOrder, MissionShip> OwnerShip = AccessTools.FieldRefAccess<ShipOrder, MissionShip>("_ownerShip");
        private static readonly AccessTools.FieldRef<ShipOrder, Formation> OwnerFormation = AccessTools.FieldRefAccess<ShipOrder, Formation>("_ownerFormation");
        private static readonly AccessTools.FieldRef<ShipOrder, NavalShipsLogic> ShipsLogic = AccessTools.FieldRefAccess<ShipOrder, NavalShipsLogic>("_navalShipsLogic");

        private static bool ClosestEnemyPrefix(object __instance, ref MissionShip __result)
        {
            if (!(__instance is ShipOrder order)) return true;   // (a closure: the finalizer guards it)
            __result = ClosestEnemy(order);
            return false;
        }

        private static MissionShip ClosestEnemy(ShipOrder order)
        {
            MissionShip own = OwnerShip(order);
            Formation formation = OwnerFormation(order);
            NavalShipsLogic logic = ShipsLogic(order);
            if (own == null || formation?.Team == null || logic == null || Mission.Current == null) return null;
            BattleSideEnum side = formation.Team.Side;
            var origin = own.GlobalFrame.origin;
            float best = float.MaxValue;
            MissionShip result = null;
            foreach (Team t in Mission.Current.Teams)
            {
                bool opponent = side == BattleSideEnum.Attacker && t.Side == BattleSideEnum.Defender || side == BattleSideEnum.Defender && t.Side == BattleSideEnum.Attacker;
                if (!opponent) continue;
                foreach (Formation f in t.FormationsIncludingEmpty)
                {
                    if (f.CountOfUnits <= 0) continue;
                    if (!logic.GetShip(t.TeamSide, f.FormationIndex, out MissionShip ship) || ship == null) continue;   // a land formation
                    float d = ship.GlobalFrame.origin.DistanceSquared(origin);
                    if (d < best)
                    {
                        best = d;
                        result = ship;
                    }
                }
            }
            return result;
        }

        private static Exception ClosestEnemyFinalizer(Exception __exception, ref MissionShip __result)
        {
            if (__exception is NullReferenceException)
            {
                __result = null;
                return null;
            }
            return __exception;
        }
    }
}
