using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using SandBox.Missions.BattleScore;
using SandBox.ViewModelCollection;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.ViewModelCollection.HUD.KillFeed;
using TaleWorlds.MountAndBlade.ViewModelCollection.HUD.KillFeed.General;
using TaleWorlds.MountAndBlade.ViewModelCollection.HUD.KillFeed.Personal;
using TaleWorlds.MountAndBlade.ViewModelCollection.Scoreboard;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>The scoreboard logic SPScoreboardVM asks the mission for (a failed assert without one). Native's counts every
    /// human in the mission by Team.Side: in the world that is walkers and townsfolk, on the world's fixed sides. So here it counts nothing and
    /// OpenWorldBattles feeds the VM per fight, by the MapEvent's sides.</summary>
    public sealed class FieldObserver : BattleObserverMissionLogic
    {
        public override void EarlyStart() { }
        public override void OnAgentBuild(Agent agent, Banner banner) { }
        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow) { }
        public override void OnAgentTeamChanged(Team prevTeam, Team newTeam, Agent agent) { }
        public override void OnMissionResultReady(MissionResult missionResult) { }
    }

    /// <summary>Native's own scoreboard VM on one fight of the world (its movie, SPScoreboard: the power bar always, the table on Tab, the
    /// results at the end). What differs: its Retreat and Done (native's go through BattleEndLogic and BasicMissionHandler, which the world
    /// has not got: a NullReferenceException), its clock (the world's mission has been running for hours) and its morale (by the
    /// world's fixed Team.Side).</summary>
    public sealed class FieldScoreboardVM : SPScoreboardVM
    {
        private readonly BattleHudView _view;
        private readonly float _startedAt;
        private float _nextMorale;
        private float _attackers, _defenders;

        public FieldScoreboardVM(BattleHudView view, Mission mission) : base(new SandboxMissionBattleScoreContext(mission), null)
        {
            _view = view;
            _startedAt = mission.CurrentTime;
        }

        /// <summary>Not base's: its clock and morale are what this replaces, and its end reads a mission that ends.</summary>
        protected override void OnTick(float dt)
        {
            if (IsOver) return;
            MissionTimeInSeconds = (int)(Mission.Current.CurrentTime - _startedAt);
            if (Mission.Current.CurrentTime >= _nextMorale)
            {
                _nextMorale = Mission.Current.CurrentTime + 1f;
                OpenWorldBattles battles = Mission.Current.GetMissionBehavior<OpenWorldBattles>();
                if (battles != null) battles.SidesMorale(out _attackers, out _defenders);
            }
            Attackers.Morale = _attackers;
            Defenders.Morale = _defenders;
        }

        /// <summary>The panel's button: Done over a finished fight; before that native's Retreat, the side's general retreat (battle_orders).</summary>
        public override void ExecuteQuitAction()
        {
            if (IsOver)
            {
                _view.CloseEndPanel("Done");
                return;
            }
            _view.AskRetreat();
        }

        /// <summary>The fight's end, for the results: native's rewards and titles where the encounter has a winner; a retreat has none.</summary>
        public void Over(string how, bool won)
        {
            if (how == "escaped")
            {
                IsOver = true;
                BattleResult = GameTexts.FindText("str_battle_result_retreat", null).ToString();
                BattleResultIndex = 2;
                SimulationResult = "NotSimulation";
                return;
            }
            OnBattleOver();
            if (IsOver) return;
            // (Nothing native could read: the bare result.)
            IsOver = true;
            BattleResult = GameTexts.FindText(won ? "str_victory" : "str_defeat", null).ToString();
            BattleResultIndex = won ? 1 : 0;
            SimulationResult = "NotSimulation";
        }
    }

    /// <summary>
    /// The battle's HUD (battle_settings battle_hud; parity audit F6-F8), native's views and VMs on the world's mission:
    /// <list type="bullet">
    /// <item><b>The power bar, the table on Tab and the end panel</b>: native's SPScoreboard movie over a <see cref="FieldScoreboardVM"/>,
    /// one per fight; this view does what MissionGauntletBattleScore does for a mission that ends. OpenWorldBattles feeds it by the
    /// MapEvent's sides, every man of both sides from the start (so the bar is the armies, not who has spawned yet). At the end
    /// the panel opens by itself and the fight waits for Done, or battle_end_panel_s, before the encounter takes the result.</item>
    /// <item><b>The kill feed</b>: native's SingleplayerKillfeed movie over SPKillFeedVM, not native's handler, which is fed from OnAgentRemoved on
    /// native's workers (it builds UI there); this one is fed by OpenWorldBattles, whose OnAgentRemoved WorkerMarshal replays on the main
    /// thread, and only with the fight's men. Native's two options (kill feed, personal damage) are respected.</item>
    /// <item><b>Formation markers</b>: native's own view, added by PartyOrders with the order views.</item>
    /// </list>
    /// Not here: native's agent labels (a mesh per agent), the "ready to upgrade" and skill columns of the table (they need native's upgrade tracker,
    /// left empty). Off: nothing is made; the tick reads one switch. Not run in game (2026-11-01).
    /// </summary>
    public sealed class BattleHudView : MissionView
    {
        public static BattleHudView Instance => Mission.Current?.GetMissionBehavior<BattleHudView>();

        private const float OpenDelay = 1.5f;

        public FieldScoreboardVM Score { get; private set; }
        public SPKillFeedVM Feed { get; private set; }
        private GauntletLayer _scoreLayer, _feedLayer;
        private bool _toOpen, _mouseOn, _feedOn, _personalOn, _ending;
        private float _endAt, _openAt;

        // ---- tests and logs
        public int Fights { get; private set; }
        public int FeedKills { get; private set; }
        public int EndPanels { get; private set; }
        public string LastClosedBy { get; private set; } = "";
        public double LastLoadMs { get; private set; }

        /// <summary>The fight is over and its results are on the screen: the fight waits (OpenWorldBattles.EndPanelTick).</summary>
        public bool EndPanelUp => _ending && Score != null;
        public bool TableShown => Score != null && Score.ShowScoreboard;
        /// <summary>The results' lines (renown, influence, morale, loot share, lords dead); by reflection, their VM's assembly being one this project does not reference.</summary>
        public int ResultLines => Score == null ? 0 : (typeof(ScoreboardBaseVM).GetProperty("BattleResults")?.GetValue(Score) as System.Collections.ICollection)?.Count ?? 0;

        public BattleHudView()
        {
            ViewOrderPriority = 15;
        }

        // ------------------------------------------------------------------ a fight

        /// <summary>A new fight: the VM and its movie. False: this fight goes without.</summary>
        public bool FightStarted(MapEvent ev)
        {
            if (MissionScreen == null || PlayerEncounter.Current == null) return false;
            if (Score != null) CloseScore();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                Mission mission = Mission;
                if (mission.GetMissionBehavior<BattleObserverMissionLogic>() == null) mission.AddMissionBehavior(new FieldObserver());
                Score = new FieldScoreboardVM(this, mission);
                Score.Initialize(MissionScreen, mission, null, ToggleTable);
                _scoreLayer = new GauntletLayer("CweScoreboard", ViewOrderPriority, false);
                _scoreLayer.LoadMovie("SPScoreboard", Score);
                GameKeyContext board = HotKeyManager.GetCategory("ScoreboardHotKeyCategory");
                _scoreLayer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("Generic"));
                _scoreLayer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
                _scoreLayer.Input.RegisterHotKeyCategory(board);
                if (!MissionScreen.SceneLayer.Input.IsCategoryRegistered(board)) MissionScreen.SceneLayer.Input.RegisterHotKeyCategory(board);
                MissionScreen.AddLayer(_scoreLayer);
                Score.SetShortcuts(new ScoreboardHotkeys
                {
                    ShowMouseHotkey = board.GetGameKey(35),
                    ShowScoreboardHotkey = HotKeyManager.GetCategory("Generic").GetGameKey(4),
                    DoneInputKey = HotKeyManager.GetCategory("GenericPanelGameKeyCategory").GetHotKey("Confirm"),
                    FastForwardKey = board.GetHotKey("ToggleFastForward"),
                });
                OpenFeed();
                Fights++;
                LastLoadMs = clock.Elapsed.TotalMilliseconds;
                Log.Info($"hud: the fight's scoreboard and feed are up ({LastLoadMs:F0} ms)");
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"hud: the scoreboard could not be shown ({e.GetType().Name}: {e.Message}\n{e.StackTrace}) -- this fight goes without");
                try { CloseScore(); } catch (Exception) { Score = null; _scoreLayer = null; }
                return false;
            }
        }

        private void OpenFeed()
        {
            _feedOn = BannerlordConfig.KillFeedVisualType < 2;
            _personalOn = BannerlordConfig.ReportPersonalDamage;
            if (Feed != null) return;
            Feed = new SPKillFeedVM();
            _feedLayer = new GauntletLayer("CweKillFeed", 17, false);
            _feedLayer.LoadMovie("SingleplayerKillfeed", Feed);
            MissionScreen.AddLayer(_feedLayer);
            CombatLogManager.OnGenerateCombatLog += OnCombatLog;
        }

        /// <summary>A man down in the fight (OpenWorldBattles, the main thread): native's feed line, and the player's own kill line.</summary>
        public void Kill(Agent affected, Agent by, AgentState state, KillingBlow blow)
        {
            if (Feed == null || by == null) return;
            bool headshot = blow.IsHeadShot();
            if (_personalOn && by == Agent.Main)
            {
                bool own = affected.Team == by.Team;
                Feed.OnPersonalKill(blow.InflictedDamage, affected.IsMount, own, headshot, affected.Character?.Name?.ToString(), state == AgentState.Unconscious);
            }
            if (_feedOn)
            {
                Feed.OnAgentRemoved(affected, by, headshot, affected == by, false);
                FeedKills++;
            }
        }

        private void OnCombatLog(CombatLogData log)
        {
            if (Feed == null || !_personalOn || Score == null || !WorkerMarshal.OnMainThread) return;   // (a blow can arrive on a worker: no UI there)
            if ((log.IsAttackerAgentMine || log.IsAttackerAgentRiderAgentMine) && log.TotalDamage > 0 && (!log.IsFatalDamage || (log.IsEntityToEntityCollisionDamage && log.IsSpecialDamage)))
                Feed.OnPersonalDamage(log.TotalDamage, log.IsVictimAgentMount, log.IsFriendlyFire || log.IsVictimAgentMine, log.VictimAgentName);
        }

        /// <summary>The fight is over: the results, and the panel opens in a moment by itself.</summary>
        public void ShowEnd(string how, BattleSideEnum? winner, BattleSideEnum mine)
        {
            if (Score == null) return;
            Score.Over(how, winner == mine);
            _ending = true;
            _openAt = Mission.CurrentTime + OpenDelay;
            _endAt = _openAt + BattleSettings.BattleEndPanelSeconds;
            EndPanels++;
            Log.Info($"hud: {how}: the results over the world (result {Score.BattleResult}, {ResultLines} lines)");
        }

        public void CloseEndPanel(string by)
        {
            if (!_ending) return;
            LastClosedBy = by;
            _ending = false;
            CloseTable();
            Log.Info($"hud: the results closed by {by}");
            if (BattleSettings.BattleEndGcBefore) Mission.GetMissionBehavior<OpenWorldBattles>()?.OnEndPanelClosed();   // (its collection, when the end's update is next)
        }

        /// <summary>The panel's Retreat before the end: native's question, then the side's retreat.</summary>
        public void AskRetreat()
        {
            if (!BattleSettings.BattleOrders)
            {
                InformationManager.DisplayMessage(new InformationMessage("Ride clear of the fight to leave it."));
                return;
            }
            InformationManager.ShowInquiry(new InquiryData(GameTexts.FindText("str_order_Retreat", null).ToString(), GameTexts.FindText("str_retreat_question", null).ToString(), true, true,
                GameTexts.FindText("str_ok", null).ToString(), GameTexts.FindText("str_cancel", null).ToString(),
                () => { CloseTable(); Mission.GetMissionBehavior<OpenWorldBattles>()?.OrderGeneralRetreat(); }, null));
        }

        // ------------------------------------------------------------------ the screen

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            if (Score == null) return;
            try { TickScore(dt); }
            catch (Exception e)
            {
                Log.Info($"hud: the scoreboard failed ({e.GetType().Name}: {e.Message}) -- closed");
                _ending = false;
                try { CloseScore(); } catch (Exception) { Score = null; _scoreLayer = null; }
            }
        }

        private void TickScore(float dt)
        {
            // (A fight that ended with no panel, or after it: gone with it.)
            if (!_ending && !Context.OpenWorldCampaignContext.InPlayerFight)
            {
                CloseScore();
                return;
            }
            Score.Tick(dt);
            TickFeed();
            if (_ending)
            {
                float now = Mission.CurrentTime;
                if (now >= _endAt) { CloseEndPanel("the time"); return; }
                if (_openAt > 0f && now >= _openAt)
                {
                    _openAt = 0f;
                    _toOpen = true;
                }
                if (Score.ShowScoreboard && (_scoreLayer.Input.IsHotKeyPressed("Confirm") || Mission.InputManager.IsHotKeyPressed("Confirm")))
                {
                    Score.ExecuteQuitAction();
                    return;
                }
            }
            else
            {
                bool can = !MissionScreen.IsRadialMenuActive && !MissionScreen.IsPhotoModeEnabled && !Mission.IsOrderMenuOpen;
                if (TaleWorlds.InputSystem.Input.IsGamepadActive)
                {
                    if (can && (Mission.InputManager.IsGameKeyPressed(4) || _scoreLayer.Input.IsGameKeyPressed(4)))
                    {
                        if (Score.ShowScoreboard) CloseTable();
                        else _toOpen = true;
                    }
                }
                else
                {
                    bool held = can && (Mission.InputManager.IsHotKeyDown("HoldShow") || _scoreLayer.Input.IsHotKeyDown("HoldShow"));
                    if (held && !Score.ShowScoreboard) _toOpen = true;
                    else if (!held && Score.ShowScoreboard) CloseTable();
                }
            }
            if (_toOpen) OpenTable();
            if (Score.ShowScoreboard && !_mouseOn && (Mission.InputManager.IsGameKeyPressed(35) || _scoreLayer.Input.IsGameKeyPressed(35))) SetMouse(true);
        }

        private void TickFeed()
        {
            if (Feed == null) return;
            bool paused = MBCommon.IsPaused;
            MBBindingList<SPGeneralKillNotificationItemVM> general = Feed.GeneralCasualty.NotificationList;
            for (int i = 0; i < general.Count; i++) general[i].IsPaused = paused;
            MBBindingList<SPPersonalKillNotificationItemVM> personal = Feed.PersonalFeed.NotificationList;
            for (int i = 0; i < personal.Count; i++) personal[i].IsPaused = paused;
        }

        private void ToggleTable(bool show)
        {
            if (show) _toOpen = true;
            else CloseTable();
        }

        private void OpenTable()
        {
            _toOpen = false;
            if (Score == null || Score.ShowScoreboard) return;
            MissionScreen.SetDisplayDialog(true);
            _scoreLayer.InputRestrictions.SetInputRestrictions(false, InputUsageMask.All);
            Score.ShowScoreboard = true;
            MissionScreen.SetCameraLockState(true);
            if (Score.IsOver || Score.IsMainCharacterDead || ScreenManager.GetMouseVisibility()) SetMouse(true);
        }

        private void CloseTable()
        {
            _toOpen = false;
            if (Score == null || !Score.ShowScoreboard) return;
            MissionScreen.SetDisplayDialog(false);
            _scoreLayer.InputRestrictions.ResetInputRestrictions();
            Score.ShowScoreboard = false;
            MissionScreen.SetCameraLockState(false);
            SetMouse(false);
        }

        private void SetMouse(bool on)
        {
            _scoreLayer.IsFocusLayer = on;
            if (on)
            {
                _scoreLayer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                ScreenManager.TrySetFocus(_scoreLayer);
            }
            else ScreenManager.TryLoseFocus(_scoreLayer);
            Score?.SetMouseState(on);
            _mouseOn = on;
        }

        public override bool OnEscape()
        {
            if (Score != null && Score.ShowScoreboard)
            {
                if (_ending) CloseEndPanel("Esc");
                else CloseTable();
                return true;
            }
            return base.OnEscape();
        }

        private void CloseScore()
        {
            if (Score == null) return;
            CloseTable();
            if (_scoreLayer != null) MissionScreen?.RemoveLayer(_scoreLayer);
            _scoreLayer = null;
            Score.OnFinalize();
            Score = null;
            _ending = false;
            _mouseOn = false;
            Log.Info("hud: the fight's scoreboard is gone");
        }

        public override void OnMissionScreenFinalize()
        {
            try { CloseScore(); } catch (Exception) { Score = null; }
            if (Feed != null)
            {
                CombatLogManager.OnGenerateCombatLog -= OnCombatLog;
                if (_feedLayer != null) MissionScreen?.RemoveLayer(_feedLayer);
                _feedLayer = null;
                Feed.OnFinalize();
                Feed = null;
            }
            base.OnMissionScreenFinalize();
        }

        public override void OnPhotoModeActivated()
        {
            base.OnPhotoModeActivated();
            if (_scoreLayer != null) _scoreLayer.UIContext.ContextAlpha = 0f;
            if (_feedLayer != null) _feedLayer.UIContext.ContextAlpha = 0f;
        }

        public override void OnPhotoModeDeactivated()
        {
            base.OnPhotoModeDeactivated();
            if (_scoreLayer != null) _scoreLayer.UIContext.ContextAlpha = 1f;
            if (_feedLayer != null) _feedLayer.UIContext.ContextAlpha = 1f;
        }
    }
}
