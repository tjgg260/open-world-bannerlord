using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// R-125 (tools/design/LIVING_LAND.md section 4; battle_settings meetings_director, 0 = off): the tellers ask here before they tell a rider
    /// of something to do (<see cref="MeetingRules"/>: a gap between two, never a kind straight after itself, a quieter night). Off, every
    /// question is answered yes and nothing is kept, so the game is as it was. One per mission and no static state; it has no tick.
    /// </summary>
    public sealed class MeetingDirector : MissionLogic
    {
        private readonly MeetingRules _rules = new MeetingRules();

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public static MeetingDirector Instance => Mission.Current?.GetMissionBehavior<MeetingDirector>();

        /// <summary>The switch. Tellers check it first, so nothing is asked, or built, with it off.</summary>
        public static bool On => BattleSettings.MeetingsDirector;

        // Tests and reports.
        public int Asked { get; private set; }
        public int HeldBack { get; private set; }
        public int ToldCount { get; private set; }
        public string LastTold => _rules.LastKind;

        /// <summary>May a thing of this kind be told of now? ("wayside:cart", "herbs", "work:field", "place:ruin", "inn", "tale" ...)</summary>
        public static bool May(string kind)
        {
            MeetingDirector d = On ? Instance : null;
            if (d == null) return true;
            d.Asked++;
            bool may = d._rules.May(kind, Mission.Current.CurrentTime, Hour());
            if (!may) d.HeldBack++;
            return may;
        }

        /// <summary>It was told of: the gap and the kind count from here.</summary>
        public static void Told(string kind)
        {
            MeetingDirector d = On ? Instance : null;
            if (d == null) return;
            d._rules.Told(kind, Mission.Current.CurrentTime);
            d.ToldCount++;
        }

        /// <summary>The hour of the day, the tests' own when they set one.</summary>
        internal static float Hour() =>
            CampaignTicker.ForcedHour >= 0f ? CampaignTicker.ForcedHour : Campaign.Current != null ? CampaignTime.Now.CurrentHourInDay : 12f;
    }
}
