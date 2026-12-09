using System;
using System.Collections.Generic;
using System.Linq;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Conversation.Persuasion;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// Bribe, threaten or shame an answer out of them (WISHLIST_SOCIETY_WAR D.3c; battle_settings ask_persuade, with dialogue_ask).
    /// After a topic the speaker could not, or would not, answer, beside "perhaps a few coins would help you remember" there is a
    /// second way to the better answer: native's own persuasion (ConversationManager.StartPersuasion, a PersuasionTask of three
    /// arguments, the screen and chances the game's romance and quests use): a bribe (Charm and the Calculating trait; the coins are
    /// paid when it is offered), a threat (Roguery and Valor; costs the speaker's goodwill and a little crime), a plea to their
    /// decency (Charm and Mercy). Succeeding gives the same answer money would have; failing closes the speaker for a day. The
    /// native flow is that of MerchantArmyOfPoachersIssueBehavior's talk, as lines of the "I have some questions..." hub.
    /// </summary>
    public static partial class AskDialogue
    {
        public const int BribeCost = 30;
        private static PersuasionTask _pz;
        private static PersuasionDifficulty _pzDifficulty = PersuasionDifficulty.MediumHard;

        private static string PzKey() => "persuade:" + (_speaker?.Hero?.StringId ?? (_speaker?.Character?.StringId + "@" + _speaker?.Where?.StringId));

        private static bool CanPersuade() =>
            BattleSettings.AskPersuade && _speaker != null && !Recent(PzKey(), 24) && CanPay();

        private static void PzStart()
        {
            _pz = PzTask();
            PersuasionDifficulty d = _pzDifficulty = _speaker.Hostile ? PersuasionDifficulty.VeryHard : _speaker.Relation > 15 ? PersuasionDifficulty.Easy : _speaker.Relation < -10 ? PersuasionDifficulty.Hard : PersuasionDifficulty.MediumHard;
            ConversationManager.StartPersuasion(2f, 1f, 0f, 2f, 2f, 0f, d);
            Asked++;
            Log.Info($"dialogue: {_speaker?.Source} is pressed for the answer to {_lastTopic} ({d})");
        }

        private static PersuasionTask PzTask()
        {
            var task = new PersuasionTask(0);
            task.FinalFailLine = new TextObject("{=!}I've told you all I will. Leave it.");
            task.TryLaterLine = new TextObject("{=!}Not now.");
            task.SpokenLine = new TextObject("{=!}What do you want of me?");
            task.AddOptionToTask(new PersuasionOptionArgs(DefaultSkills.Charm, DefaultTraits.Calculating, TraitEffect.Positive, PersuasionArgumentStrength.Easy, false,
                new TextObject("{=!}Here is something for your trouble. Think again.")));
            task.AddOptionToTask(new PersuasionOptionArgs(DefaultSkills.Roguery, DefaultTraits.Valor, TraitEffect.Positive, PersuasionArgumentStrength.Hard, true,
                new TextObject("{=!}Tell me, or this will go badly for you."), null, true));
            task.AddOptionToTask(new PersuasionOptionArgs(DefaultSkills.Charm, DefaultTraits.Mercy, TraitEffect.Positive, PersuasionArgumentStrength.Normal, false,
                new TextObject("{=!}People will be hurt if you say nothing. You are not a bad man.")));
            return task;
        }

        private static bool PzOptionCondition(int i, string variable)
        {
            if (_pz == null || _pz.Options.Count <= i) return false;
            var t = new TextObject("{=bSo9hKwr}{PERSUASION_OPTION_LINE} {SUCCESS_CHANCE}");
            t.SetTextVariable("SUCCESS_CHANCE", PersuasionHelper.ShowSuccess(_pz.Options[i], false));
            t.SetTextVariable("PERSUASION_OPTION_LINE", _pz.Options[i].Line);
            MBTextManager.SetTextVariable(variable, t);
            return true;
        }

        private static bool PzClickable(int i, out TextObject hint)
        {
            hint = new TextObject("{=9ACJsI6S}Blocked");
            if (_pz == null || _pz.Options.Count <= i) return false;
            if (_pz.Options[i].IsBlocked) return false;
            if (i == 0 && Hero.MainHero.Gold < BribeCost) { hint = new TextObject("{=cwe_pay_none}You haven't the coin."); return false; }
            hint = null;
            return true;
        }

        private static void PzChosen(int i)
        {
            if (_pz == null || _pz.Options.Count <= i) return;
            _pz.Options[i].BlockTheOption(true);
            try
            {
                if (i == 0) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, _speaker?.Hero, BribeCost, false);
                else if (i == 1)
                {
                    // A threat is remembered: the speaker's goodwill, and the realm's note of it.
                    if (_speaker?.Hero != null) ChangeRelationAction.ApplyPlayerRelation(_speaker.Hero, -2, false, true);
                    IFaction f = _speaker?.Where?.MapFaction;
                    if (f != null && f != Hero.MainHero.MapFaction) ChangeCrimeRatingAction.Apply(f, 1f, false);
                }
            }
            catch (Exception e) { Log.Info($"dialogue: pressing for an answer: {e.GetType().Name}: {e.Message}"); }
        }

        // (the bribe counts as closed to a player without the coin, or the talk would have no way out)
        private static bool PzFailed() => _pz != null && _pz.Options.Select((o, i) => o.IsBlocked || (i == 0 && Hero.MainHero.Gold < BribeCost)).All(b => b)
                                          && !ConversationManager.GetPersuasionProgressSatisfied();

        private static void AddPersuade(CampaignGameStarter st)
        {
            st.AddPlayerLine("cwe_ask_persuade", "cwe_ask_options", "cwe_pz_check", "{=!}You know more than you say. Let us talk about that.", CanPersuade, PzStart, 98);
            st.AddDialogLine("cwe_pz_attempt", "cwe_pz_check", "cwe_pz_select", "{=!}What is there to discuss?", () => !PzFailed(), null);
            st.AddDialogLine("cwe_pz_success", "cwe_pz_check", "cwe_ask_reply", "{=!}...You've made your point. Very well.", ConversationManager.GetPersuasionProgressSatisfied,
                () => { ConversationManager.EndPersuasion(); Times[PzKey()] = CampaignTime.Now.ToHours; Answer(_lastTopic, _lastSubject, true); }, 200);
            st.AddDialogLine("cwe_pz_fail", "cwe_pz_check", "cwe_ask_options", "{=!}I have told you all I will. Leave it.", PzFailed,
                () => { ConversationManager.EndPersuasion(); Times[PzKey()] = CampaignTime.Now.ToHours; });
            for (int k = 0; k < 3; k++)
            {
                int i = k;
                string variable = "CWE_PZ_" + (i + 1);
                st.AddPlayerLine("cwe_pz_option_" + i, "cwe_pz_select", "cwe_pz_react", "{=!}{" + variable + "}", () => PzOptionCondition(i, variable), () => PzChosen(i), 100,
                    (out TextObject hint) => PzClickable(i, out hint), () => _pz.Options[i]);
            }
            st.AddDialogLine("cwe_pz_reaction", "cwe_pz_react", "cwe_pz_check", "{=!}{PERSUASION_REACTION}", () =>
            {
                PersuasionOptionResult r = ConversationManager.GetPersuasionChosenOptions().Last().Item2;
                MBTextManager.SetTextVariable("PERSUASION_REACTION", PersuasionHelper.GetDefaultPersuasionOptionReaction(r));
                if (r == PersuasionOptionResult.CriticalFailure) _pz.BlockAllOptions();
                return true;
            }, () =>
            {
                var tuple = ConversationManager.GetPersuasionChosenOptions().Last();
                float difficulty = Campaign.Current.Models.PersuasionModel.GetDifficulty(_pzDifficulty);
                Campaign.Current.Models.PersuasionModel.GetEffectChances(tuple.Item1, out float moveToNextStageChance, out float blockRandomOptionChance, difficulty);
                _pz.ApplyEffects(moveToNextStageChance, blockRandomOptionChance);
            });
        }
    }
}
