using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// Mercy or execution after a duel (COMBAT.md 2.11; switch combat_duel_mercy). When the player beats a lord in
    /// single combat (the parley's bout, Gameplay/Society/Parley), the winner chooses:
    /// <list type="bullet">
    /// <item>spare him: a gracious victor -- native's honour for freeing a lord (TraitLevelingHelper.OnLordFreed),
    /// +8 relation with him, 5 renown;</item>
    /// <item>let him go: nothing more;</item>
    /// <item>execute him (only after a binding bout, when his host leaves the field and no battle follows): his agent
    /// falls to the player's blow and native's execution runs (KillCharacterAction.ApplyByExecution: native's own
    /// relation and honour consequences, the news).</item>
    /// </list>
    /// </summary>
    public static class DuelMercy
    {
        public static bool On => BattleSettings.CombatDuelMercy;
        public static int Offered, Spared, Executed;

        /// <summary>The choice, after the player won a bout against <paramref name="loser"/>.</summary>
        public static void Offer(Hero loser, Agent loserAgent, bool executionAllowed)
        {
            if (!On || loser == null || !loser.IsAlive || loser == Hero.MainHero || loser.Clan == Clan.PlayerClan) return;
            Offered++;
            var choices = new List<InquiryElement>
            {
                new InquiryElement("spare", $"Spare {loser.Name}: a gracious victor", null, true, "He will remember it, and so will others (honour, relation, renown)."),
                new InquiryElement("let", "Let him go", null, true, "Nothing more is said."),
            };
            if (executionAllowed)
                choices.Add(new InquiryElement("execute", $"Execute {loser.Name}", null, true, "His blood on your blade: his kin and many lords will not forget (native's execution)."));
            try
            {
                MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData("The bout is yours",
                    $"{loser.Name} is down before you, both hosts watching.", choices, false, 1, 1, "So be it", null,
                    chosen =>
                    {
                        string what = chosen != null && chosen.Count > 0 ? chosen[0].Identifier as string : "let";
                        Decide(loser, loserAgent, what);
                    }, null), true);
            }
            catch (Exception e)
            {
                Log.Info($"duel mercy: the choice failed to show: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void Decide(Hero loser, Agent loserAgent, string what)
        {
            try
            {
                switch (what)
                {
                    case "spare":
                        Spared++;
                        TraitLevelingHelper.OnLordFreed(loser);
                        ChangeRelationAction.ApplyPlayerRelation(loser, 8, true, true);
                        GainRenownAction.Apply(Hero.MainHero, 5f, false);
                        Log.Info($"duel mercy: {loser.Name} spared");
                        break;
                    case "execute":
                        if (!loser.IsAlive) return;
                        Executed++;
                        if (loserAgent != null && loserAgent.IsActive()) Fell(loserAgent, Agent.Main);
                        // (The agent's fall may already have counted the hero dead elsewhere: native's execution only once.)
                        if (loser.IsAlive) KillCharacterAction.ApplyByExecution(loser, Hero.MainHero, true, false);
                        Log.Info($"duel mercy: {loser.Name} executed after the bout");
                        break;
                    default:
                        Log.Info($"duel mercy: {loser.Name} let go");
                        break;
                }
            }
            catch (Exception e)
            {
                Log.Info($"duel mercy: '{what}' failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The finishing blow (as tier 2's finish on a kneeling man: a blow worth his health, to the head).</summary>
        private static void Fell(Agent a, Agent by)
        {
            var blow = new Blow(by?.Index ?? a.Index);
            blow.DamageType = DamageTypes.Cut;
            blow.BoneIndex = a.Monster.HeadLookDirectionBoneIndex;
            blow.GlobalPosition = a.Position;
            blow.BaseMagnitude = a.Health + 10f;
            blow.WeaponRecord.FillAsMeleeBlow(null, null, -1, -1);
            blow.InflictedDamage = (int)(a.Health + 10f);
            blow.SwingDirection = a.LookDirection;
            blow.Direction = a.LookDirection;
            blow.DamageCalculated = true;
            a.SetMortalityState(Agent.MortalityState.Mortal);
            a.Die(blow);
        }
    }
}
