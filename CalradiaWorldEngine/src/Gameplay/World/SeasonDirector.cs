using System;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The engine's season follows the campaign's (WISHLIST_WORLD 3 "Seasons"; DAYNIGHT_SEASONS 5.3; battle_settings season_path:
    /// 2 = the engine's own SetSeason, 1 = the split path, 0 = off). A mission applies its season once, at load, so a world that
    /// lives through the year would keep its first season's trees and ground. The season (spring 3, summer 0, autumn 1, winter 2 as
    /// the engine numbers them) is changed at a hidden moment only: while a wait menu is up over the world (a camp rest, waiting
    /// in a town), where a pause of a second or two (the native call re-chunks the flora managers) passes as the rest. Leafless
    /// trees, winter flora and snow cover come with the engine's winter; the weather director turns rain to snow in it.
    /// One step a frame (SeasonSwitch); not while FloraStream is still building, in a fight, indoors or at sea. A failure
    /// stops the director for the session. The switch is stamp- and byte-checked inside SeasonSwitch.
    /// </summary>
    public class SeasonDirector : MissionLogic
    {
        public const float Every = 2f;

        private SeasonSwitch _switch;
        private float _timer = 10f;
        private bool _failed;

        public static SeasonDirector Instance => Mission.Current?.GetMissionBehavior<SeasonDirector>();
        public int Switches { get; private set; }
        public string LastReport { get; private set; } = "";
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>The native season for the campaign's now.</summary>
        public static int Wanted() => TestWanted >= 0 ? TestWanted : WorldClock.NativeSeason((int)CampaignTime.Now.GetSeasonOfYear);

        /// <summary>A pair variant's "season=N": this native season at once, with no wait menu. -1 = the campaign's.</summary>
        public static int TestWanted = -1;

        public override void OnMissionTick(float dt)
        {
            if (_failed || BattleSettings.SeasonPath == 0 || Campaign.Current == null || Mission.Scene == null) return;
            try
            {
                if (_switch != null)
                {
                    if (_switch.Step())
                    {
                        LastReport = _switch.Report();
                        Log.Info("season director: " + LastReport);
                        if (_switch.Failure != null) { _failed = true; Say("The turning of the year did not take (see the log)."); }
                        else { Switches++; Say(Phrase(_switch.Target)); }
                        _switch = null;
                    }
                    return;
                }
                if ((_timer -= dt) > 0f) return;
                _timer = Every;
                int engine = SeasonSwitch.CurrentNative(Mission.Scene), want = Wanted();
                if (engine == want || (TestWanted < 0 && !Hidden())) return;
                FloraStream flora = Mission.GetMissionBehavior<FloraStream>();
                if (flora != null && flora.Pending > 0) return;
                _switch = SeasonSwitch.Start(Mission, want, BattleSettings.SeasonPath);
                if (_switch == null) _failed = true;
            }
            catch (Exception e)
            {
                _failed = true;
                _switch = null;
                Log.Info($"season director: {e.GetType().Name}: {e.Message}; off for the session");
            }
        }

        /// <summary>A moment the pause passes as a rest: a wait menu shown over the world, with nothing else going on.</summary>
        private static bool Hidden()
        {
            MobileParty me = MobileParty.MainParty;
            if (me == null || me.IsCurrentlyAtSea || me.MapEvent != null || OpenWorldCampaignContext.InPlayerFight || Interiors.Interiors.IsInside) return false;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            return menu?.GameMenu != null && menu.GameMenu.IsWaitActive && !Settlements.SettlementPresence.IsHiddenVisitMenu(menu);
        }

        private static string Phrase(int native) =>
            native == 3 ? "Spring comes to the land." : native == 0 ? "Summer has come." : native == 1 ? "The leaves turn: autumn has come." : "Winter has come to the land.";

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));
    }
}
