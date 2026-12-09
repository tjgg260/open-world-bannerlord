using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.GameMenu.Recruitment;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.People
{
    /// <summary>
    /// Recruiting from notables, physically: native volunteers come from the town menu's "Recruit troops"
    /// (recruit_volunteers: the RecruitmentPopup over the map), not from talking to anyone. In the open world the notable
    /// is standing there, so their dialogue gets a line for it ("hero_main_options": a notable of the settlement the
    /// player is in, with volunteers); when that conversation ends the native recruitment popup opens over the world,
    /// with the native view model (every notable of the settlement, relation limits, prices, the party size limit),
    /// hosted on the mission screen the way GauntletMenuRecruitVolunteersView hosts it on the map.
    /// </summary>
    public sealed class Recruitment
    {
        public static Recruitment Current { get; private set; }

        private static Campaign _dialogAddedFor;
        private static bool _openAfterTalk;

        public static int Opened { get; private set; }
        public static int Closed { get; private set; }

        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private ScreenBase _screen;

        public RecruitmentVM ViewModel { get; private set; }

        /// <summary>Adds the notables' recruiting line, once per campaign.</summary>
        public static void AddDialog()
        {
            Campaign c = Campaign.Current;
            if (c == null || _dialogAddedFor == c) return;
            _dialogAddedFor = c;
            DialogFlow flow = DialogFlow.CreateDialogFlow("hero_main_options", 120)
                .PlayerLine("{=!}I'm looking for people who would follow me. Who here is willing?")
                .Condition(CanRecruitFromSpeaker)
                .NpcLine("{=!}Let us see who is willing.")
                .Consequence(() => _openAfterTalk = true)
                .CloseDialog();
            c.ConversationManager.AddDialogFlow(flow);
            Log.Info("people: recruiting line added to notables' dialogue");
        }

        private static bool CanRecruitFromSpeaker()
        {
            Hero h = Hero.OneToOneConversationHero;
            return OpenWorldCampaignContext.Current != null && h != null && h.IsNotable && Settlement.CurrentSettlement != null &&
                   h.CurrentSettlement == Settlement.CurrentSettlement && h.VolunteerTypes != null && h.VolunteerTypes.Any(v => v != null);
        }

        /// <summary>Every frame (SettlementPeople's tick): opens the popup once a recruiting talk is over, runs it.</summary>
        public static void Tick()
        {
            if (_openAfterTalk && !Campaign.Current.ConversationManager.IsConversationInProgress)
            {
                _openAfterTalk = false;
                Open();
            }
            Current?.FrameTick();
        }

        public static bool Open()
        {
            if (Current != null || Settlement.CurrentSettlement == null) return false;
            try
            {
                var r = new Recruitment();
                r.Show();
                Current = r;
                Opened++;
                Log.Info($"people: recruitment opened in {Settlement.CurrentSettlement.Name} ({r.ViewModel.VolunteerList.Count} notables with volunteers)");
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"people: recruitment failed to open: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        private void Show()
        {
            ViewModel = new RecruitmentVM();
            GameKeyContext panel = HotKeyManager.GetCategory("GenericPanelGameKeyCategory");
            ViewModel.SetCancelInputKey(panel.GetHotKey("Exit"));
            ViewModel.SetDoneInputKey(panel.GetHotKey("Confirm"));
            ViewModel.SetResetInputKey(panel.GetHotKey("Reset"));
            ViewModel.SetRecruitAllInputKey(panel.GetHotKey("TakeAll"));
            ViewModel.SetGetKeyTextFromKeyIDFunc(Game.Current.GameTextManager.GetHotKeyGameTextFromKeyID);
            _screen = ScreenManager.TopScreen;
            _layer = new GauntletLayer("MapRecruit", 206);
            _layer.InputRestrictions.SetInputRestrictions();
            _screen.AddLayer(_layer);
            _layer.Input.RegisterHotKeyCategory(panel);
            _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericCampaignPanelsGameKeyCategory"));
            _movie = _layer.LoadMovie("RecruitmentPopup", ViewModel);
            _layer.IsFocusLayer = true;
            ScreenManager.TrySetFocus(_layer);
            ViewModel.RefreshScreen();
            ViewModel.Enabled = true;
        }

        private void FrameTick()
        {
            if (_layer.Input.IsHotKeyReleased("Exit")) ViewModel.ExecuteForceQuit();
            else if (_layer.Input.IsHotKeyReleased("Confirm")) ViewModel.ExecuteDone();
            else if (_layer.Input.IsHotKeyReleased("Reset")) ViewModel.ExecuteReset();
            else if (_layer.Input.IsHotKeyReleased("TakeAll")) ViewModel.ExecuteRecruitAll();
            if (!ViewModel.Enabled) Close();
        }

        /// <summary>Closes the popup (after Done or Cancel turned it off; tests may call it).</summary>
        public void Close()
        {
            if (Current != this) return;
            Current = null;
            Closed++;
            try
            {
                _layer.IsFocusLayer = false;
                ScreenManager.TryLoseFocus(_layer);
                ViewModel.OnFinalize();
                _layer.ReleaseMovie(_movie);
                _screen.RemoveLayer(_layer);
            }
            catch (Exception e)
            {
                Log.Info($"people: closing the recruitment popup: {e.GetType().Name}: {e.Message}");
            }
            Log.Info("people: recruitment closed");
        }
    }
}
