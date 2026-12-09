using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// The campaign's siege missions held in the open world instead of a separate mission over it (the pattern of
    /// GameplayPatches' OpenConversationMission prefix: run in place, <c>__result = Mission.Current; return false</c>):
    ///   CampaignMission.OpenSiegeMissionWithDeployment   the walls assault -> <see cref="CampaignAssault"/>
    ///   CampaignMission.OpenSiegeLordsHallFightMission   the lord's hall   -> <see cref="LordsHallFight"/>
    /// both also on SandBox's CampaignMissionManager (the interface call behind them, in case the small static
    /// wrapper is inlined into its caller); and MenuContext.OpenTroopSelection for the hall fight, whose selection
    /// screen belongs to the map screen under the world: the native preselection is taken.
    /// Every prefix lets the call through when the open world is not up, or cannot hold this fight in place.
    /// </summary>
    internal static class SiegePatches
    {
        public static void Apply(Harmony h)
        {
            Patch(h, typeof(CampaignMission).GetMethod("OpenSiegeMissionWithDeployment", BindingFlags.Static | BindingFlags.Public), nameof(SiegeMissionPrefix));
            Patch(h, typeof(CampaignMission).GetMethod("OpenSiegeLordsHallFightMission", BindingFlags.Static | BindingFlags.Public), nameof(LordsHallPrefix));
            // SandBox's implementations of the (nested) interface: found through the interface map, not by name.
            InterfaceMapping map = typeof(SandBox.CampaignMissionManager).GetInterfaceMap(typeof(CampaignMission.ICampaignMissionManager));
            MethodInfo Impl(string name) => map.TargetMethods[Array.FindIndex(map.InterfaceMethods, m => m.Name == name)];
            Patch(h, Impl("OpenSiegeMissionWithDeployment"), nameof(SiegeMissionPrefix));
            Patch(h, Impl("OpenSiegeLordsHallFightMission"), nameof(LordsHallPrefix));
            Patch(h, AccessTools.Method(typeof(MenuContext), "OpenTroopSelection"), nameof(TroopSelectionPrefix));
            // The ladder queues look at every agent of their side near the ladder; an open-world walker of that side (a
            // party shown at its real size) has no HumanAIComponent, and Agent.InteractingWithAnyGameObject dereferences it:
            // NullReferenceException on the parallel tick, the game down (sieges round 2, run 1).
            Patch(h, AccessTools.Method(typeof(LadderQueueManager), "ConditionsAreMet"), nameof(LadderConditionsPrefix));
            // Earlier ladders (LadderFaceGate.LaddersDue): native's "ladders ready" forced once the assault's wait is over.
            Patch(h, AccessTools.Method(typeof(TeamAISiegeComponent), "SetAreLaddersReady"), nameof(LaddersReadyPrefix));
            // Diagnostics: the blows a destructible receives (why the inner gate took none, round 3 run 8).
            Patch(h, AccessTools.Method(typeof(DestructableComponent), "OnHit"), nameof(DestructibleHitPrefix));
            // Diagnostics: native face-id merges / separations (WallSegment's breach state merges the inside ground into
            // id 1 -- a lead for the false "walls taken"), with a census of id-1 faces around the settlement.
            PatchBoth(h, AccessTools.Method(typeof(Scene), nameof(Scene.MergeFacesWithId)), nameof(FaceIdsPrefix), nameof(FaceIdsPostfix));
            PatchBoth(h, AccessTools.Method(typeof(Scene), nameof(Scene.SeparateFacesWithId)), nameof(FaceIdsPrefix), nameof(FaceIdsPostfix));
            PatchBoth(h, AccessTools.Method(typeof(Scene), nameof(Scene.SwapFaceConnectionsWithID)), nameof(FaceIdsPrefix), nameof(FaceIdsPostfix));
            // "Inside the castle" at the agent's own height (SiegeAssault.IsInside): men under the navmesh at the wall foot
            // resolve to the wall walk above them.
            Patch(h, AccessTools.Method(typeof(Formation), nameof(Formation.CountUnitsOnNavMeshIDMod10)), nameof(InsideCountPrefix));
            Patch(h, AccessTools.Method(typeof(SiegeQuerySystem), "LocateAttackers"), nameof(LocateAttackersPrefix));
            // A lane that lost its query system crashed the game in IsUnderAttack (round 3, town_EN1, 184 s in).
            Patch(h, AccessTools.Method(typeof(SiegeLane), nameof(SiegeLane.IsUnderAttack)), nameof(LaneQueryPrefix));
            // The hang after a capture (round 3, town_EN1): a managed recursion right after the captured lords' talks,
            // the encounter open and no menu. Guards on the encounter / menu entry points name it (a managed stack trace at
            // depth 16, once) and break it at depth 32.
            Guard(h, AccessTools.Method(typeof(PlayerEncounter), nameof(PlayerEncounter.Update)));
            Guard(h, AccessTools.Method(typeof(GameMenu), nameof(GameMenu.ActivateGameMenu), new[] { typeof(string) }));
            Guard(h, AccessTools.Method(typeof(GameMenu), nameof(GameMenu.SwitchToMenu), new[] { typeof(string) }));
            Guard(h, AccessTools.Method(typeof(MenuContext), nameof(MenuContext.Refresh)));
            Guard(h, AccessTools.Method("TaleWorlds.CampaignSystem.Conversation.CampaignMapConversation:OpenConversation"));
            // The rest of the way from the captured lords' talks to the town's fate (PlayerEncounter.DoEnd -> Finish ->
            // ExitToLast -> SiegeAssaultEventComponent.TryHandlePlayerEncounterEnd -> EncounterManager.StartSettlementEncounter
            // -> PlayerEncounter.Init -> EnterSettlement / ActivateGameMenu -> SwitchToMenu("menu_settlement_taken")):
            // every step our world can re-enter (settlement events, menu mode, the visit logic) guarded too.
            Guard(h, AccessTools.Method(typeof(PlayerEncounter), nameof(PlayerEncounter.Finish)));
            Guard(h, AccessTools.Method(typeof(PlayerEncounter), "Init", new[] { typeof(PartyBase), typeof(PartyBase), typeof(TaleWorlds.CampaignSystem.Settlements.Settlement) }));
            Guard(h, AccessTools.Method(typeof(EncounterManager), nameof(EncounterManager.StartSettlementEncounter)));
            Guard(h, AccessTools.Method(typeof(TaleWorlds.CampaignSystem.Actions.EnterSettlementAction), "ApplyForParty"));
            Guard(h, AccessTools.Method(typeof(TaleWorlds.CampaignSystem.Actions.LeaveSettlementAction), "ApplyForParty"));
            Guard(h, AccessTools.Method(typeof(MapState), nameof(MapState.EnterMenuMode)));
            Guard(h, AccessTools.Method(typeof(MapState), nameof(MapState.ExitMenuMode)));
            // A menu switch with no menu open: native only asserts (GameMenu.SwitchToMenu), and the town's fate
            // ("menu_settlement_taken", switched to right after PlayerEncounter.Finish closed the encounter menu) was
            // lost -- "after the talk -- menu none, encounter open" (round 3). In the open world it opens the menu instead.
            Patch(h, AccessTools.Method(typeof(GameMenu), nameof(GameMenu.SwitchToMenu), new[] { typeof(string) }), nameof(SwitchWithNoMenuPrefix));
            // The player's interaction focus on a machine whose standing points are not set up (round 3, town_V1:
            // NullReferenceException in UsableMachine.GetValidVacantReachableStandingPointForAgent from
            // MissionMainAgentInteractionComponent.FocusTick, the game down 4 min into the assault): no usable point, logged.
            try
            {
                MethodBase vacant = AccessTools.Method(typeof(UsableMachine), nameof(UsableMachine.GetValidVacantReachableStandingPointForAgent));
                if (vacant == null) throw new MissingMethodException("GetValidVacantReachableStandingPointForAgent");
                h.Patch(vacant, finalizer: new HarmonyMethod(typeof(SiegePatches).GetMethod(nameof(VacantPointFinalizer), BindingFlags.Static | BindingFlags.NonPublic)));
                Log.Info("sieges: patched UsableMachine.GetValidVacantReachableStandingPointForAgent (a throw = no usable point)");
            }
            catch (Exception e)
            {
                Log.Info($"sieges: FAILED to patch GetValidVacantReachableStandingPointForAgent: {e.GetType().Name}: {e.Message}");
            }
            Guard(h, AccessTools.Method("TaleWorlds.CampaignSystem.Conversation.ConversationManager:OpenMapConversation"));
            Guard(h, AccessTools.Method(typeof(PlayerEncounter), "DoCaptureHeroes"));
            Patch(h, AccessTools.Method(typeof(SiegeLane), nameof(SiegeLane.IsDefended)), nameof(LaneQueryPrefix));
            Patch(h, AccessTools.Method(typeof(SiegeLane), "IsPowerBehindLane"), nameof(LaneQueryPrefix));   // town_EN1's second assault
            // A removed machine's slot costed by the detachment tick (round 3, town_V1, the second assault): skipped, counted.
            Patch(h, AccessTools.Method(typeof(UsableMachine), "TaleWorlds.MountAndBlade.IDetachment.GetExactCostOfAgentAtSlot"), nameof(SlotCostPrefix));
            // Who may take a machine's slot: native refuses an attacker whose cached face reads "inside" (id % 10 == 1) --
            // and the cached face lies at the wall foot (FaceIdAt). Round 3, town_V1: "cached id 1 only (stale)" rose to
            // 293 attackers as they reached the walls, every ladder OnLand all assault with 0/4 standing points used, the
            // ram arrived with no one to swing it. The face id in these checks is now looked up at the agent's position.
            foreach (MethodBase m in new MethodBase[]
            {
                AccessTools.Method(typeof(UsableMachine), "IsAgentOnInconvenientNavmesh"),
                // (Not CastleGate: its check lets only men "inside" work a gate, and the town_EN1 capture came through
                // gates opened by attackers whose stale cached face read inside -- with the true face no one opened them,
                // the walls never fell in 1500 s (run 221631). Native's own way, climbers opening the gate from within,
                // waits on the ladders' throughput.)
                AccessTools.Method(typeof(SiegeTower), "IsAgentOnInconvenientNavmesh"),
                AccessTools.Method(typeof(StrategicArea), "IsAgentOnInconvenientNavmesh"),
            })
            {
                try
                {
                    if (m == null) throw new MissingMethodException("IsAgentOnInconvenientNavmesh");
                    h.Patch(m, transpiler: new HarmonyMethod(typeof(SiegePatches).GetMethod(nameof(FaceIdTranspiler), BindingFlags.Static | BindingFlags.NonPublic)));
                    Log.Info($"sieges: {m.DeclaringType?.Name}.{m.Name} reads the face at the agent ({_faceIdCalls} cached-face calls replaced)");
                }
                catch (Exception e)
                {
                    Log.Info($"sieges: FAILED to patch {m?.DeclaringType?.Name}.{m?.Name}: {e.GetType().Name}: {e.Message}");
                }
            }
        }

        private static readonly MethodInfo CachedFaceId = AccessTools.Method(typeof(Agent), nameof(Agent.GetCurrentNavigationFaceId));
        private static int _faceIdCalls;

        private static IEnumerable<CodeInstruction> FaceIdTranspiler(IEnumerable<CodeInstruction> code)
        {
            MethodInfo mine = AccessTools.Method(typeof(SiegePatches), nameof(FaceIdFor));
            _faceIdCalls = 0;
            foreach (CodeInstruction ci in code)
            {
                if (ci.Calls(CachedFaceId))
                {
                    _faceIdCalls++;
                    yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call, mine) { labels = ci.labels, blocks = ci.blocks };
                }
                else yield return ci;
            }
        }

        private static readonly Dictionary<Agent, (float At, int Id)> FaceIds = new Dictionary<Agent, (float, int)>();
        private static SiegeAssault _faceIdsFor;
        internal static readonly bool WorldStateFaceIds = WorldStatics.Register("SiegePatches.FaceIds", FaceIds);
        internal static readonly bool WorldStateFaceIdsFor = WorldStatics.Register("SiegePatches._faceIdsFor", () => _faceIdsFor = null, () => _faceIdsFor != null ? 1 : 0);

        /// <summary>The face group under the agent during an assault (SiegeAssault.FaceIdAt), looked up at most every
        /// 0.5 s an agent (the detachment tick asks for every candidate at every slot); the cached one otherwise.</summary>
        public static int FaceIdFor(Agent agent)
        {
            SiegeAssault a = SiegeAssault.Current;
            if (a == null || agent == null) return agent.GetCurrentNavigationFaceId();
            if (_faceIdsFor != a)
            {
                FaceIds.Clear();
                _faceIdsFor = a;
            }
            float now = Mission.Current.CurrentTime;
            if (FaceIds.TryGetValue(agent, out var c) && now - c.At < 0.5f) return c.Id;
            int id = SiegeAssault.FaceIdAt(agent);
            FaceIds[agent] = (now, id);
            return id;
        }

        /// <summary>Slots of removed machines the detachment tick asked about (0 while the assaults clean up after
        /// themselves; the second-assault check reads it).</summary>
        public static int StaleSlotCosts { get; private set; }

        private static bool SlotCostPrefix(UsableMachine __instance, int slotIndex, ref float __result)
        {
            StandingPoint sp = __instance.StandingPoints != null && slotIndex >= 0 && slotIndex < __instance.StandingPoints.Count ? __instance.StandingPoints[slotIndex] : null;
            if (sp != null && sp.GameEntity != null && sp.Scene != null) return true;
            __result = float.MaxValue;
            if (StaleSlotCosts++ == 0)
                Log.Info($"sieges: a removed {__instance.GetType().Name}'s slot {slotIndex} was costed (a stale detachment) -- skipped: {new System.Diagnostics.StackTrace(1, false)}");
            return false;
        }

        private static void PatchBoth(Harmony h, MethodBase target, string prefix, string postfix)
        {
            try
            {
                if (target == null) throw new MissingMethodException(prefix);
                h.Patch(target, prefix: new HarmonyMethod(typeof(SiegePatches).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic)),
                        postfix: new HarmonyMethod(typeof(SiegePatches).GetMethod(postfix, BindingFlags.Static | BindingFlags.NonPublic)));
                Log.Info($"sieges: patched {target.DeclaringType?.Name}.{target.Name} (diagnostics)");
            }
            catch (Exception e)
            {
                Log.Info($"sieges: FAILED to patch {target?.DeclaringType?.Name}.{target?.Name ?? prefix}: {e.GetType().Name}: {e.Message}");
            }
        }

        [ThreadStatic] private static int _depth;
        private static bool _depthLogged;

        private static void Guard(Harmony h, MethodBase target)
        {
            try
            {
                if (target == null) throw new MissingMethodException("guard target");
                h.Patch(target, prefix: new HarmonyMethod(typeof(SiegePatches).GetMethod(nameof(DepthPrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                        finalizer: new HarmonyMethod(typeof(SiegePatches).GetMethod(nameof(DepthFinalizer), BindingFlags.Static | BindingFlags.NonPublic)));
                Log.Info($"sieges: re-entry guard on {target.DeclaringType?.Name}.{target.Name}");
            }
            catch (Exception e)
            {
                Log.Info($"sieges: FAILED to guard {target?.DeclaringType?.Name}.{target?.Name}: {e.GetType().Name}: {e.Message}");
            }
        }

        private static bool DepthPrefix(MethodBase __originalMethod, out bool __state)
        {
            __state = false;
            if (_depth >= 32) return false;   // the recursion broken: the call is skipped
            _depth++;
            __state = true;
            if (_depth == 16 && !_depthLogged)
            {
                _depthLogged = true;
                Log.Info($"sieges: {__originalMethod.DeclaringType?.Name}.{__originalMethod.Name} re-entered 16 deep -- managed stack:\n{new System.Diagnostics.StackTrace(1, false)}");
            }
            return true;
        }

        private static Exception DepthFinalizer(bool __state, Exception __exception)
        {
            if (__state) _depth--;
            return __exception;
        }

        private static void Patch(Harmony h, MethodBase target, string prefix)
        {
            try
            {
                if (target == null) throw new MissingMethodException(prefix);
                h.Patch(target, prefix: new HarmonyMethod(typeof(SiegePatches).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic)));
                Log.Info($"sieges: patched {target.DeclaringType?.Name}.{target.Name}");
            }
            catch (Exception e)
            {
                Log.Info($"sieges: FAILED to patch {target?.DeclaringType?.Name}.{target?.Name ?? prefix}: {e.GetType().Name}: {e.Message}");
            }
        }

        public static int VacantPointThrows { get; private set; }

        private static Exception VacantPointFinalizer(Exception __exception, UsableMachine __instance, ref WeakGameEntity __result)
        {
            if (__exception == null) return null;
            __result = WeakGameEntity.Invalid;
            if (VacantPointThrows++ < 3)
            {
                string where = "?";
                try { where = __instance?.GameEntity == null ? "no entity" : $"{__instance.GameEntity.Name} at {__instance.GameEntity.GlobalPosition}"; } catch (Exception) { }
                string points = "?";
                try { points = __instance?.StandingPoints == null ? "null" : $"{__instance.StandingPoints.Count} ({__instance.StandingPoints.Count(sp => sp == null)} null)"; } catch (Exception) { }
                Log.Info($"sieges: a vacant standing point of {__instance?.GetType().Name} ({where}, disabled {__instance?.IsDisabled}, standing points {points}) threw " +
                         $"{__exception.GetType().Name} -- none offered: {__exception.StackTrace}");
            }
            return null;
        }

        private static bool _keyPositionPatched;

        /// <summary>A defender formation's castle-key behaviour throwing in ResetOrderPositions (town_EN1's second assault, run
        /// 20261020_022458: NullReferenceException from its constructor, through AddTeamAI -> ManageFormationCounts ->
        /// TransferUnits, the assault "over (an error) after 0 s"): the behaviour stays with stop orders, what was null logged.
        /// Applied at the first assault, not at module load: compiling the patched method ran MovementOrder's static
        /// constructor before the game was up, which threw, and every MovementOrder use after failed (run 20261020_222849:
        /// TypeInitializationException in Team.Initialize, the open world never started).</summary>
        public static void PatchLate()
        {
            Harmony h = SiegeScope.Harmony;
            if (_keyPositionPatched || h == null) return;
            _keyPositionPatched = true;
            try
            {
                MethodBase reset = AccessTools.Method(typeof(BehaviorDefendCastleKeyPosition), "ResetOrderPositions");
                if (reset == null) throw new MissingMethodException("BehaviorDefendCastleKeyPosition.ResetOrderPositions");
                h.Patch(reset, finalizer: new HarmonyMethod(typeof(SiegePatches).GetMethod(nameof(KeyPositionResetFinalizer), BindingFlags.Static | BindingFlags.NonPublic)));
                Log.Info("sieges: patched BehaviorDefendCastleKeyPosition.ResetOrderPositions (a throw = stop orders)");
            }
            catch (Exception e)
            {
                Log.Info($"sieges: FAILED to patch BehaviorDefendCastleKeyPosition.ResetOrderPositions: {e.GetType().Name}: {e.Message}");
            }
        }

        public static int KeyPositionResetThrows { get; private set; }

        private static Exception KeyPositionResetFinalizer(Exception __exception, BehaviorDefendCastleKeyPosition __instance)
        {
            if (__exception == null) return null;
            var t = Traverse.Create(__instance);
            try
            {
                t.Field("_readyOrder").SetValue(MovementOrder.MovementOrderStop);
                t.Field("_waitOrder").SetValue(MovementOrder.MovementOrderStop);
                t.Field("_readyFacingOrder").SetValue(FacingOrder.FacingOrderLookAtEnemy);
                t.Field("_waitFacingOrder").SetValue(FacingOrder.FacingOrderLookAtEnemy);
                t.Property("CurrentOrder").SetValue(MovementOrder.MovementOrderStop);
            }
            catch (Exception) { }
            if (KeyPositionResetThrows++ < 3)
            {
                string what = "?";
                try
                {
                    var ai = t.Field("_teamAISiegeDefender").GetValue() as TeamAISiegeComponent;
                    Formation f = __instance.Formation;
                    string weapons = ai?.PrimarySiegeWeapons == null ? "null" :
                        string.Join(", ", ai.PrimarySiegeWeapons.Select(w => w == null ? "null" :
                            $"{w.GetType().Name} {w.WeaponSide} target {(w.TargetCastlePosition == null ? "NULL" : (w.TargetCastlePosition as ICastleKeyPosition) == null ? "not a key position" : "ok")}"));
                    what = $"team AI {(ai == null ? $"NULL ({f?.Team?.TeamAI?.GetType().Name ?? "none"})" : ai.GetType().Name)}, side {f?.AI?.Side}, " +
                           $"outer gate {(ai?.OuterGate == null ? "NULL" : $"side {ai.OuterGate.DefenseSide}, destroyed {ai.OuterGate.IsDestroyed}")}, " +
                           $"inner gate {(ai?.InnerGate == null ? "NULL" : "ok")}, wall segments {(ai?.WallSegments == null ? "null" : ai.WallSegments.Count().ToString())}, " +
                           $"primary weapons [{weapons}], closest enemy {(f?.CachedClosestEnemyFormation == null ? "none" : "ok")}";
                }
                catch (Exception e) { what = $"(state unreadable: {e.GetType().Name})"; }
                Log.Info($"sieges: a castle-key defence's order positions threw {__exception.GetType().Name} -- stop orders instead; {what}: {__exception.StackTrace}");
            }
            return null;
        }

        private static bool SwitchWithNoMenuPrefix(string menuId)
        {
            if (!InOpenWorld || Campaign.Current?.CurrentMenuContext != null) return true;
            Log.Info($"sieges: switch to {menuId} with no menu open -- opened instead (encounter {(PlayerEncounter.Current != null ? PlayerEncounter.Current.EncounterState.ToString() : "closed")})");
            GameMenu.ActivateGameMenu(menuId);
            return false;
        }

        private static bool InOpenWorld => OpenWorldCampaignContext.Current != null && Game.Current?.GameStateManager.ActiveState is MissionState;

        /// <summary>One call reaches both patched methods when the wrapper is not inlined: the inner one lets it through.</summary>
        [ThreadStatic] private static bool _inside;

        private static bool SiegeMissionPrefix(float[] wallHitPointsPercentages, bool hasAnySiegeTower, List<MissionSiegeWeapon> siegeWeaponsOfAttackers,
                                               List<MissionSiegeWeapon> siegeWeaponsOfDefenders, bool isPlayerAttacker, bool isSallyOut, bool isReliefForceAttack,
                                               ref IMission __result)
        {
            if (_inside || !InOpenWorld) return true;
            CampaignAssault assault = CampaignAssault.Instance;
            if (assault == null) return true;
            _inside = true;
            try
            {
                // A sally-out or a relief attack: no walls to storm, fought as the player's battle outside them (SallyInPlace).
                if ((isSallyOut || isReliefForceAttack) && SallyInPlace.TryTake(isSallyOut, isReliefForceAttack))
                {
                    __result = Mission.Current;
                    return false;
                }
                if (!assault.TryBegin(wallHitPointsPercentages, hasAnySiegeTower, siegeWeaponsOfAttackers, siegeWeaponsOfDefenders, isPlayerAttacker, isSallyOut, isReliefForceAttack))
                    return true;
                __result = Mission.Current;
                return false;
            }
            catch (Exception e)
            {
                Log.Info($"sieges: the in-place assault failed to start: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                return true;
            }
            finally
            {
                _inside = false;
            }
        }

        private static bool LordsHallPrefix(FlattenedTroopRoster attackerPriorityList, ref IMission __result)
        {
            if (_inside || !InOpenWorld) return true;
            LordsHallFight hall = LordsHallFight.Instance;
            if (hall == null) return true;
            _inside = true;
            try
            {
                if (!hall.TryBegin(attackerPriorityList)) return true;
                __result = Mission.Current;
                return false;
            }
            catch (Exception e)
            {
                Log.Info($"sieges: the lord's hall fight failed to start: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                return true;
            }
            finally
            {
                _inside = false;
            }
        }

        /// <summary>An agent without a HumanAIComponent can't queue for a ladder (and native would throw on it).</summary>
        private static bool LadderConditionsPrefix(Agent agent, ref bool __result)
        {
            if (agent == null || !agent.IsAIControlled || agent.HumanAIComponent != null) return true;
            __result = false;
            return false;
        }

        private static readonly FieldInfo DetachedUnits = AccessTools.Field(typeof(Formation), "_detachedUnits");

        /// <summary>Formation.CountUnitsOnNavMeshIDMod10(1, ...): native's count of a formation's men inside the castle
        /// (IsConvenientForTransfer, IsFormationInsideCastle), by <see cref="SiegeAssault.IsInside(Agent)"/> during an assault.</summary>
        private static bool InsideCountPrefix(Formation __instance, int navMeshID, bool includeOnlyPositionedUnits, ref int __result)
        {
            SiegeAssault s = SiegeAssault.Current;
            if (s == null || navMeshID != 1) return true;
            int n = 0;
            var unpositioned = __instance.Arrangement.GetUnpositionedUnits() as System.Collections.IList;
            foreach (IFormationUnit u in __instance.Arrangement.GetAllUnits())
            {
                if (u is Agent a && SiegeAssault.IsInside(a) && (!includeOnlyPositionedUnits || unpositioned == null || unpositioned.IndexOf(u) < 0)) n++;
            }
            if (!includeOnlyPositionedUnits && DetachedUnits?.GetValue(__instance) is System.Collections.IEnumerable detached)
            {
                foreach (object o in detached) if (o is Agent a && SiegeAssault.IsInside(a)) n++;
            }
            __result = n;
            return false;
        }

        private static readonly string[] RegionFields = { "_leftRegionMemberCount", "_leftCloseAttackerCount", "_middleRegionMemberCount",
            "_middleCloseAttackerCount", "_rightRegionMemberCount", "_rightCloseAttackerCount", "_insideAttackerCount" };

        /// <summary>SiegeQuerySystem.LocateAttackers: native's code with its "inside" test (face id % 10 == 1) replaced by
        /// <see cref="SiegeAssault.IsInside(Agent)"/> during an in-place assault -- the lanes' "close attackers" (IsUnderAttack)
        /// and the attackers inside.</summary>
        private static bool LocateAttackersPrefix(SiegeQuerySystem __instance, object region, ref int __result)
        {
            SiegeAssault s = SiegeAssault.Current;
            if (s == null) return true;
            var team = AccessTools.Field(typeof(SiegeQuerySystem), "_attackerTeam").GetValue(__instance) as Team;
            if (team == null) return true;
            Vec3 lo = __instance.LeftDefenderOrigin, mo = __instance.MidDefenderOrigin, ro = __instance.RightDefenderOrigin;
            Vec2 l2m = __instance.LeftToMidDir, m2l = __instance.MidToLeftDir, m2r = __instance.MidToRightDir, r2m = __instance.RightToMidDir;
            int left = 0, leftClose = 0, mid = 0, midClose = 0, right = 0, rightClose = 0, inside = 0;
            foreach (Agent a in team.ActiveAgents)
            {
                Vec3 p = a.Position;
                bool flag = SiegeAssault.IsInside(a);
                if (flag) inside++;
                Vec2 v = p.AsVec2 - lo.AsVec2, v2 = p.AsVec2 - mo.AsVec2, v3 = p.AsVec2 - ro.AsVec2;
                if (v.Normalize() < 15f && Math.Abs(p.z - lo.z) <= 3f) { leftClose++; left++; continue; }
                if (v.DotProduct(l2m) >= 0f && v.DotProduct(l2m.RightVec()) >= 0f) { left++; if (flag) leftClose++; }
                else if (v2.DotProduct(m2l) >= 0f && v2.DotProduct(m2l.RightVec()) >= 0f) { left++; if (flag) leftClose++; }
                if (v3.Normalize() < 15f && Math.Abs(p.z - ro.z) <= 3f) { rightClose++; right++; continue; }
                if (v3.DotProduct(r2m) >= 0f && v3.DotProduct(r2m.LeftVec()) >= 0f) { right++; if (flag) rightClose++; }
                else if (v2.DotProduct(m2r) >= 0f && v2.DotProduct(m2r.LeftVec()) >= 0f) { right++; if (flag) rightClose++; }
                if (v2.Normalize() < 15f && Math.Abs(p.z - mo.z) <= 3f) { midClose++; mid++; }
                else if ((v2.DotProduct(m2l) < 0f || v2.DotProduct(m2l.RightVec()) < 0f || v.DotProduct(l2m) < 0f || v.DotProduct(l2m.RightVec()) < 0f) &&
                         (v2.DotProduct(m2r) < 0f || v2.DotProduct(m2r.LeftVec()) < 0f || v3.DotProduct(r2m) < 0f || v3.DotProduct(r2m.LeftVec()) < 0f))
                {
                    mid++;
                    if (flag) midClose++;
                }
            }
            int[] counts = { left, leftClose, mid, midClose, right, rightClose, inside };
            float now = Mission.Current.CurrentTime;
            for (int i = 0; i < RegionFields.Length; i++)
            {
                (AccessTools.Field(typeof(SiegeQuerySystem), RegionFields[i]).GetValue(__instance) as QueryData<int>)?.SetValue(counts[i], now);
            }
            int r = Convert.ToInt32(region);
            __result = r >= 0 && r < counts.Length ? counts[r] : 0;
            return false;
        }

        /// <summary>Id-1 ("inside the castle") faces on a 3 m grid around the settlement a layer serves, sampled at the
        /// navmesh (Scene.GetNavMeshFaceIndex): how many points, and their bounding box.</summary>
        /// <summary>The last census's points on an "inside the castle" face (id 1).</summary>
        internal static int LastInsideCount = -1;

        internal static string InsideCensus(Scene scene)
        {
            SiegeLayer layer = SiegeLayer.Current;
            if (scene == null || layer == null) return "no layer";
            int n = 0, inside = 0;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            float r = layer.Outer + 40f;
            var face = new PathFaceRecord(-1, -1, -1);
            for (float x = -r; x <= r; x += 3f)
            {
                for (float y = -r; y <= r; y += 3f)
                {
                    Vec2 p = layer.Centre + new Vec2(x, y);
                    scene.GetNavMeshFaceIndex(ref face, new Vec3(p.x, p.y, scene.GetTerrainHeight(p, true) + 0.5f), false);   // the 2D lookup (isRegion1) crashed: +0x4BED7E
                    if (!face.IsValid()) continue;
                    n++;
                    if (face.FaceGroupIndex != 1) continue;
                    inside++;
                    x0 = Math.Min(x0, p.x); y0 = Math.Min(y0, p.y); x1 = Math.Max(x1, p.x); y1 = Math.Max(y1, p.y);
                }
            }
            LastInsideCount = inside;
            return inside == 0 ? $"0 of {n} points on id 1" : $"{inside} of {n} points on id 1 in ({x0:F0},{y0:F0})-({x1:F0},{y1:F0})";
        }

        private static void FaceIdsPrefix(Scene __instance, MethodBase __originalMethod, object[] __args, out string __state)
        {
            __state = null;
            if (SiegeLayer.Current == null) return;
            __state = InsideCensus(__instance);
            Log.Info($"sieges: {__originalMethod.Name}({string.Join(", ", __args)}) from {new System.Diagnostics.StackTrace(2, false).GetFrame(0)?.GetMethod()?.DeclaringType?.Name}." +
                     $"{new System.Diagnostics.StackTrace(2, false).GetFrame(0)?.GetMethod()?.Name}; before: {__state}");
        }

        private static void FaceIdsPostfix(Scene __instance, MethodBase __originalMethod, string __state)
        {
            if (__state == null) return;
            Log.Info($"sieges: {__originalMethod.Name} after: {InsideCensus(__instance)}");
        }

        private static readonly Dictionary<DestructableComponent, (int Hits, int Zeroed, int Damage, string Last)> GateHits =
            new Dictionary<DestructableComponent, (int, int, int, string)>();

        /// <summary>Counts every blow on a destructible during an in-place assault (before native zeroes empty-handed or
        /// non-stone blows). No blows at all = they never land (reach or physics); zeroed ones = the weapon rule.</summary>
        private static void DestructibleHitPrefix(DestructableComponent __instance, Agent attackerAgent, int inflictedDamage, in MissionWeapon weapon)
        {
            if (SiegeAssault.Current == null) return;
            GateHits.TryGetValue(__instance, out var h);
            bool zero = inflictedDamage <= 0 || weapon.IsEmpty || __instance.IsDisabled;
            GateHits[__instance] = (h.Hits + 1, h.Zeroed + (zero ? 1 : 0), h.Damage + Math.Max(0, inflictedDamage),
                $"{attackerAgent?.Team?.Side.ToString() ?? "?"} {(weapon.IsEmpty ? "empty hand" : weapon.Item?.StringId ?? "?")} {inflictedDamage}");
        }

        public static string GateHitReport(DestructableComponent d) =>
            d != null && GateHits.TryGetValue(d, out var h) ? $"{h.Hits} blows, {h.Zeroed} zeroed, {h.Damage} damage (last: {h.Last})" : "none";

        public static void ClearGateHits() => GateHits.Clear();

        private static readonly FieldInfo LaneQuery = AccessTools.Field(typeof(SiegeLane), "_siegeQuerySystem");
        private static bool _laneQueryLogged;

        /// <summary>A lane without a query system gets the current one (TeamAISiegeComponent.QuerySystem), logged once.</summary>
        private static void LaneQueryPrefix(SiegeLane __instance)
        {
            if (LaneQuery == null || LaneQuery.GetValue(__instance) != null || TeamAISiegeComponent.QuerySystem == null) return;
            LaneQuery.SetValue(__instance, TeamAISiegeComponent.QuerySystem);
            if (_laneQueryLogged) return;
            _laneQueryLogged = true;
            Log.Info($"sieges: lane {__instance.LaneSide} had no query system -- given the current one: {new System.Diagnostics.StackTrace(1, false)}");
        }

        private static void LaddersReadyPrefix(ref bool areLaddersReady)
        {
            if (LadderFaceGate.LaddersDue) areLaddersReady = true;
        }

        /// <summary>The lord's hall troop selection (MenuHelper.EncounterAttackConsequence) in the open world: its screen
        /// would open on the map screen under the world, unseen, and the hall fight would never start. The native
        /// preselection (the strongest troops, MobilePartyHelper.GetStrongestAndPriorTroops) is taken as chosen.</summary>
        private static bool TroopSelectionPrefix(TroopRoster initialSelections, Action<TroopRoster> onDone)
        {
            if (!InOpenWorld || PlayerSiege.BesiegedSettlement?.CurrentSiegeState != TaleWorlds.CampaignSystem.Settlements.Settlement.SiegeState.InTheLordsHall) return true;
            Log.Info($"sieges: lord's hall troop selection -- the native preselection of {initialSelections?.TotalManCount ?? 0} men is taken");
            onDone?.Invoke(initialSelections);
            return false;
        }
    }
}
