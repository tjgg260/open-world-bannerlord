using System;
using System.Reflection;
using SandBox.View.Map;
using SandBox.ViewModelCollection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.ViewModelCollection.Scoreboard;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// The battle simulation ("Send troops") over the open world: the map's own scoreboard (SPScoreboardVM in the
    /// "SPScoreboard" movie, built by the map screen's CreateSimulationScoreboardDatasource -- War Sails' naval one when
    /// the DLC is loaded) on the mission screen, as GauntletMapBattleSimulationView shows it on the map. The simulation
    /// itself is ticked by OpenWorldCampaignContext (MapState.OnTick's job); its "Done" ends it as on the map
    /// (BattleSimulation.OnFinished -> the encounter menu, MapState.EndBattleSimulation).
    /// </summary>
    public class SimulationView : MissionView
    {
        public static SimulationView Instance { get; private set; }

        public SPScoreboardVM Scoreboard { get; private set; }
        public int Shown { get; private set; }
        private GauntletLayer _layer;

        private static readonly MethodInfo CreateDatasource = typeof(MapScreen).GetMethod("CreateSimulationScoreboardDatasource", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo SimulationField = typeof(MapState).GetField("_battleSimulation", BindingFlags.Instance | BindingFlags.NonPublic);

        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            Instance = this;
        }

        public override void OnMissionScreenFinalize()
        {
            Close();
            if (Instance == this) Instance = null;
            base.OnMissionScreenFinalize();
        }

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            MapState map = Game.Current?.GameStateManager.LastOrDefault<MapState>();
            // Finished and handed on (BattleSimulation.OnFinished opened the encounter menu: "Done" was pressed, or the
            // scoreboard finished it): the simulation is over -- ended here if nothing else ended it, as the map
            // screen's scoreboard does with releaseSimulationSources.
            if (map != null && map.IsSimulationActive && SimulationField?.GetValue(map) is BattleSimulation done && done.IsSimulationFinished &&
                Campaign.Current?.CurrentMenuContext?.GameMenu?.StringId == "encounter")
            {
                Log.Info("simulation: finished and the encounter menu is up -- ending the simulation");
                map.EndBattleSimulation();
            }
            bool active = map != null && map.IsSimulationActive;
            if (active && Scoreboard == null && !_openFailed)
            {
                try
                {
                    Open(map);
                }
                catch (Exception e)
                {
                    // Without the scoreboard the simulation still ends: OpenWorldCampaignContext finishes it headless.
                    _openFailed = true;
                    Log.Info($"simulation: the scoreboard could not be shown ({e.GetType().Name}: {e.Message}) -- the simulation ends on its own");
                    try { Close(); } catch (Exception) { Scoreboard = null; _layer = null; }
                }
            }
            if (!active)
            {
                _openFailed = false;
                if (Scoreboard != null) Close();   // (an else-if after the line above never ran: the scoreboard stayed up)
            }
            if (Scoreboard == null || _layer == null)
            {
                return;
            }
            try
            {
                Scoreboard.Tick(dt);
            }
            catch (Exception e)
            {
                // A scoreboard whose encounter went away under it (a native VM, ticked every frame): closed, and the
                // simulation ended, rather than an exception every frame out of the mission screen.
                Log.Info($"simulation: the scoreboard failed ({e.GetType().Name}: {e.Message}) -- closed, the simulation ended");
                try { Close(); } catch (Exception) { Scoreboard = null; _layer = null; }
                try { if (map != null && map.IsSimulationActive) map.EndBattleSimulation(); } catch (Exception) { }
                return;
            }
            if (!Scoreboard.IsOver && _layer.Input.IsHotKeyReleased("ToggleFastForward"))
            {
                Scoreboard.IsFastForwarding = !Scoreboard.IsFastForwarding;
                Scoreboard.ExecuteFastForwardAction();
            }
            else if (!Scoreboard.IsOver && Scoreboard.IsSimulation && Scoreboard.ShowScoreboard && _layer.Input.IsHotKeyReleased("TogglePause"))
            {
                Scoreboard.IsPaused = !Scoreboard.IsPaused;
                Scoreboard.ExecutePauseSimulationAction();
            }
            else if (Scoreboard.IsOver && Scoreboard.ShowScoreboard && _layer.Input.IsHotKeyPressed("Confirm"))
            {
                Scoreboard.ExecuteQuitAction();
            }
        }

        private void Open(MapState map)
        {
            var sim = SimulationField?.GetValue(map) as BattleSimulation;
            if (sim == null || MapScreen.Instance == null || CreateDatasource == null)
            {
                return;
            }
            Scoreboard = (SPScoreboardVM)CreateDatasource.Invoke(MapScreen.Instance, new object[] { sim });
            Scoreboard.Initialize(null, null, map.EndBattleSimulation, null);
            Scoreboard.SetShortcuts(new ScoreboardHotkeys
            {
                ShowMouseHotkey = null,
                ShowScoreboardHotkey = null,
                DoneInputKey = HotKeyManager.GetCategory("GenericPanelGameKeyCategory").GetHotKey("Confirm"),
                FastForwardKey = HotKeyManager.GetCategory("ScoreboardHotKeyCategory").GetHotKey("ToggleFastForward"),
                PauseInputKey = HotKeyManager.GetCategory("ScoreboardHotKeyCategory").GetHotKey("TogglePause"),
            });
            _layer = new GauntletLayer("MapBattleSimulation", 101, false);
            _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
            _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("ScoreboardHotKeyCategory"));
            _layer.LoadMovie("SPScoreboard", Scoreboard);
            Scoreboard.ExecutePlayAction();
            _layer.IsFocusLayer = true;
            _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
            MissionScreen.AddLayer(_layer);
            ScreenManager.TrySetFocus(_layer);
            Shown++;
            Log.Info($"simulation: {sim.MapEvent?.EventType} simulated over the world ({Scoreboard.GetType().Name})");
        }

        private bool _openFailed;

        private void Close()
        {
            if (Scoreboard == null)
            {
                return;
            }
            Scoreboard.OnFinalize();
            Scoreboard = null;
            if (_layer != null)
            {
                _layer.IsFocusLayer = false;
                _layer.InputRestrictions.ResetInputRestrictions();
                ScreenManager.TryLoseFocus(_layer);
                MissionScreen?.RemoveLayer(_layer);
                _layer = null;
            }
            Log.Info("simulation: scoreboard closed, back to the world");
        }
    }
}
