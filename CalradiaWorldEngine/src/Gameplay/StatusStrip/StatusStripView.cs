using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.StatusStrip
{
    /// <summary>
    /// The campaign map's info bar for the world (switch status_strip): the date with its season, the hour, denars,
    /// influence, food in days, morale and the clan's daily balance, on one small line at the top centre
    /// (GUI/Prefabs/CweStatusStrip.xml), and what wants attention (no food, low morale, going broke) in amber beside it.
    /// Before it nothing on screen showed any of them (the sun and the bells were the clock).
    /// Under it, with the switch quest_tracker, the quests the player is on (up to three, each with its open task): the
    /// native quest bar view (MissionGauntletQuestBarView) is not a tracker -- it is a progress meter for a quest's own
    /// mission (IMissionProgressTracker), which nothing in the world implements -- and vanilla tracks quests with markers
    /// (the map's trackers, the town's name markers), so the world's markers are the map rings and the "has a task" tag
    /// (Interaction/QuestGiverTag) and this is the list.
    /// <list type="bullet">
    /// <item><b>Numbers</b> as the map bar (MapInfoVM) and the companion's report (Knowledge/AskDialogue.Report) read them:
    /// Hero.MainHero.Gold, Clan.Influence, MobileParty.GetNumDaysForFoodToLast, Morale, and the daily balance from
    /// ClanFinanceModel.CalculateClanGoldChange -- the one that walks the clan's parties, workshops and fiefs, so it is
    /// read every <see cref="BalanceEvery"/> seconds and not every frame; the rest twice a second, and the line only
    /// changes (and Gauntlet only re-lays it out) when its text does.</item>
    /// <item><b>Hidden</b> where the mission's other panels sit: a conversation, a game menu (but the unseen visit), a fight,
    /// a pop-up, the world map, photo mode, captivity, and any screen over the world (the party screen, the clan screen, the
    /// save list...). It takes no input.</item>
    /// </list>
    /// </summary>
    public sealed class StatusStripView : MissionView
    {
        /// <summary>Real seconds between two reads of the daily balance.</summary>
        private const float BalanceEvery = 5f;

        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private StatusStripVM _vm;
        private float _next, _balanceNext;
        private int _balance;
        private bool _logged;

        public override void OnMissionScreenInitialize()
        {
            base.OnMissionScreenInitialize();
            if (!BattleSettings.StatusStrip && !BattleSettings.QuestTracker) return;
            try
            {
                _vm = new StatusStripVM { TopMargin = BattleSettings.CompassHud ? 42f : 6f };   // (the compass strip takes the top 36 px: R-95)
                _layer = new GauntletLayer("CweStatusStrip", 2);
                _movie = _layer.LoadMovie("CweStatusStrip", _vm);
                MissionScreen.AddLayer(_layer);
                Log.Info("status strip: up");
            }
            catch (Exception e)
            {
                Log.Info($"status strip: not built -- {e.GetType().Name}: {e.Message}");
                _layer = null;
                _vm = null;
            }
        }

        public override void OnMissionScreenFinalize()
        {
            try
            {
                if (_layer != null)
                {
                    if (_movie != null) _layer.ReleaseMovie(_movie);
                    MissionScreen.RemoveLayer(_layer);
                }
                _vm?.OnFinalize();
            }
            catch (Exception) { }
            _layer = null;
            _vm = null;
            base.OnMissionScreenFinalize();
        }

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            if (_vm == null || (_next -= dt) > 0f) return;
            _next = 0.5f;
            try
            {
                bool show = Clear();
                if (show && !_vm.IsShown) _balanceNext = 0f;   // (shown again after a menu or a wait: the balance is read afresh)
                _vm.IsShown = show;
                if (!show) return;
                if (BattleSettings.StatusStrip) Refresh();
                if (BattleSettings.QuestTracker) RefreshQuests();
            }
            catch (Exception e)
            {
                _vm.IsShown = false;
                _next = 5f;
                Log.Info($"status strip: a read failed -- {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Nothing else is on screen in the player's way.</summary>
        private bool Clear()
        {
            Mission m = Mission;
            if (m == null || m.MainAgent == null || !m.MainAgent.IsActive() || Campaign.Current == null || Hero.MainHero == null || Clan.PlayerClan == null) return false;
            if (m.IsInPhotoMode || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Barter) return false;
            if (!(Game.Current?.GameStateManager?.ActiveState is MissionState) || ScreenManager.TopScreen != MissionScreen) return false;   // a screen over the world
            if (Campaign.Current.ConversationManager?.IsConversationInProgress == true || OpenWorldCampaignContext.InPlayerFight) return false;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            if (menu != null && !Settlements.SettlementPresence.IsHiddenVisitMenu(menu)) return false;
            if (Hero.MainHero.IsPrisoner || TaleWorlds.Library.InformationManager.IsAnyInquiryActive()) return false;
            return WorldMap.WorldMapView.Current?.IsOpen != true;
        }

        /// <summary>The quests the player is on, one line each (three at most): the title, and the first task still open.</summary>
        private void RefreshQuests()
        {
            var lines = new List<string>(3);
            int more = 0;
            foreach (QuestBase q in Campaign.Current.QuestManager.Quests)
            {
                if (q == null || !q.IsOngoing || !q.IsTrackEnabled) continue;
                if (lines.Count < 3) lines.Add(QuestLine(q));
                else more++;
            }
            if (more > 0) lines[2] += $"  (+{more} more)";
            _vm.Quest1 = lines.Count > 0 ? lines[0] : "";
            _vm.Quest2 = lines.Count > 1 ? lines[1] : "";
            _vm.Quest3 = lines.Count > 2 ? lines[2] : "";
        }

        private static string QuestLine(QuestBase q)
        {
            string title = q.Title?.ToString() ?? "A task";
            JournalLog task = null;
            foreach (JournalLog j in q.JournalEntries)
            {
                if (j.Type != LogType.None && j.Type != LogType.Text && j.TaskName != null && !j.HasBeenCompleted()) { task = j; break; }
            }
            string line = task == null ? title : task.Range > 1 ? $"{title}: {task.TaskName} ({task.CurrentProgress}/{task.Range})" : $"{title}: {task.TaskName}";
            return line.Length > 90 ? line.Substring(0, 87) + "..." : line;
        }

        private void Refresh()
        {
            MobileParty party = MobileParty.MainParty;
            Hero hero = Hero.MainHero;
            Clan clan = Clan.PlayerClan;
            if ((_balanceNext -= 0.5f) <= 0f || !_logged)
            {
                _balanceNext = BalanceEvery;
                _balance = (int)Campaign.Current.Models.ClanFinanceModel.CalculateClanGoldChange(clan).ResultNumber;
            }
            CampaignTime now = CampaignTime.Now;
            double hour = now.ToHours % 24.0;
            int days = party.GetNumDaysForFoodToLast();
            int morale = (int)Math.Round(party.Morale);
            CultureInfo c = CultureInfo.InvariantCulture;
            var line = new StringBuilder();
            line.Append(now.ToString()).Append("  ").Append(((int)hour).ToString("00", c)).Append(':').Append(((int)((hour % 1.0) * 60.0)).ToString("00", c));
            line.Append("   ").Append(hero.Gold.ToString("N0", c)).Append(" denars");
            line.Append("   ").Append(((int)clan.Influence).ToString("N0", c)).Append(" influence");
            line.Append("   food ").Append(days > 99 ? "99+" : days.ToString(c)).Append(" d");
            line.Append("   morale ").Append(morale.ToString(c));
            line.Append("   ").Append(_balance >= 0 ? "+" : "-").Append(Math.Abs(_balance).ToString("N0", c)).Append(" a day");
            var warn = new StringBuilder();
            if (days < 2) warn.Append(days < 1 ? "no food" : "food for a day");
            if (morale < Campaign.Current.Models.PartyDesertionModel.GetMoraleThresholdForTroopDesertion()) warn.Append(warn.Length > 0 ? ", " : "").Append("men may desert");
            if (hero.Gold + _balance < 0) warn.Append(warn.Length > 0 ? ", " : "").Append("the purse is running dry");
            _vm.Line = line.ToString();
            _vm.WarnLine = warn.ToString();
            if (!_logged)
            {
                _logged = true;
                Log.Info($"status strip: {_vm.Line}{(warn.Length > 0 ? " -- " + _vm.WarnLine : "")}");
            }
        }
    }

    public sealed class StatusStripVM : ViewModel
    {
        private bool _isShown, _hasLine, _hasWarn, _hasQuest1, _hasQuest2, _hasQuest3;
        private float _topMargin = 6f;
        private string _line = "", _warnLine = "", _quest1 = "", _quest2 = "", _quest3 = "";

        [DataSourceProperty] public bool IsShown { get => _isShown; set { if (value != _isShown) { _isShown = value; OnPropertyChangedWithValue(value, "IsShown"); } } }
        /// <summary>The strip's distance from the top: 6, or 42 while the HUD compass (R-95) takes the top 36 px. Set once at start.</summary>
        [DataSourceProperty] public float TopMargin { get => _topMargin; set { if (value != _topMargin) { _topMargin = value; OnPropertyChangedWithValue(value, "TopMargin"); } } }
        [DataSourceProperty] public bool HasLine { get => _hasLine; set { if (value != _hasLine) { _hasLine = value; OnPropertyChangedWithValue(value, "HasLine"); } } }
        [DataSourceProperty] public bool HasWarn { get => _hasWarn; set { if (value != _hasWarn) { _hasWarn = value; OnPropertyChangedWithValue(value, "HasWarn"); } } }
        [DataSourceProperty] public bool HasQuest1 { get => _hasQuest1; set { if (value != _hasQuest1) { _hasQuest1 = value; OnPropertyChangedWithValue(value, "HasQuest1"); } } }
        [DataSourceProperty] public bool HasQuest2 { get => _hasQuest2; set { if (value != _hasQuest2) { _hasQuest2 = value; OnPropertyChangedWithValue(value, "HasQuest2"); } } }
        [DataSourceProperty] public bool HasQuest3 { get => _hasQuest3; set { if (value != _hasQuest3) { _hasQuest3 = value; OnPropertyChangedWithValue(value, "HasQuest3"); } } }
        [DataSourceProperty] public string Line { get => _line; set { if (value != _line) { _line = value ?? ""; OnPropertyChangedWithValue(_line, "Line"); HasLine = _line.Length > 0; } } }
        [DataSourceProperty] public string WarnLine { get => _warnLine; set { if (value != _warnLine) { _warnLine = value ?? ""; OnPropertyChangedWithValue(_warnLine, "WarnLine"); HasWarn = _warnLine.Length > 0; } } }
        [DataSourceProperty] public string Quest1 { get => _quest1; set { if (value != _quest1) { _quest1 = value ?? ""; OnPropertyChangedWithValue(_quest1, "Quest1"); HasQuest1 = _quest1.Length > 0; } } }
        [DataSourceProperty] public string Quest2 { get => _quest2; set { if (value != _quest2) { _quest2 = value ?? ""; OnPropertyChangedWithValue(_quest2, "Quest2"); HasQuest2 = _quest2.Length > 0; } } }
        [DataSourceProperty] public string Quest3 { get => _quest3; set { if (value != _quest3) { _quest3 = value ?? ""; OnPropertyChangedWithValue(_quest3, "Quest3"); HasQuest3 = _quest3.Length > 0; } } }
    }
}
