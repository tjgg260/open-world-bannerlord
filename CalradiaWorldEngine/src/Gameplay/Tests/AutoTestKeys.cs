using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:keys (controls pass, 2026-10-20): the native controls through the real key path -- SimInput stands in for
        /// the keyboard and the pad, by each control's own binding. Keyboard: walk, jump, crouch, walk toggle, weapon
        /// away and back, attack, block, the map-bar screens (inventory, party, character, clan, quests, encyclopedia) and
        /// Esc out of them, the escape menu, the order keys, our world map (M) and rest (T). Pad: the stick walks, the
        /// jump, and the order menu as the user drives it -- L1 held, then the face buttons (playtest round 2: "X and
        /// circle do nothing"), each press logged with what it did.
        /// </summary>
        private IEnumerable<float> KeysTest()
        {
            SimInput sim = SimInput.Install();
            Check(sim != null, "simulated input installed over the game's input manager");
            if (sim == null) yield break;
            foreach (float w in KeysKeyboard(sim)) yield return w;
            foreach (float w in KeysPad(sim)) yield return w;
            sim.ReleaseAll();
            sim.Gamepad = false; sim.KeyboardMouse = true;
            yield return 0.5f;
            SimInput.Uninstall();
            // Back on the horse the test took the player off (play:controls after it wants him mounted).
            Agent me = _world.MainAgent;
            if (_keysHorse != null && _keysHorse.IsActive() && me != null && !me.HasMount)
            {
                _keysHorse.TeleportToPosition(Ground(me.Position.AsVec2 + new Vec2(1.5f, 0f)));
                yield return 0.5f;
                MountTrace.AtFocusCheck(() => _world.OnAgentInteraction(me, _keysHorse, -1));
                for (int i = 0; i < 8 && !me.HasMount; i++) yield return 0.5f;
                Record($"  back on the horse: {me.HasMount}");
            }
            Check(WorldRunning(), "world running");
        }

        /// <summary>play:keysprobe (2026-10-21; the user's rule: test only what changed): the two open controls alone. Crouch (Z)
        /// on foot, standing still, with the engine's own IsCrouchingAllowed, its native address and the agent state it may
        /// read; and J, frame by frame -- the top screen and which of the quests screen's three closers reads released.</summary>
        private static readonly List<string> _questPops = new List<string>();
        private static bool _questPopPatched;

        private static void QuestStatePrefix(System.Reflection.MethodBase __originalMethod)
        {
            if (!(Game.Current?.GameStateManager?.ActiveState is QuestsState) || _questPops.Count >= 6) return;
            _questPops.Add(__originalMethod.Name + " <- " + string.Join(" < ", new System.Diagnostics.StackTrace(2, false).GetFrames()?.Take(10)
                .Select(f => $"{f.GetMethod()?.DeclaringType?.Name}.{f.GetMethod()?.Name}") ?? Enumerable.Empty<string>()));
        }

        private IEnumerable<float> KeysProbeTest()
        {
            SimInput sim = SimInput.Install();
            if (sim == null) { Fail("simulated input not installed"); yield break; }
            sim.Gamepad = false; sim.KeyboardMouse = true;
            Agent me = _world.MainAgent;
            if (me == null) { Fail("no player agent"); yield break; }
            Agent horse = me.MountAgent;
            if (me.HasMount) { foreach (float w in MountTrace.Dismount(me, Record)) yield return w; me = _world.MainAgent; }
            yield return 2f;

            bool Crouched() => (((int)me.GetScriptedFlags()) & 0x200) != 0 || me.CrouchMode;
            bool allowed = me.IsCrouchingAllowed();
            string state = $"allowed {allowed}, actions {me.GetCurrentAction(0).GetName()} / {me.GetCurrentAction(1).GetName()}, monster {me.Monster?.StringId}, " +
                $"flags {me.GetAgentFlags()}, scripted {me.GetScriptedFlags()}, in water {me.IsInWater()}, mission mode {_world.Mode}, " +
                AutoTestNative.NativeRvas("ManagedCallbacks.ScriptingInterfaceOfIMBAgent", "call_IsCrouchingAllowedDelegate", "call_GetCrouchModeDelegate", "call_SetCrouchModeDelegate");
            bool c0 = Crouched();
            sim.Press(Bound(Combat, 15, false), 2);
            yield return 0.6f;
            bool c1 = Crouched();
            if (c1 != c0) { sim.Press(Bound(Combat, 15, false), 2); yield return 0.6f; }
            Check(c1 != c0, $"crouch ({Bound(Combat, 15, false)}): {c0} -> {c1} ({state})");

            // Who closes it: the call stack of any PopState / CleanAndPushState / PushState while the quests state is up
            // (run 20261021_164233: up one frame with either movie, none of its own closers read released).
            _questPops.Clear();
            if (!_questPopPatched)
            {
                _questPopPatched = true;
                var h = new Harmony("calradiaworldengine.keysprobe");
                var pre = new HarmonyMethod(typeof(AutoTestPlay), nameof(QuestStatePrefix));
                foreach (var m in AccessTools.GetDeclaredMethods(typeof(GameStateManager)))
                    if (m.Name == "PopState" || m.Name == "CleanAndPushState" || m.Name == "PushState" || m.Name == "CleanStates")
                        h.Patch(m, prefix: pre);
            }
            // J twice: the quest scroll (quest_style=scroll, the default), then native's own movie -- the screen shut in its
            // first frame (run 20261021_150045), before J's release, so the closers or the scroll movie itself.
            InputKey j = Bound(Panels, 42, false);
            GameStateManager gsm = Game.Current.GameStateManager;
            string style0 = BattleSettings.QuestStyle;
            foreach (string style in new[] { "scroll", "native" })
            {
                BattleSettings.Override("quest_style", style);
                sim.Press(j, 2);
                string frames = "";
                bool open = false;
                for (int i = 0; i < 12; i++)
                {
                    yield return 0.01f;
                    TaleWorlds.ScreenSystem.ScreenBase top = TaleWorlds.ScreenSystem.ScreenManager.TopScreen;
                    frames += top?.GetType().Name.Replace("Gauntlet", "").Replace("Screen", "");
                    Type questsScreen = AccessTools.TypeByName("SandBox.GauntletUI.GauntletQuestsScreen");
                    if (top != null && questsScreen != null && questsScreen.IsInstanceOfType(top) &&
                        AccessTools.Field(questsScreen, "_gauntletLayer")?.GetValue(top) is TaleWorlds.ScreenSystem.ScreenLayer ql)
                        frames += $"[exit {(ql.Input.IsHotKeyReleased("Exit") ? 1 : 0)} confirm {(ql.Input.IsHotKeyReleased("Confirm") ? 1 : 0)} key {(ql.Input.IsGameKeyReleased(42) ? 1 : 0)} down {(ql.Input.IsGameKeyDown(42) ? 1 : 0)} focus {(ql.IsFocusLayer ? 1 : 0)}]";
                    frames += " ";
                }
                for (int i = 0; i < 8 && !open; i++) { yield return 0.25f; open = gsm.ActiveState is QuestsState; }
                Record($"  J ({style}) per frame: {frames}");
                Check(open, $"quests by its key ({j}, {style} movie): open 2 s on {open}");
                if (gsm.ActiveState is QuestsState) gsm.PopState();
                yield return 1.5f;
            }
            BattleSettings.Override("quest_style", style0);
            foreach (string pop in _questPops) Record("  quests state left by: " + pop);

            sim.ReleaseAll();
            SimInput.Uninstall();
            if (horse != null && horse.IsActive() && !me.HasMount)
            {
                horse.TeleportToPosition(Ground(me.Position.AsVec2 + new Vec2(1.5f, 0f)));
                yield return 0.5f;
                MountTrace.AtFocusCheck(() => _world.OnAgentInteraction(me, horse, -1));
                for (int i = 0; i < 8 && !me.HasMount; i++) yield return 0.5f;
            }
            Check(WorldRunning(), "world running");
        }

        /// <summary>play:keyn (perf probe, 2026-10-21): only the encyclopedia's key, pressed from the world and closed again -- an
        /// 11.3 s frame and a ~460 MB managed burst followed it in run 20261021_002713 (with "hangms:3000 hangduring:play_test").
        /// (2026-11-01: that "frame" was the Esc menu up, the mission's clock not ticking under it, now measured by the application
        /// tick; a like burst in run 20261101_104309 is the autosave at the rest test, 1.8 s, gen0 114.)</summary>
        private IEnumerable<float> KeyNTest()
        {
            SimInput sim = SimInput.Install();
            if (sim == null) { Fail("simulated input not installed"); yield break; }
            var esc = _world.GetMissionBehavior<TaleWorlds.MountAndBlade.View.MissionViews.MissionEscapeMenuView>();
            if (esc?.IsActive == true) esc.OnEscape();
            yield return 1f;
            InputKey key = Bound(Panels, 39, false);
            CampaignTicker.TestWorstWallMs = 0;
            sim.Press(key, 2);
            bool open = false;
            for (int i = 0; i < 40 && !open; i++) { yield return 0.25f; open = SandBox.View.Map.MapScreen.Instance?.EncyclopediaScreenManager?.IsEncyclopediaOpen == true; }
            Record($"  encyclopedia by its key ({key}): opened {open}; worst frame so far {CampaignTicker.TestWorstWallMs:F0} ms");
            yield return 3f;
            if (SandBox.View.Map.MapScreen.Instance?.EncyclopediaScreenManager?.IsEncyclopediaOpen == true) SandBox.View.Map.MapScreen.Instance.EncyclopediaScreenManager.CloseEncyclopedia();
            yield return 20f;   // (the burst came 14 s on)
            Check(open, $"encyclopedia by its key ({key}): opened {open}; worst frame {CampaignTicker.TestWorstWallMs:F0} ms over the 25 s");
            // As in run 20261021_002713: N with the escape menu up (the 11.3 s frame).
            sim.Press(InputKey.Escape, 2);
            for (int i = 0; i < 12 && esc?.IsActive != true; i++) yield return 0.25f;
            CampaignTicker.TestWorstWallMs = 0;
            sim.Press(key, 2);
            yield return 3f;
            Record($"  N with the escape menu up ({esc?.IsActive}): encyclopedia {SandBox.View.Map.MapScreen.Instance?.EncyclopediaScreenManager?.IsEncyclopediaOpen}; worst frame {CampaignTicker.TestWorstWallMs:F0} ms");
            if (SandBox.View.Map.MapScreen.Instance?.EncyclopediaScreenManager?.IsEncyclopediaOpen == true) SandBox.View.Map.MapScreen.Instance.EncyclopediaScreenManager.CloseEncyclopedia();
            if (esc?.IsActive == true) esc.OnEscape();
            yield return 20f;
            Record($"  20 s on: worst frame {CampaignTicker.TestWorstWallMs:F0} ms");
            SimInput.Uninstall();
        }

        /// <summary>The map-bar screens, each by its key (id in GenericCampaignPanelsGameKeyCategory).</summary>
        private static (string Name, int Id, Func<bool> IsOpen)[] MapBarScreens(GameStateManager gsm) => new (string Name, int Id, Func<bool> IsOpen)[]
        {
            ("inventory", 38, () => gsm.ActiveState is InventoryState),
            ("party", 43, () => gsm.ActiveState is PartyState),
            ("character", 37, () => gsm.ActiveState is CharacterDeveloperState),
            ("clan", 41, () => gsm.ActiveState is ClanState),
            ("quests", 42, () => gsm.ActiveState is QuestsState),
            ("encyclopedia", 39, () => SandBox.View.Map.MapScreen.Instance?.EncyclopediaScreenManager?.IsEncyclopediaOpen == true),
        };

        private static void CloseMapBarScreen(GameStateManager gsm)
        {
            if (SandBox.View.Map.MapScreen.Instance?.EncyclopediaScreenManager?.IsEncyclopediaOpen == true) SandBox.View.Map.MapScreen.Instance.EncyclopediaScreenManager.CloseEncyclopedia();
            else if (gsm.ActiveState is InventoryState) Helpers.InventoryScreenHelper.CloseScreen(true);
            else if (gsm.ActiveState is PartyState) Helpers.PartyScreenHelper.CloseScreen(false, true);
            else if (!(gsm.ActiveState is MissionState)) gsm.PopState();
        }

        private static InputKey Bound(string category, int id, bool pad)
        {
            GameKey k = HotKeyManager.GetCategory(category)?.GetGameKey(id);
            return (pad ? k?.ControllerKey?.InputKey : k?.KeyboardKey?.InputKey) ?? InputKey.Invalid;
        }

        private const string Combat = "CombatHotKeyCategory", Panels = "GenericCampaignPanelsGameKeyCategory", Orders = "MissionOrderHotkeyCategory";

        private Agent _keysHorse;

        private IEnumerable<float> KeysKeyboard(SimInput sim)
        {
            Agent me = _world.MainAgent;
            if (me == null) { Fail("no player agent"); yield break; }
            _keysHorse = me.MountAgent;
            if (me.HasMount) { foreach (float w in MountTrace.Dismount(me, Record)) yield return w; me = _world.MainAgent; }
            sim.Gamepad = false; sim.KeyboardMouse = true;

            // Walking: W held 2 s.
            Vec3 p0 = me.Position;
            sim.Press(InputKey.W, 120);
            yield return 2.2f;
            float walked = (me.Position.AsVec2 - p0.AsVec2).Length;
            Check(walked > 2f, $"W held 2 s: the player walked {walked:F1} m");

            // Jump (standing still first: walked into something, native's hit-object action takes no jump).
            yield return 1.2f;
            float z0 = me.Position.z, zTop = z0;
            string before0 = me.GetCurrentAction(0).GetName(), jumpAct = before0;
            sim.Press(Bound(Combat, 14, false), 2);
            for (int i = 0; i < 20; i++)
            {
                yield return 0.05f;
                zTop = Math.Max(zTop, me.Position.z);
                string n = me.GetCurrentAction(0).GetName();
                if (n.Contains("jump")) jumpAct = n;
            }
            Check(zTop > z0 + 0.15f || jumpAct.Contains("jump"), $"jump ({Bound(Combat, 14, false)}): up {zTop - z0:F2} m (action {before0} -> {jumpAct})");
            yield return 1f;

            // Crouch, twice; walk mode, twice.
            bool Crouched() => (((int)me.GetScriptedFlags()) & 0x200) != 0 || me.CrouchMode;   // (native crouches by the scripted flag 0x200)
            // (Native's IsCrouchingAllowed is the engine's own; run 20261021_063950 had it False 1 s after the jump.)
            float waitedCrouch = 0f;
            while (!me.IsCrouchingAllowed() && waitedCrouch < 4f) { yield return 0.25f; waitedCrouch += 0.25f; }
            string crouchState = $"allowed {me.IsCrouchingAllowed()} after {waitedCrouch:F2} s, actions {me.GetCurrentAction(0).GetName()} / {me.GetCurrentAction(1).GetName()}";
            if (!me.IsCrouchingAllowed())
                // (For the offline read of the engine's own test: its address, and what it might read.)
                crouchState += $"; monster {me.Monster?.StringId}, flags {me.GetAgentFlags()}, scripted {me.GetScriptedFlags()}, in water {me.IsInWater()}, mission mode {_world.Mode}, " +
                    AutoTestNative.NativeRvas("ManagedCallbacks.ScriptingInterfaceOfIMBAgent", "call_IsCrouchingAllowedDelegate", "call_GetCrouchModeDelegate", "call_SetCrouchModeDelegate");
            bool c0 = Crouched();
            sim.Press(Bound(Combat, 15, false), 2);
            yield return 0.6f;
            bool c1 = Crouched();
            sim.Press(Bound(Combat, 15, false), 2);
            yield return 0.6f;
            Check(c1 != c0 && Crouched() == c0, $"crouch ({Bound(Combat, 15, false)}): {c0} -> {c1} -> {Crouched()} (pad active {Input.IsGamepadActive}, crouching {crouchState}, mounted {me.HasMount})");
            bool w0 = me.WalkMode;
            sim.Press(Bound(Combat, 30, false), 2);
            yield return 0.6f;
            bool w1 = me.WalkMode;
            sim.Press(Bound(Combat, 30, false), 2);
            yield return 0.6f;
            Check(w1 != w0 && me.WalkMode == w0, $"walk toggle ({Bound(Combat, 30, false)}): {w0} -> {w1} -> {me.WalkMode}");

            // Weapon away and back (ToggleWeaponMode), then attack and block.
            EquipmentIndex wield0 = me.GetPrimaryWieldedItemIndex();
            if (wield0 == EquipmentIndex.None) { me.WieldInitialWeapons(); yield return 1f; wield0 = me.GetPrimaryWieldedItemIndex(); }
            string upper0 = me.GetCurrentAction(1).GetName(), upperSeen = upper0;
            var sceneInput = (TaleWorlds.ScreenSystem.ScreenManager.TopScreen as TaleWorlds.MountAndBlade.View.Screens.MissionScreen)?.SceneLayer?.Input;
            sim.Press(Bound(Combat, 23, false), 2);   // SheathWeapon (ToggleWeaponMode, 17, is the alternative grip)
            string keySeen = "";   // per frame, as the mission's input reads it: P pressed, D down, W a wield key (11/12/18-21) pressed too
            for (int i = 0; i < 4; i++)
            {
                yield return 0.01f;
                if (sceneInput == null) { keySeen = "no scene layer input"; break; }
                bool wield = sceneInput.IsGameKeyPressed(11) || sceneInput.IsGameKeyPressed(12) || sceneInput.IsGameKeyPressed(18) || sceneInput.IsGameKeyPressed(19) || sceneInput.IsGameKeyPressed(20) || sceneInput.IsGameKeyPressed(21);
                keySeen += (sceneInput.IsGameKeyPressed(23) ? "P" : "-") + (sceneInput.IsGameKeyDown(23) ? "D" : "-") + (wield ? "W" : "") + " ";
            }
            for (int i = 0; i < 30; i++) { yield return 0.05f; string n = me.GetCurrentAction(1).GetName(); if (n != upper0) upperSeen = n; }
            EquipmentIndex wield1 = me.GetPrimaryWieldedItemIndex();
            if (wield1 != EquipmentIndex.None)
            {
                // Key or agent? The same call native makes for the key, made directly.
                me.TryToSheathWeaponInHand(Agent.HandIndex.MainHand, Agent.WeaponWieldActionType.WithAnimation);
                yield return 1.5f;
                Record($"  sheathe by key left {wield1} wielded (upper body {upper0} -> {upperSeen}, weapon {me.WieldedWeapon.Item?.StringId}, the key per frame: {keySeen}, radial menu {(TaleWorlds.ScreenSystem.ScreenManager.TopScreen as TaleWorlds.MountAndBlade.View.Screens.MissionScreen)?.IsRadialMenuActive}, order menu {_world.IsOrderMenuOpen}); native's own call TryToSheathWeaponInHand: {me.GetPrimaryWieldedItemIndex()}");
                if (me.GetPrimaryWieldedItemIndex() == EquipmentIndex.None) { me.WieldInitialWeapons(); yield return 1.5f; }
            }
            sim.Press(Bound(Combat, 18, false), 2);   // EquipWeapon1
            yield return 1.5f;
            EquipmentIndex wield2 = me.GetPrimaryWieldedItemIndex();
            Check(wield1 == EquipmentIndex.None && wield2 != EquipmentIndex.None, $"weapon away ({Bound(Combat, 23, false)}) and back ({Bound(Combat, 18, false)}): {wield0} -> {wield1} -> {wield2}");
            string a1 = me.GetCurrentAction(1).GetName();
            sim.Press(Bound(Combat, 9, false), 12);
            string seen = a1;
            for (int i = 0; i < 16; i++) { yield return 0.05f; string n = me.GetCurrentAction(1).GetName(); if (n != a1) seen = n; }
            Check(seen != a1, $"attack ({Bound(Combat, 9, false)}): upper body {a1} -> {seen}");
            yield return 1f;
            a1 = me.GetCurrentAction(1).GetName();
            sim.Press(Bound(Combat, 10, false), 40);
            seen = a1;
            for (int i = 0; i < 16; i++) { yield return 0.05f; string n = me.GetCurrentAction(1).GetName(); if (n != a1) seen = n; }
            Check(seen != a1, $"block held ({Bound(Combat, 10, false)}): upper body {a1} -> {seen} ({me.GetCurrentActionType(1)})");
            sim.ReleaseAll();
            yield return 1f;

            // The map-bar screens, each by its key, and Esc back to the world.
            GameStateManager gsm = Game.Current.GameStateManager;
            foreach (var sc in MapBarScreens(gsm))
            {
                InputKey key = Bound(Panels, sc.Id, false);
                CampaignTicker.TestWorstWallMs = 0;   // (the open and the close, by wall clock: native's GC.Collect on each was 2.35 s)
                var escMenu = _world.GetMissionBehavior<TaleWorlds.MountAndBlade.View.MissionViews.MissionEscapeMenuView>();
                string state = $"state {gsm.ActiveState?.GetType().Name}, escape menu {escMenu?.IsActive}, quests allowed {_world.IsQuestScreenAccessAllowed}, encyclopedia allowed {_world.IsEncyclopediaWindowAccessAllowed}";
                sim.Press(key, 2);
                bool open = false;
                for (int i = 0; i < 20 && !open; i++) { yield return 0.25f; open = sc.IsOpen(); }
                if (!open)
                {
                    Record($"  {sc.Name} ({key}) did not open: before the press {state}; layers {Layers()} -- once more");
                    sim.Press(key, 3);
                    // Frame by frame: the top screen, and (the quests screen) which of its three closers reads released --
                    // GauntletQuestsScreen.OnFrameTick shuts on Exit, Confirm or its own key released.
                    string frames = "";
                    for (int i = 0; i < 12; i++)
                    {
                        yield return 0.01f;
                        TaleWorlds.ScreenSystem.ScreenBase topScreen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen;
                        frames += topScreen?.GetType().Name.Replace("Gauntlet", "").Replace("Screen", "");
                        Type questsScreen = AccessTools.TypeByName("SandBox.GauntletUI.GauntletQuestsScreen");   // (War Sails shows a subclass of it)
                        if (topScreen != null && questsScreen != null && questsScreen.IsInstanceOfType(topScreen) &&
                            AccessTools.Field(questsScreen, "_gauntletLayer")?.GetValue(topScreen) is TaleWorlds.ScreenSystem.ScreenLayer ql)
                            frames += $"[exit {(ql.Input.IsHotKeyReleased("Exit") ? 1 : 0)} confirm {(ql.Input.IsHotKeyReleased("Confirm") ? 1 : 0)} key {(ql.Input.IsGameKeyReleased(sc.Id) ? 1 : 0)} down {(ql.Input.IsGameKeyDown(sc.Id) ? 1 : 0)} focus {(ql.IsFocusLayer ? 1 : 0)}]";
                        frames += " ";
                    }
                    Record($"  {sc.Name} once more, per frame: {frames}");
                    for (int i = 0; i < 20 && !open; i++) { yield return 0.25f; open = sc.IsOpen(); }
                }
                string top = gsm.ActiveState?.GetType().Name;
                // Esc only when a screen is up: with none it opens the escape menu, whose layer then takes the next screen's key
                // (run 20261101_104309: J failed, so Esc opened the menu, so N "never opened", and the mission's frame clock read
                // the 11.9 s the menu stayed up as one frame).
                bool shut = !sc.IsOpen() && gsm.ActiveState is MissionState;
                if (!shut) sim.Press(InputKey.Escape, 2);
                for (int i = 0; i < 12 && !shut; i++) { yield return 0.25f; shut = !sc.IsOpen() && gsm.ActiveState is MissionState; }
                if (!shut)
                {
                    // (Out the way play:screens closes them, so the next one is tried from the world.)
                    CloseMapBarScreen(gsm);
                    yield return 2f;
                }
                if (escMenu?.IsActive == true) { Record($"  the escape menu is up after {sc.Name}: closed"); escMenu.OnEscape(); yield return 0.5f; }
                Check(open && shut, $"{sc.Name} by its key ({key}): opened {open} ({top}), Esc back to the world {shut}; worst frame {CampaignTicker.TestWorstWallMs:F0} ms");
                if (sc.Name == "inventory" || sc.Name == "party") Check(CampaignTicker.TestWorstWallMs < 1000, $"  no frame over 1 s opening and closing the {sc.Name} ({CampaignTicker.TestWorstWallMs:F0} ms)");
                yield return 1f;
            }

            // The escape menu: Esc in the world, Esc again.
            var esc = _world.GetMissionBehavior<TaleWorlds.MountAndBlade.View.MissionViews.MissionEscapeMenuView>();
            sim.Press(InputKey.Escape, 2);
            bool escOpen = false;
            for (int i = 0; i < 12 && !escOpen; i++) { yield return 0.25f; escOpen = esc?.IsActive == true; }
            sim.Press(InputKey.Escape, 2);
            bool escShut = false;
            for (int i = 0; i < 12 && !escShut; i++) { yield return 0.25f; escShut = esc?.IsActive != true; }
            if (!escShut && esc != null) esc.OnEscape();
            Check(escOpen && escShut, $"escape menu: Esc opens it {escOpen}, Esc shuts it {escShut}");
            yield return 1f;

            // The order keys: F1 brings up the order menu with its first set.
            foreach (float w in EnsureFormation()) yield return w;
            object vm = OrderVM(out MissionBehavior ui);
            if (vm != null)
            {
                sim.Press(Bound(Orders, 69, false), 2);
                yield return 0.6f;
                bool shown = (bool)AccessTools.Property(vm.GetType(), "IsToggleOrderShown").GetValue(vm);
                object set = AccessTools.Property(vm.GetType(), "SelectedOrderSet")?.GetValue(vm);
                Check(shown, $"order key {Bound(Orders, 69, false)}: the order menu {(shown ? "up" : "NOT up")}, set {SetName(set)}");
                sim.Press(InputKey.Escape, 2);
                yield return 0.6f;
                if ((bool)AccessTools.Property(vm.GetType(), "IsToggleOrderShown").GetValue(vm)) AccessTools.Method(vm.GetType(), "TryCloseToggleOrder").Invoke(vm, new object[] { false });
                yield return 0.5f;
            }

            // Ours: M the world map (M again shuts it), T rest where the player stands.
            var map = _world.GetMissionBehavior<WorldMap.WorldMapView>();
            sim.Press(InputKey.M, 2);
            bool mapOpen = false;
            for (int i = 0; i < 12 && !mapOpen; i++) { yield return 0.25f; mapOpen = map?.IsOpen == true; }
            sim.Press(InputKey.M, 2);
            bool mapShut = false;
            for (int i = 0; i < 12 && !mapShut; i++) { yield return 0.25f; mapShut = map?.IsOpen != true; }
            Check(mapOpen && mapShut, $"world map: M opens it {mapOpen}, M shuts it {mapShut}");
            sim.Press(Pacing.CampRest.RestKey, 2);
            yield return 1.5f;
            string restMenu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            Check(restMenu != null || Pacing.CampRest.LastRefusal != null, $"rest key ({Pacing.CampRest.RestKey}): menu {restMenu ?? "none"}{(Pacing.CampRest.LastRefusal != null ? ", refused: " + Pacing.CampRest.LastRefusal : "")}");
            foreach (float w in Settle()) yield return w;
        }

        private IEnumerable<float> KeysPad(SimInput sim)
        {
            Agent me = _world.MainAgent;
            if (me == null) yield break;
            sim.Gamepad = true; sim.KeyboardMouse = false;
            yield return 0.5f;
            Check(Input.IsGamepadActive, $"the game sees a pad (gamepad active {Input.IsGamepadActive})");

            // The left stick walks.
            Vec3 p0 = me.Position;
            sim.Stick(InputKey.ControllerLStick, new Vec2(0f, 1f));
            yield return 2.2f;
            sim.Stick(InputKey.ControllerLStick, Vec2.Zero);
            float walked = (me.Position.AsVec2 - p0.AsVec2).Length;
            Check(walked > 2f, $"left stick held 2 s: the player walked {walked:F1} m");

            // The order menu, as on the pad: L1 held, then the face buttons. Each press: the set shown, then what it ran.
            foreach (float w in EnsureFormation()) yield return w;
            object vm = OrderVM(out MissionBehavior ui);
            if (vm == null) { Fail("no order view"); yield break; }
            InputKey l1 = Bound(Orders, 87, true);
            sim.Press(l1, 600);   // held through the presses
            bool shown = false;
            for (int i = 0; i < 12 && !shown; i++) { yield return 0.25f; shown = (bool)AccessTools.Property(vm.GetType(), "IsToggleOrderShown").GetValue(vm); }
            Check(shown, $"L1 ({l1}) held: the order menu {(shown ? "up" : "NOT up")}");
            Record($"  layers with the pad's order menu up (top first): {Layers()}");
            var face = new (string Name, int Id)[] { ("square / X(Xbox)", 69), ("cross / A", 70), ("circle / B", 71), ("triangle / Y", 72) };
            foreach (var f in face)
            {
                InputKey b = Bound(Orders, f.Id, true);
                string before = FormationOrders();
                sim.Press(b, 2);
                yield return 0.6f;
                object set = AccessTools.Property(vm.GetType(), "SelectedOrderSet")?.GetValue(vm);
                bool still = (bool)AccessTools.Property(vm.GetType(), "IsToggleOrderShown").GetValue(vm);
                Record($"  pad {f.Name} ({b}) in the order menu: set now {SetName(set)}, menu up {still}, orders {before} -> {FormationOrders()}");
                // Back out of the set (circle is native's "back" inside a set), so the next button starts from the top.
                if (set != null) { AccessTools.Method(set.GetType(), "ExecuteDeSelect")?.Invoke(set, null); yield return 0.3f; }
            }
            // Cross twice: a set, then its first order -- the order given.
            {
                InputKey b = Bound(Orders, 70, true);
                string before = FormationOrders();
                sim.Press(b, 2);
                yield return 0.6f;
                object set = AccessTools.Property(vm.GetType(), "SelectedOrderSet")?.GetValue(vm);
                sim.Press(b, 2);
                yield return 0.8f;
                string after = FormationOrders();
                Check(set != null && after != before, $"pad cross twice: set {SetName(set)}, then its first order -- orders {before} -> {after}");
            }
            sim.Release(l1);
            yield return 0.6f;
            bool closed = !(bool)AccessTools.Property(vm.GetType(), "IsToggleOrderShown").GetValue(vm);
            Check(closed, $"L1 let go: the order menu closes ({closed})");
            if (!closed) AccessTools.Method(vm.GetType(), "TryCloseToggleOrder").Invoke(vm, new object[] { false });
            sim.Gamepad = false; sim.KeyboardMouse = true;
            yield return 0.5f;
        }

        private IEnumerable<float> EnsureFormation()
        {
            if (_world.PlayerTeam.FormationsIncludingEmpty.Any(f => f.CountOfUnits > 0)) yield break;
            MobileParty.MainParty.MemberRoster.AddToCounts(Hero.MainHero.Culture.BasicTroop, 6);
            yield return 8f;
        }

        private object OrderVM(out MissionBehavior ui)
        {
            ui = _world.MissionBehaviors.FirstOrDefault(b => b.GetType().Name == "MissionGauntletSingleplayerOrderUIHandler");
            return ui == null ? null : AccessTools.Field(ui.GetType(), "_dataSource")?.GetValue(ui);
        }

        private static string SetName(object set) => set == null ? "none" : AccessTools.Property(set.GetType(), "TitleText")?.GetValue(set)?.ToString() ?? set.GetType().Name;

        private string FormationOrders() => string.Join(", ", _world.PlayerTeam.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0)
            .Select(f => $"{f.FormationIndex} {f.GetReadonlyMovementOrderReference().OrderEnum}/{f.ArrangementOrder.OrderEnum}"));

        private static string Layers() => string.Join(", ", TaleWorlds.ScreenSystem.ScreenManager.SortedLayers.AsEnumerable().Reverse()
            .Where(l => l != null && l.IsActive).Select(l => $"{l.Name}{(l.IsHitThisFrame ? " HIT" : "")}{(l.IsFocusLayer ? " focus" : "")}"));
    }
}
