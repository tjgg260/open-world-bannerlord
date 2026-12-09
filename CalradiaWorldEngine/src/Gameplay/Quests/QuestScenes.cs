using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Patches;
using HarmonyLib;
using SandBox.Missions.MissionLogics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Quests
{
    /// <summary>
    /// VC4 (tools/design/VANILLA_COMPLETENESS.md, tools/re/QUEST_CENSUS.md): sandbox issues and quests whose step opened
    /// a mission scene of its own run in place in the open world. Off unless battle_settings.txt has quest_scenes=1 (read
    /// at start-up), until the smoke test passes.
    /// <list type="bullet">
    /// <item><b>Battle openers</b> (Gang Leader Needs Weapons, Landlord's Company of Trouble, Merchant's Army of Poachers,
    /// Rival Gang Moving In): CampaignMission.OpenBattleMission / OpenBattleMissionWhileEnteringSettlement /
    /// OpenCombatMissionWithDialogue are fought here by OpenWorldBattles.TakeFight with the native caps and placement;
    /// at the end the menu that was up when the opener was called runs again and reads the MapEvent's winner (as
    /// MapState.OnActivate does after a battle mission). Rival Gang's talk before the fight runs with the fighters
    /// holding still; its StartFight lands on <see cref="WorldCombatDialogue"/>.</item>
    /// <item><b>Location openers</b> (OpenTownCenterMission, OpenVillageMission, OpenIndoorMission,
    /// OpenCastleCourtyardMission) for the settlement the player is in: nothing to open, the player is there (an interior
    /// is entered); a talk the opener asked for is held in the world.</item>
    /// <item><b>Duels</b> (OpenArenaDuelMission: The Spy Party): <see cref="PocketDuel"/>, in the town's arena pocket.</item>
    /// <item><b>Street fights</b> (MissionFightHandler.StartCustomFight: Family Feud, Prodigal Son, Notable Wants Daughter
    /// Found): <see cref="WorldFightHandler"/> in the world, the quests' mission-start hooks replayed per visit by
    /// <see cref="VisitMissionEvents"/>.</item>
    /// <item><b>"The map is up" gates</b> on quest steps (GameStateManager.ActiveState is MapState): the map state under
    /// the world (GameplayPatches.MapStateBelow) for the steps of these quests.</item>
    /// <item><b>The menu pump:</b> a native town mission ending (EndMission, blocked in the world) is when a quest's
    /// SetNextMenu or NextLocation is taken up; here, after an in-world talk or a blocked EndMission, the menu runs
    /// again.</item>
    /// <item><b>The guard:</b> every other CampaignMission.Open* is logged (opener, the active quests) and let through
    /// (a second mission over the world: the one sanctioned loading screen, a known issue).</item>
    /// </list>
    /// <item><b>Alleys</b> (<see cref="WorldAlleys"/>: the gangs in their areas, MissionAlleyHandler per visit, defending
    /// yours on the spot) and <b>the prison break</b> (<see cref="WorldPrisonBreak"/>, in the dungeon pocket).</item>
    /// Not in place yet (status in VANILLA_COMPLETENESS.md VC4): the disguise sneak-in.
    /// </summary>
    public sealed class QuestScenes : MissionLogic
    {
        public static bool Enabled { get; private set; }
        public static QuestScenes Instance => Mission.Current?.GetMissionBehavior<QuestScenes>();

        public static int FightsTaken, LocationsTaken, DuelsTaken, Pumped, GuardCalls, OpenersSwallowed;
        public static string LastOpener = "";
        public static readonly List<string> GuardLog = new List<string>();

        private static bool InOpenWorld => Enabled && OpenWorldCampaignContext.Current != null && Game.Current?.GameStateManager.ActiveState is MissionState;
        internal static bool InWorld => !_inside && InOpenWorld;

        [ThreadStatic] private static bool _inside;

        // ---------------------------------------------------------------- patches

        public static void Apply(Harmony h)
        {
            Enabled = BattleSettings.QuestScenes;
            if (!Enabled || h == null)
            {
                Log.Info("quests: quest scenes in place off (battle_settings.txt quest_scenes=1 turns them on)");
                return;
            }
            Type cm = typeof(CampaignMission);
            BindingFlags st = BindingFlags.Static | BindingFlags.Public;
            InterfaceMapping map = typeof(SandBox.CampaignMissionManager).GetInterfaceMap(typeof(CampaignMission.ICampaignMissionManager));
            MethodInfo Impl(string n, params Type[] ps)
            {
                int i = Array.FindIndex(map.InterfaceMethods, m => m.Name == n && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(ps));
                // The interface may take the same arguments in another order (OpenTownCenterMission: the upgrade level
                // second, not fourth): the same set of types.
                if (i < 0) i = Array.FindIndex(map.InterfaceMethods, m => m.Name == n &&
                    m.GetParameters().Select(p => p.ParameterType.FullName).OrderBy(x => x).SequenceEqual(ps.Select(p => p.FullName).OrderBy(x => x)));
                return i < 0 ? null : map.TargetMethods[i];
            }
            var handled = new HashSet<string>();
            void Both(string name, Type[] ps, string prefix)
            {
                handled.Add(name);
                Patch(h, cm.GetMethod(name, st, null, ps, null), $"CampaignMission.{name}", prefix: prefix);
                Patch(h, Impl(name, ps), $"CampaignMissionManager.{name}", prefix: prefix);
            }
            // battle openers
            Both("OpenBattleMission", new[] { typeof(string), typeof(bool), typeof(string) }, nameof(BattleScenePrefix));
            Both("OpenBattleMission", new[] { typeof(MissionInitializerRecord) }, nameof(BattleRecPrefix));
            Both("OpenBattleMissionWhileEnteringSettlement", new[] { typeof(string), typeof(int), typeof(int), typeof(int) }, nameof(EnteringSettlementPrefix));
            Both("OpenCombatMissionWithDialogue", new[] { typeof(string), typeof(CharacterObject), typeof(int) }, nameof(CombatWithDialoguePrefix));
            // location openers (the settlement the player is in)
            Both("OpenTownCenterMission", new[] { typeof(string), typeof(Location), typeof(CharacterObject), typeof(int), typeof(string) }, nameof(LocationOpenerPrefix));
            Both("OpenCastleCourtyardMission", new[] { typeof(string), typeof(Location), typeof(CharacterObject), typeof(int) }, nameof(LocationOpenerPrefix));
            Both("OpenVillageMission", new[] { typeof(string), typeof(Location), typeof(CharacterObject) }, nameof(LocationOpenerPrefix));
            Both("OpenIndoorMission", new[] { typeof(string), typeof(int), typeof(Location), typeof(CharacterObject) }, nameof(LocationOpenerPrefix));
            // duels
            Both("OpenArenaDuelMission", new[] { typeof(string), typeof(Location), typeof(CharacterObject), typeof(bool), typeof(bool), typeof(Action<CharacterObject>), typeof(float) }, nameof(DuelPrefix));
            // alleys (defending yours) and the prison break
            Both("OpenAlleyFightMission", new[] { typeof(string), typeof(int), typeof(Location), typeof(TaleWorlds.CampaignSystem.Roster.TroopRoster), typeof(TaleWorlds.CampaignSystem.Roster.TroopRoster) }, nameof(AlleyFightPrefix));
            Both("OpenPrisonBreakMission", new[] { typeof(string), typeof(Location), typeof(CharacterObject) }, nameof(PrisonBreakPrefix));
            // the guard: every other opener (siege, arena start, hideout, conversation... have their own patches elsewhere)
            foreach (MethodInfo m in cm.GetMethods(st).Where(m => m.Name.StartsWith("Open") && !handled.Contains(m.Name)))
                Patch(h, m, $"CampaignMission.{m.Name} (guard)", prefix: nameof(GuardPrefix), priority: Priority.Last);   // after the openers held elsewhere
            // Rival Gang: the quest's StartFight on our stand-in controller
            Patch(h, AccessTools.Method(typeof(CombatMissionWithDialogueController), "StartFight"), "CombatMissionWithDialogueController.StartFight", prefix: nameof(StartFightPrefix));
            // street fights: scope MissionFightHandler.StartCustomFight to the player's surroundings
            Patch(h, AccessTools.Method(typeof(MissionFightHandler), "StartCustomFight"), "MissionFightHandler.StartCustomFight", prefix: nameof(WorldFightHandler.StartCustomFightPrefix), owner: typeof(WorldFightHandler));
            // "the map is up" gates on quest steps
            Gate(h, "TaleWorlds.CampaignSystem.Issues.GangLeaderNeedsWeaponsIssueQuestBehavior+GangLeaderNeedsWeaponsIssueQuest", "OnSettlementEnter");
            Gate(h, "TaleWorlds.CampaignSystem.Issues.GangLeaderNeedsWeaponsIssueQuestBehavior+GangLeaderNeedsWeaponsIssueQuest", "OnGameMenuOpened");
            Gate(h, "TaleWorlds.CampaignSystem.Issues.MerchantArmyOfPoachersIssueBehavior", "army_of_poachers_village_on_init");
            Gate(h, "SandBox.Issues.TheSpyPartyIssueQuestBehavior+TheSpyPartyIssueQuest", "BeforeGameMenuOpenedEvent");
            // Offload Stolen Goods: the camp boss's two lines are conditions in closures (quest_menu_bridges)
            if (BattleSettings.QuestMenuBridges) GateClosures(h, "TaleWorlds.CampaignSystem.Issues.GangLeaderNeedsToOffloadStolenGoodsIssueBehavior+GangLeaderNeedsToOffloadStolenGoodsIssueQuest");
            Log.Info($"quests: quest scenes in place on");
        }

        private static void Gate(Harmony h, string type, string method)
        {
            Type t = AccessTools.TypeByName(type);
            Patch(h, t == null ? null : AccessTools.Method(t, method), $"{type.Split('.').Last()}.{method} (map gate)", transpiler: nameof(MapStateBelowTranspiler));
        }

        /// <summary>The same gate for the lambdas of a type: a dialogue line's condition is a compiler-made method, on the type or on a
        /// closure class nested in it, so the ones that cast to MapState are found by reading each method's IL.</summary>
        private static void GateClosures(Harmony h, string type)
        {
            Type t = AccessTools.TypeByName(type);
            string name = type.Split('.').Last();
            if (t == null)
            {
                GameplayHost.PatchFailures.Add($"{name}: no such type");
                Log.Info($"quests: FAILED to find {type} for its map gates");
                return;
            }
            var types = new List<Type> { t };
            types.AddRange(t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
            int n = 0;
            foreach (Type ty in types)
            {
                foreach (MethodInfo m in ty.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (m.IsAbstract || !CastsToMapState(m)) continue;
                    Patch(h, m, $"{ty.Name}.{m.Name} (map gate, closure)", transpiler: nameof(MapStateBelowTranspiler));
                    n++;
                }
            }
            Log.Info($"quests: {name}: {n} method(s) took the map gate");
        }

        private static bool CastsToMapState(MethodBase m)
        {
            try
            {
                foreach (KeyValuePair<OpCode, object> ins in PatchProcessor.ReadMethodBody(m))
                {
                    if ((ins.Key == OpCodes.Castclass || ins.Key == OpCodes.Isinst) && ins.Value as Type == typeof(MapState)) return true;
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        private static void Patch(Harmony h, MethodBase target, string name, string prefix = null, string transpiler = null, Type owner = null, int priority = -1)
        {
            owner = owner ?? typeof(QuestScenes);
            try
            {
                if (target == null) throw new MissingMethodException(name);
                HarmonyMethod M(string n) => n == null ? null : new HarmonyMethod(owner.GetMethod(n, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)) { priority = priority };
                h.Patch(target, prefix: M(prefix), transpiler: M(transpiler));
                GameplayHost.Patched.Add($"{name} (quests)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"{name}: {e.Message}");
                Log.Info($"quests: FAILED to patch {name}: {e.GetType().Name}: {e.Message}");
            }
        }

        private static IEnumerable<CodeInstruction> MapStateBelowTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo below = AccessTools.Method(typeof(GameplayPatches), nameof(GameplayPatches.MapStateBelow));
            foreach (CodeInstruction ins in instructions)
            {
                if ((ins.opcode == OpCodes.Castclass || ins.opcode == OpCodes.Isinst) && ins.operand as Type == typeof(MapState))
                {
                    yield return new CodeInstruction(OpCodes.Call, below) { labels = ins.labels, blocks = ins.blocks };
                    continue;
                }
                yield return ins;
            }
        }

        // ---------------------------------------------------------------- battle openers

        private static bool BattleScenePrefix(string scene, bool usesTownDecalAtlas, string sceneLevels, ref IMission __result) =>
            Take(sceneLevels == "land_raid" ? OpenWorldBattles.QuestPlacement.SettlementCentre : OpenWorldBattles.QuestPlacement.Field, -1, -1, null, "OpenBattleMission", ref __result);

        private static bool BattleRecPrefix(MissionInitializerRecord rec, ref IMission __result) =>
            Take(OpenWorldBattles.QuestPlacement.Field, -1, -1, null, "OpenBattleMission(record)", ref __result);

        private static bool EnteringSettlementPrefix(string scene, int upgradeLevel, int numberOfMaxTroopToBeSpawnedForPlayer, int numberOfMaxTroopToBeSpawnedForOpponent, ref IMission __result) =>
            Take(OpenWorldBattles.QuestPlacement.Gate, numberOfMaxTroopToBeSpawnedForPlayer + 1, numberOfMaxTroopToBeSpawnedForOpponent + 1, null, "OpenBattleMissionWhileEnteringSettlement", ref __result);   // native ">=" spawns cap + 1

        private static bool CombatWithDialoguePrefix(string scene, CharacterObject characterToTalkTo, int upgradeLevel, ref IMission __result) =>
            Take(OpenWorldBattles.QuestPlacement.AroundPlayer, 25, 25, characterToTalkTo, "OpenCombatMissionWithDialogue", ref __result);

        private static bool Take(OpenWorldBattles.QuestPlacement where, int capMine, int capTheirs, CharacterObject talkFirst, string opener, ref IMission __result)
        {
            if (_inside || !InOpenWorld) return true;
            MapEvent ev = MobileParty.MainParty?.MapEvent;
            OpenWorldBattles battles = Mission.Current?.GetMissionBehavior<OpenWorldBattles>();
            LastOpener = opener;
            battles?.ClearStalePlayerFights();   // (a fight left from an event the player is no longer in)
            if (BattleSettings.BattleOpenerRunningFight && ev != null && !ev.IsFinalized && battles != null && battles.FightsForPlayer(ev))
            {
                // battle_opener_running_fight: this very event is already fought here. Let through, native's battle mission opened over
                // the world and died in DeploymentMissionController.SetupTeams (run 20261116_161537: a sally-out fought in place).
                OpenersSwallowed++;
                __result = Mission.Current;
                Log.Info($"quests: {opener} swallowed: its event ({ev.EventType}) is already fought in place (battle_opener_running_fight, #{OpenersSwallowed})");
                return false;
            }
            if (ev == null || ev.IsFinalized || ev.IsNavalMapEvent || ev.IsSiegeAssault || battles == null || battles.InPlayerFight)
            {
                Log.Info($"quests: {opener} let through (no player battle to fight here: event {(ev == null ? "none" : ev.EventType.ToString())}, naval {ev?.IsNavalMapEvent}, battle on {battles?.InPlayerFight})");
                return true;
            }
            _inside = true;
            try
            {
                if (Interiors.Interiors.IsInside) Interiors.Interiors.Exit();   // fought in the street, not up in the pocket
                var q = new OpenWorldBattles.QuestFight
                {
                    Placement = where, CapMine = capMine, CapTheirs = capTheirs, TalkFirst = talkFirst,
                    ReturnMenu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId,
                };
                WorldCombatDialogue stub = null;
                if (talkFirst != null)
                {
                    // The quest's answers call GetMissionBehavior<CombatMissionWithDialogueController>().StartFight.
                    stub = new WorldCombatDialogue(battles, talkFirst);
                    Mission.Current.AddMissionBehavior(stub);
                    _stub = stub;
                }
                if (!battles.TakeFight(q))
                {
                    if (stub != null) { Mission.Current.RemoveMissionBehavior(stub); _stub = null; }
                    Log.Info($"quests: {opener} let through (the world could not take the fight)");
                    return true;
                }
                FightsTaken++;
                __result = Mission.Current;
                Log.Info($"quests: {opener} fought in place ({where}, caps {capMine}/{capTheirs}, the quest's menu {q.ReturnMenu ?? "none"})");
                return false;
            }
            catch (Exception e)
            {
                Log.Info($"quests: {opener} in place failed, let through: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                return true;
            }
            finally
            {
                _inside = false;
            }
        }

        public override void OnRemoveBehavior()
        {
            VisitMissionEvents.Reset();
            _stub = null;
            base.OnRemoveBehavior();
        }

        private static WorldCombatDialogue _stub;

        internal static void OnQuestFightEnded(OpenWorldBattles.QuestFight q)
        {
            if (_stub != null && _stub.Mission != null) _stub.Mission.RemoveMissionBehavior(_stub);
            _stub = null;
        }

        private static bool StartFightPrefix(CombatMissionWithDialogueController __instance, bool hasPlayerChangedSide)
        {
            if (!(__instance is WorldCombatDialogue w)) return true;
            // Called from the quest's ConversationEndOneShot, while the talk is still closing: released on the next tick.
            Instance?.Defer(() => w.Battles.ReleaseHeld(hasPlayerChangedSide));
            return false;
        }

        // ---------------------------------------------------------------- location openers

        private static bool LocationOpenerPrefix(object[] __args, MethodBase __originalMethod, ref IMission __result)
        {
            if (_inside || !InOpenWorld) return true;
            Location location = __args.OfType<Location>().FirstOrDefault();
            CharacterObject talk = __args.OfType<CharacterObject>().FirstOrDefault();
            Settlement here = Settlement.CurrentSettlement;
            LastOpener = __originalMethod.Name;
            if (location == null || here?.LocationComplex == null || here.LocationComplex.GetLocationWithId(location.StringId) != location)
            {
                Log.Info($"quests: {__originalMethod.Name}({location?.StringId}) let through (not the settlement the player is in)");
                return true;
            }
            _inside = true;
            try
            {
                string id = location.StringId;
                bool interior = id != "center" && id != "village_center";
                if (interior && Interiors.Interiors.Current?.LocationId != id)
                {
                    Interiors.EnterResult r = Interiors.Interiors.Enter(here.StringId, id);
                    if (r == Interiors.EnterResult.Mounted) InformationManager.DisplayMessage(new InformationMessage("Dismount first."));
                    else if (r == Interiors.EnterResult.Unavailable || r == Interiors.EnterResult.Refused) Log.Info($"quests: {__originalMethod.Name}({id}): {r}");
                }
                else if (!interior && Interiors.Interiors.IsInside) Interiors.Interiors.Exit();
                Campaign.Current.GameMenuManager.NextLocation = null;
                if (talk != null) Instance?.Defer(() => Conversation.OpenWorldConversations.OpenMapConversation(
                    new ConversationCharacterData(CharacterObject.PlayerCharacter), new ConversationCharacterData(talk)));
                LocationsTaken++;
                __result = Mission.Current;
                Log.Info($"quests: {__originalMethod.Name}({id}) -- the player is in {here.Name} already{(interior ? $": into the {id}" : "")}{(talk != null ? $", talk with {talk.Name}" : "")}");
                return false;
            }
            catch (Exception e)
            {
                Log.Info($"quests: {__originalMethod.Name} in place failed, let through: {e.GetType().Name}: {e.Message}");
                return true;
            }
            finally
            {
                _inside = false;
            }
        }

        // ---------------------------------------------------------------- alleys, the prison break

        private static bool AlleyFightPrefix(string scene, int upgradeLevel, Location location, TaleWorlds.CampaignSystem.Roster.TroopRoster playerSideTroops,
                                             TaleWorlds.CampaignSystem.Roster.TroopRoster rivalSideTroops, ref IMission __result)
        {
            if (_inside || !InOpenWorld) return true;
            LastOpener = "OpenAlleyFightMission";
            _inside = true;
            try { return WorldAlleys.AlleyFightPrefix(scene, upgradeLevel, location, playerSideTroops, rivalSideTroops, ref __result); }
            finally { _inside = false; }
        }

        private static bool PrisonBreakPrefix(string scene, Location location, CharacterObject prisonerCharacter, ref IMission __result)
        {
            if (_inside || !InOpenWorld) return true;
            LastOpener = "OpenPrisonBreakMission";
            _inside = true;
            try { return WorldPrisonBreak.PrisonBreakPrefix(scene, location, prisonerCharacter, ref __result); }
            finally { _inside = false; }
        }

        // ---------------------------------------------------------------- duels

        /// <summary>(The arguments by position: the static and SandBox's implementation name them differently --
        /// talkToChar / duelCharacter.)</summary>
        private static bool DuelPrefix(object[] __args, ref IMission __result)
        {
            if (_inside || !InOpenWorld || __args == null || __args.Length < 7) return true;
            var talkToChar = __args[2] as CharacterObject;
            bool requireCivilianEquipment = __args[3] is bool civ && civ;
            var onDuelEnd = __args[5] as Action<CharacterObject>;
            float customAgentHealth = __args[6] is float hp ? hp : -1f;
            PocketDuel duel = PocketDuel.Instance;
            LastOpener = "OpenArenaDuelMission";
            if (duel == null) return true;
            _inside = true;
            try
            {
                if (!duel.TryBegin(Settlement.CurrentSettlement, talkToChar, requireCivilianEquipment, onDuelEnd, customAgentHealth)) return true;
                DuelsTaken++;
                __result = Mission.Current;
                return false;
            }
            finally
            {
                _inside = false;
            }
        }

        // ---------------------------------------------------------------- the cast's navigators

        /// <summary>A settlement character's AgentNavigator, as MissionAgentHandler.SpawnWanderingAgentWithInitialFrame makes
        /// it (quests walk their characters, make them follow, fight and flee through it), minus every behaviour that needs
        /// MissionAgentHandler (its prop index is not built in the world): walking, fleeing, the guards' stand and patrol,
        /// changing location. A town guard's StandGuardBehavior asks the null handler for its post on its first think --
        /// a NullReferenceException in the agents' AI tick, the game down (play:questscenes runs 2 and 3).</summary>
        /// <param name="handler">The visit's prop index for the character's location (People.UsablePoints): its behaviours
        /// are pointed at it and kept, so native's walking, sitting and guard posts run.</param>
        internal static void GiveNavigator(Agent agent, LocationCharacter lc, MissionAgentHandler handler = null)
        {
            try
            {
                var comp = agent.GetComponent<SandBox.CampaignAgentComponent>();
                if (comp == null || comp.AgentNavigator != null) return;
                SandBox.AgentNavigator nav = comp.CreateAgentNavigator(lc);
                lc.AddBehaviors?.Invoke(agent);
                if (handler == null || !People.UsablePoints.Inject(nav, handler)) StripHandlerBehaviours(nav, agent.Mission);
                Navigators++;
            }
            catch (Exception e)
            {
                if (NavigatorFailures++ < 5) Log.Info($"quests: {lc.Character?.Name}'s navigator failed: {e.GetType().Name}: {e.Message}");
            }
        }

        public static int Navigators, NavigatorFailures, BehavioursStripped;

        private static readonly Dictionary<Type, bool> NeedsHandler = new Dictionary<Type, bool>();

        /// <summary>Whether a behaviour type keeps a MissionAgentHandler (its own fields or a base class's).</summary>
        private static bool KeepsHandler(Type t)
        {
            if (NeedsHandler.TryGetValue(t, out bool v)) return v;
            v = false;
            for (Type x = t; x != null && x != typeof(object) && !v; x = x.BaseType)
                v = x.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                     .Any(f => f.FieldType == typeof(MissionAgentHandler));
            NeedsHandler[t] = v;
            return v;
        }

        /// <summary>Takes out every behaviour that keeps a MissionAgentHandler, when the mission has none (the world).</summary>
        private static void StripHandlerBehaviours(SandBox.AgentNavigator nav, Mission m)
        {
            if (m?.GetMissionBehavior<MissionAgentHandler>() != null) return;
            var groups = AccessTools.Field(typeof(SandBox.AgentNavigator), "_behaviorGroups")?.GetValue(nav) as List<SandBox.Missions.AgentBehaviors.AgentBehaviorGroup>;
            if (groups == null) return;
            foreach (SandBox.Missions.AgentBehaviors.AgentBehaviorGroup g in groups)
            {
                for (int i = g.Behaviors.Count - 1; i >= 0; i--)
                {
                    SandBox.Missions.AgentBehaviors.AgentBehavior b = g.Behaviors[i];
                    if (!KeepsHandler(b.GetType())) continue;
                    b.IsActive = false;
                    g.Behaviors.RemoveAt(i);
                    BehavioursStripped++;
                }
            }
        }

        // ---------------------------------------------------------------- the guard

        /// <summary>The guard runs after every other prefix: an opener another one already held in place (sieges, hideouts,
        /// the arena, conversations: __runOriginal false) is none of its business.</summary>
        private static void GuardPrefix(MethodBase __originalMethod, bool __runOriginal)
        {
            if (_inside || !InOpenWorld || !__runOriginal) return;
            GuardCalls++;
            string quests = string.Join(", ", Campaign.Current.QuestManager?.Quests?.Where(q => q.IsOngoing).Select(q => q.GetType().Name).Take(6) ?? Enumerable.Empty<string>());
            string caller = new System.Diagnostics.StackTrace(2, false).GetFrame(0)?.GetMethod() is MethodBase m ? $"{m.DeclaringType?.Name}.{m.Name}" : "?";
            string line = $"{__originalMethod.Name} from {caller} (quests: {(quests.Length > 0 ? quests : "none")})";
            LastOpener = __originalMethod.Name;
            if (GuardLog.Count < 50) GuardLog.Add(line);
            Log.Info($"quests: GUARD -- {line}: not in place, a mission scene of its own opens over the world");
        }

        // ---------------------------------------------------------------- tick: deferred calls, the menu pump

        private readonly Queue<Action> _deferred = new Queue<Action>();
        private bool _wasTalking;
        private int _blockedSeen;

        public void Defer(Action a) => _deferred.Enqueue(a);

        public override void OnMissionTick(float dt)
        {
            if (Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            NativeMenuAction.Tick();
            bool talking = Campaign.Current.ConversationManager.IsConversationInProgress;
            if (!talking)
            {
                int n = _deferred.Count;
                for (int i = 0; i < n; i++)
                {
                    try { _deferred.Dequeue()(); }
                    catch (Exception e) { Log.Info($"quests: a deferred step failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
                }
            }
            bool ended = _wasTalking && !talking;
            _wasTalking = talking;
            bool blocked = GameplayPatches.BlockedEndMissions != _blockedSeen;
            _blockedSeen = GameplayPatches.BlockedEndMissions;
            if (!(ended || blocked) || talking) return;
            Pump(blocked ? "a blocked EndMission" : "a talk ended");
        }

        /// <summary>A native town mission ending is when SetNextMenu / NextLocation are taken up: the menu runs again.</summary>
        private static void Pump(string why)
        {
            GameMenuManager gm = Campaign.Current.GameMenuManager;
            string next = gm.NextGameMenuId;
            Location nextLocation = gm.NextLocation;
            if (next == null && nextLocation == null) return;
            if (Settlement.CurrentSettlement == null && (next == "town" || next == "castle" || next == "village"))
            {
                // A visit's menu with no visit (the player has walked out): its init reads Settlement.CurrentSettlement.
                gm.SetNextMenu(null);
                Log.Info($"quests: menu pump after {why} -- {next} dropped: the player is in no settlement");
                return;
            }
            try
            {
                var menu = Campaign.Current.CurrentMenuContext;
                if (menu != null) menu.Refresh();   // HandleStates takes NextGameMenuId, else re-runs the current menu (PreInit: BeforeGameMenuOpened)
                else if (next != null) TaleWorlds.CampaignSystem.GameMenus.GameMenu.ActivateGameMenu(next);
                if (gm.NextLocation != null && gm.NextLocation == nextLocation) gm.NextLocation = null;   // nothing will open it
                Pumped++;
                Log.Info($"quests: menu pump after {why} -- next menu {next ?? "none"}, next location {nextLocation?.StringId ?? "none"}; menu now {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
            }
            catch (Exception e)
            {
                Log.Info($"quests: menu pump failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }
    }
}
