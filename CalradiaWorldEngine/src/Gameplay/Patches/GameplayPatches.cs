using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Menus;
using HarmonyLib;
using SandBox.View.Missions;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay.Patches
{
    /// <summary>
    /// Native campaign code that assumes the campaign map (MapState) is the active game state. In the open world a
    /// MissionState sits on top of MapState, so these paths either crash or do the wrong thing; each is patched here.
    /// Every patch is a no-op unless the living open world is running (<see cref="OpenWorldCampaignContext.Current"/>).
    /// </summary>
    internal static class GameplayPatches
    {
        public static void Apply(Harmony h)
        {
            // 1. ConversationManager.OpenMapConversation: (ActiveState as MapState).OnMapConversationStarts -- a
            //    NullReferenceException. Reached from PlayerEncounter.DoMeeting/DoPlayerVictory/DoCaptureHeroes. The
            //    conversation is held in the world instead, with the partner as an agent.
            Patch(h, typeof(ConversationManager), "OpenMapConversation", prefix: nameof(OpenMapConversationPrefix));
            // CampaignMission.OpenConversationMission (a meeting at sea, scripted talks) pushes a separate conversation
            // scene over the world; held in the world too.
            Patch(h, typeof(CampaignMission), "OpenConversationMission", prefix: nameof(OpenConversationMissionPrefix));
            // 2. PlayerCaptivity.CaptorParty setter: (ActiveState as MapState).AtMenu -- the map state below the world.
            PatchSetter(h, typeof(PlayerCaptivity), "CaptorParty", transpiler: nameof(MapStateBelowTranspiler));
            // 3. MenuHelper's battle simulation: ((MapState)ActiveState).StartBattleSimulation() -- an invalid cast.
            Patch(h, AccessTools.TypeByName("Helpers.MenuHelper"), "EncounterOrderAttack", transpiler: nameof(MapStateBelowTranspiler));
            // 4. Mission.EndMission from gameplay code (PassageUsePoint, LeaveMissionLogic, ConversationMissionLogic,
            //    quests...) would end the whole open world.
            Patch(h, typeof(Mission), "EndMission", prefix: nameof(EndMissionPrefix));
            // ... and in case a caller has EndMission inlined (it is small), the end itself checks again.
            Patch(h, typeof(Mission), "EndMissionInternal", prefix: nameof(EndMissionInternalPrefix));
            //    The real quit paths mark themselves (no stack walk): the game's states being cleaned away, and the
            //    engine's own EndMission callback.
            PatchScope(h, typeof(GameStateManager), "CleanStates");
            PatchScope(h, AccessTools.TypeByName("ManagedCallbacks.CoreCallbacksGenerated"), "Mission_EndMission");
            // 5. Menus: MapState.EnterMenuMode / ExitMenuMode tell the map screen; our menu view on the mission screen
            //    follows them the same way (OpenWorldMenus).
            Patch(h, typeof(MapState), "EnterMenuMode", postfix: nameof(EnterMenuModePostfix));
            Patch(h, typeof(MapState), "ExitMenuMode", postfix: nameof(ExitMenuModePostfix));
            // 6. The clan screen: GameType.IsClanWindowAccessibleAtMission is false for the campaign (the other screens
            //    only need Mission.Is*Accessible).
            PatchGetter(h, typeof(GameType), "IsClanWindowAccessibleAtMission", postfix: nameof(ClanWindowPostfix));
            // 8. A battle simulation started under the world: the map screen (MapState's handler) would build its scoreboard
            //    on itself, off screen, and take input focus; ours (Gameplay/Battle/SimulationView) shows it.
            Patch(h, typeof(SandBox.View.Map.MapScreen), "TaleWorlds.CampaignSystem.GameState.IMapStateHandler.OnBattleSimulationStarted", prefix: nameof(SkipInOpenWorldPrefix));
            Patch(h, typeof(SandBox.View.Map.MapScreen), "TaleWorlds.CampaignSystem.GameState.IMapStateHandler.OnBattleSimulationEnded", prefix: nameof(SkipInOpenWorldPrefix));
            // 9. War Sails' "Call of the Oceans" intro pop-up: off unless battle_settings.txt story_popups=1 (StoryPopups).
            //    Only with War Sails loaded.
            Type navalIntro = AccessTools.TypeByName("NavalDLC.CampaignBehaviors.NavalInitializationCampaignBehavior");
            if (navalIntro != null)
            {
                Apply(h, AccessTools.Method(navalIntro, "OnCharacterCreationIsOver"), "NavalInitializationCampaignBehavior.OnCharacterCreationIsOver", null, null, nameof(StoryPopupsTranspiler));
            }
            // 10. A "lord solution" (the player pays influence and a lord settles an issue): IssueBase.BeforeGameMenuOpened finishes it
            //     (the counter-offer talk, or the refusal's reward) at the next game menu, but only while ActiveState is MapState --
            //     never in the world, so the four issue types with a lord solution never completed (decree_quests).
            if (BattleSettings.DecreeQuests) Patch(h, typeof(TaleWorlds.CampaignSystem.Issues.IssueBase), "BeforeGameMenuOpened", transpiler: nameof(MapStateBelowTranspiler));
            // 7. The open world's views: "SimpleMountedPlayer" (the mission name LivingWorld opens) brings none.
            Patch(h, typeof(SandBoxMissionViews), "OpenSimpleMountedPlayerMission", postfix: nameof(SimpleMountedPlayerViewsPostfix));
        }

        private static void Patch(Harmony h, Type type, string method, string prefix = null, string postfix = null, string transpiler = null)
        {
            MethodBase target = type == null ? null : AccessTools.Method(type, method);
            Apply(h, target, $"{type?.Name ?? "?"}.{method}", prefix, postfix, transpiler);
        }

        /// <summary>A quit scope around the method (prefix in, finalizer out, exceptions included).</summary>
        private static void PatchScope(Harmony h, Type type, string method)
        {
            string name = $"{type?.Name ?? "?"}.{method}";
            try
            {
                MethodBase target = type == null ? null : AccessTools.Method(type, method);
                if (target == null) throw new MissingMethodException(name);
                h.Patch(target, prefix: new HarmonyMethod(typeof(GameplayPatches), nameof(QuitScopePrefix)),
                                finalizer: new HarmonyMethod(typeof(GameplayPatches), nameof(QuitScopeFinalizer)));
                GameplayHost.Patched.Add($"{name} (quit scope)");
                Log.Info($"harmony: patched {name} (quit scope)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"{name}: {e.Message}");
                Log.Info($"harmony: FAILED to patch {name} (quit scope): {e.GetType().Name}: {e.Message}");
            }
        }

        private static void PatchSetter(Harmony h, Type type, string property, string transpiler) =>
            Apply(h, AccessTools.PropertySetter(type, property), $"{type.Name}.{property} (setter)", null, null, transpiler);

        private static void PatchGetter(Harmony h, Type type, string property, string postfix) =>
            Apply(h, AccessTools.PropertyGetter(type, property), $"{type.Name}.{property} (getter)", null, postfix, null);

        private static void Apply(Harmony h, MethodBase target, string name, string prefix, string postfix, string transpiler)
        {
            string kinds = string.Join("+", new[] { prefix != null ? "prefix" : null, postfix != null ? "postfix" : null, transpiler != null ? "transpiler" : null }.Where(k => k != null));
            try
            {
                if (target == null) throw new MissingMethodException(name);
                h.Patch(target,
                    prefix: prefix == null ? null : new HarmonyMethod(typeof(GameplayPatches), prefix),
                    postfix: postfix == null ? null : new HarmonyMethod(typeof(GameplayPatches), postfix),
                    transpiler: transpiler == null ? null : new HarmonyMethod(typeof(GameplayPatches), transpiler));
                GameplayHost.Patched.Add($"{name} ({kinds})");
                Log.Info($"harmony: patched {name} ({kinds})");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"{name}: {e.Message}");
                Log.Info($"harmony: FAILED to patch {name} ({kinds}): {e.GetType().Name}: {e.Message}");
            }
        }

        // ---- 1. Map conversations ----

        private static bool OpenMapConversationPrefix(ConversationCharacterData playerCharacterData, ConversationCharacterData conversationPartnerData)
        {
            if (OpenWorldCampaignContext.Current == null || Game.Current?.GameStateManager.ActiveState is MapState)
            {
                return true;
            }
            return !OpenWorldConversations.OpenMapConversation(playerCharacterData, conversationPartnerData);
        }

        private static bool OpenConversationMissionPrefix(ConversationCharacterData playerCharacterData, ConversationCharacterData conversationPartnerData, ref IMission __result)
        {
            if (OpenWorldCampaignContext.Current == null || !(Game.Current?.GameStateManager.ActiveState is MissionState))
            {
                return true;
            }
            if (!OpenWorldConversations.OpenMapConversation(playerCharacterData, conversationPartnerData))
            {
                return true;
            }
            __result = Mission.Current;
            return false;
        }

        // ---- 2/3. (MapState)ActiveState ----

        /// <summary>The map state: the active state if it is one, else the one under the open world.</summary>
        public static MapState MapStateBelow(object state) => state as MapState ?? Game.Current?.GameStateManager.LastOrDefault<MapState>();

        /// <summary>Every "castclass MapState" / "isinst MapState" in the method becomes MapStateBelow(state).</summary>
        private static IEnumerable<CodeInstruction> MapStateBelowTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            MethodInfo below = AccessTools.Method(typeof(GameplayPatches), nameof(MapStateBelow));
            int n = 0;
            foreach (CodeInstruction ins in instructions)
            {
                if ((ins.opcode == OpCodes.Castclass || ins.opcode == OpCodes.Isinst) && ins.operand as Type == typeof(MapState))
                {
                    n++;
                    yield return new CodeInstruction(OpCodes.Call, below) { labels = ins.labels, blocks = ins.blocks };
                    continue;
                }
                yield return ins;
            }
            Log.Info($"harmony: {original.DeclaringType?.Name}.{original.Name}: {n} MapState cast(s) now take the map state under the open world");
        }

        private static IEnumerable<CodeInstruction> StoryPopupsTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase original) =>
            StoryPopups.Transpiler(instructions, original);

        // ---- 4. EndMission ----

        /// <summary>Set by our own code to end the open world on purpose.</summary>
        public static bool AllowEndOpenWorld;

        public static int BlockedEndMissions { get; private set; }
        public static string LastBlockedEndMission { get; private set; }

        /// <summary>The open world's end was approved (leaving the game); reset when a world opens.</summary>
        internal static bool _endApproved;
        // (Plain reflection: these initialize with the class, which other code touches even when 0Harmony is missing.)
        private static readonly FieldInfo MissionEndedField = typeof(Mission).GetField("_missionEnded", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly MethodInfo CurrentStateSetter = typeof(Mission).GetProperty("CurrentState", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetSetMethod(true);

        private static bool EndMissionInternalPrefix(Mission __instance)
        {
            if (_endApproved || OpenWorldCampaignContext.Current == null || OpenWorldCampaignContext.Current.Mission != __instance || QuitReason(__instance) != null)
            {
                return true;
            }
            // EndMission ran without its prefix (inlined into its caller): undo it.
            MissionEndedField?.SetValue(__instance, false);
            CurrentStateSetter?.Invoke(__instance, new object[] { Mission.State.Continuing });
            __instance.NextCheckTimeEndMission = __instance.CurrentTime + 10f;
            BlockedEndMissions++;
            LastBlockedEndMission = "(an inlined EndMission)";
            Log.Info($"open world: an EndMission that got past its check was undone -- the open world stays up (state {__instance.CurrentState}, ended {__instance.MissionEnded})");
            return false;
        }

        /// <summary>Set while a real quit path runs: GameStateManager.CleanStates (the game ending), and the engine's
        /// own Mission_EndMission callback (ManagedCallbacks: the window closing, QuitGame).</summary>
        [ThreadStatic] private static int _quitScope;

        /// <summary>Whether ending the open world now is leaving the game. No stack walk: every mission tick and agent
        /// use has MissionState and the engine's callbacks below it, so the stack cannot tell a door from a quit.</summary>
        internal static string QuitReason(Mission mission)
        {
            if (AllowEndOpenWorld) return "our own code (AllowEndOpenWorld)";
            if (MBGameManager.Current?.IsEnding == true) return "MBGameManager.EndGame (exit to the main menu)";
            if (_quitScope > 0) return "the game shutting down (CleanStates / the engine's EndMission callback)";
            if (Game.Current?.GameStateManager?.ActiveState is MissionState ms && ms.CurrentMission == mission && ms.MissionEndTime != 0f && mission.CurrentTime > ms.MissionEndTime)
                return "MissionState.MissionEndTime";
            return null;
        }

        private static void QuitScopePrefix() => _quitScope++;
        private static void QuitScopeFinalizer() => _quitScope = System.Math.Max(0, _quitScope - 1);

        private static bool EndMissionPrefix(Mission __instance)
        {
            if (OpenWorldCampaignContext.Current == null || OpenWorldCampaignContext.Current.Mission != __instance)
            {
                return true;
            }
            // Only leaving the game ends it. Anything else -- SandBox and campaign logics, quests, mission objects
            // (PassageUsePoint resolving CampaignMission.Location, LeaveMissionLogic, ConversationMissionLogic...) -- is
            // gameplay asking to leave a native mission, and the world stays.
            string quit = QuitReason(__instance);
            if (quit != null)
            {
                Log.Info($"open world: EndMission -- {quit}, the world ends");
                _endApproved = true;
                return true;
            }
            MethodBase caller = new StackFrame(2, false).GetMethod();   // for the log only
            string from = caller == null ? "(unknown caller)" : $"{caller.DeclaringType?.FullName}.{caller.Name}";
            BlockedEndMissions++;
            LastBlockedEndMission = from;
            Log.Info($"open world: EndMission from {from} ignored -- the open world stays up");
            return false;
        }

        // ---- 5. Menus ----

        private static void EnterMenuModePostfix(MapState __instance)
        {
            if (OpenWorldCampaignContext.Current != null) OpenWorldMenus.OnEnterMenuMode(__instance.MenuContext);
        }

        private static void ExitMenuModePostfix()
        {
            if (OpenWorldCampaignContext.Current != null) OpenWorldMenus.OnExitMenuMode();
        }

        // ---- 6. Clan screen ----

        private static void ClanWindowPostfix(ref bool __result)
        {
            if (OpenWorldCampaignContext.Current != null) __result = true;
        }

        // ---- 8. Map screen handlers ----

        private static bool SkipInOpenWorldPrefix() => OpenWorldCampaignContext.Current == null;

        // ---- 7. Views ----

        private static void SimpleMountedPlayerViewsPostfix(Mission mission, ref MissionView[] __result)
        {
            if (Campaign.Current == null || !GameplayHost.IsOpenWorld(mission))
            {
                return;
            }
            MissionView[] add = GameplayHost.NewViews(mission, __result);
            __result = __result.Concat(add).ToArray();
            Log.Info($"open world: mission views {string.Join(", ", __result.Select(v => v.GetType().Name))}");
        }
    }
}
