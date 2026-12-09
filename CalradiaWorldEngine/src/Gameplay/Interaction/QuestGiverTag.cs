using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Interaction
{
    /// <summary>
    /// "(has a task)" beside the name of a hero who has one for the player (switch quest_giver_tag): vanilla marks a quest
    /// giver with a "!" over his head (the town missions' name markers, the settlement overlay's quest markers), and the world
    /// leaves those markers out -- they are unsafe on a 50 km world -- so the tag in the interaction prompt of the man the player
    /// looks at stands in for them. The state is the one the native markers read (CampaignUIHelper.GetQuestStateOfHero): an
    /// open issue the hero offers, or a quest he gave that is running.
    /// </summary>
    internal static class QuestGiverTag
    {
        private static Hero _last;
        private static float _at = -99f;
        private static string _tag;

        /// <summary>" (has a task)" / " (task in hand)" for the man the player looks at, or null. Read for the one man in
        /// view, at most once a second.</summary>
        public static string For(Agent a)
        {
            if (!BattleSettings.QuestGiverTag || Campaign.Current == null || !(a?.Character is CharacterObject c) || c.HeroObject == null || c.HeroObject == Hero.MainHero) return null;
            Hero hero = c.HeroObject;
            float now = Mission.Current?.CurrentTime ?? 0f;
            if (hero == _last && now - _at < 1f && now >= _at) return _tag;
            _last = hero;
            _at = now;
            _tag = null;
            try
            {
                bool offers = false, running = false;
                foreach (var state in CampaignUIHelper.GetQuestStateOfHero(hero))
                {
                    if ((state.Item1 & CampaignUIHelper.IssueQuestFlags.AvailableIssue) != 0) offers = true;
                    if ((state.Item1 & (CampaignUIHelper.IssueQuestFlags.ActiveIssue | CampaignUIHelper.IssueQuestFlags.ActiveStoryQuest)) != 0) running = true;
                }
                _tag = offers ? " (has a task)" : running ? " (task in hand)" : null;
            }
            catch (Exception)
            {
                // (a hero the issue manager cannot place: no tag)
            }
            return _tag;
        }
    }
}
