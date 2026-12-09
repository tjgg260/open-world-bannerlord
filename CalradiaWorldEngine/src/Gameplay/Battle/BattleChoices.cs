using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Society;
using CalradiaWorldEngine.Gameplay.WorldMap;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// The battle's choices (battle_settings battle_choices; parity audit "auto-resolve and surrender"). A hostile encounter never reaches native's encounter menu in the
    /// world (OpenWorldConversations.EncounterInNativeHands hands it to the fight), so its "Send troops" and "Surrender" could only be had from a test; a lord's meeting
    /// talk offers surrender, and a parley its own terms, and nothing else does. A key (keyboard Insert, pad LT + D-pad left; Options > Keys) opens
    /// native's list, while the hosts form up or stand off or in the fight itself:
    /// <list type="bullet">
    /// <item><b>Send troops</b> (before the fight only, as in native's menu): native's MenuHelper.EncounterOrderAttackConsequence and SimulationView's scoreboard.</item>
    /// <item><b>Surrender</b>: native's PlayerEncounter.PlayerSurrender, and its prisoner menus.</item>
    /// <item><b>Demand their surrender</b>: a lord by Parley's rule; anyone else from twice the strength; once in 30 s. Accepted, native's EnemySurrender and the encounter menu.</item>
    /// <item><b>General retreat</b> (battle_orders, in the fight): OpenWorldBattles.OrderGeneralRetreat.</item>
    /// </list>
    /// Not offered: Send troops once blows have fallen (native has none; the men would have to leave the world mid-fight). Not run in game (2026-11-01).
    /// </summary>
    public sealed class BattleChoices : MissionLogic
    {
        public static BattleChoices Instance => Mission.Current?.GetMissionBehavior<BattleChoices>();

        private const float AskAgainSeconds = 30f;
        private const string Begin = "begin", Send = "send", Yield = "surrender", Demand = "demand", Retreat = "retreat";

        private float _t, _askedAt = -1000f;

        // ---- tests and logs
        public string LastChoice { get; private set; } = "";
        public string LastAnswer { get; private set; } = "";
        public int Offers { get; private set; }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!BattleSettings.BattleChoices) return;
            if (CweMapKeys.Pressed(CweMapKeys.BattleChoice)) Offer();
        }

        private static OpenWorldBattles Battles => Mission.Current?.GetMissionBehavior<OpenWorldBattles>();

        private static bool InField =>
            PlayerEncounter.Current != null && OpenWorldCampaignContext.Current != null && !Sieges.SiegeModule.FightRunning &&
            MobileParty.MainParty.CurrentSettlement == null && Campaign.Current.CurrentMenuContext == null && !Campaign.Current.ConversationManager.IsConversationInProgress;

        /// <summary>The hosts stand or form up, no fight yet.</summary>
        private static bool BeforeFight => FieldDeployment.Forming || Parley.Instance?.Now == Parley.Phase.Standing;

        private static bool InFight => Battles?.InPlayerFight == true && Battles?.CurrentQuestFight == null && MobileParty.MainParty.MapEvent?.IsFieldBattle == true;

        private static MobileParty Enemy()
        {
            MapEvent ev = MobileParty.MainParty.MapEvent;
            PartyBase party = ev != null ? ev.GetMapEventSide(ev.PlayerSide.GetOppositeSide()).LeaderParty : PlayerEncounter.EncounteredParty;
            return party?.MobileParty;
        }

        /// <summary>The list, when there is anything to choose.</summary>
        public void Offer()
        {
            bool before = BeforeFight, fight = InFight;
            if (!InField || (!before && !fight)) return;
            MobileParty enemy = Enemy();
            if (enemy == null) return;
            Offers++;
            var items = new List<InquiryElement>();
            if (before)
            {
                items.Add(new InquiryElement(Begin, "Begin the battle", null));
                bool men = MobileParty.MainParty.MemberRoster.TotalHealthyCount > 1;
                items.Add(new InquiryElement(Send, "Send troops", null, men, men ? "Your men fight it out without you: native's battle report." : "You have no men to send."));
            }
            float chance = YieldChance(enemy, out string why);
            bool ask = chance > 0f && _t - _askedAt > AskAgainSeconds;
            items.Add(new InquiryElement(Demand, "Demand their surrender", null, ask, ask ? $"They may lay down their arms ({why})." : chance <= 0f ? $"They would not ({why})." : "You have only just asked."));
            if (fight && BattleSettings.BattleOrders) items.Add(new InquiryElement(Retreat, "Order a general retreat", null, true, "Your men leave the field; ride clear yourself."));
            items.Add(new InquiryElement(Yield, "Surrender", null, true, "You and your men lay down your arms. You are taken prisoner."));
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData("The battle", $"{enemy.Name}, {enemy.MemberRoster.TotalHealthyCount} men.", items, true, 1, 1, "Do it", "Not now",
                chosen => { if (chosen.FirstOrDefault()?.Identifier is string id) Choose(id); }, null), false);
        }

        public void Choose(string id)
        {
            LastChoice = id;
            try
            {
                switch (id)
                {
                    case Begin: BeginBattle(); break;
                    case Send: SendTroops(); break;
                    case Yield: Surrender(); break;
                    case Demand: DemandSurrender(); break;
                    case Retreat: Battles?.OrderGeneralRetreat(); break;
                }
            }
            catch (Exception e)
            {
                LastAnswer = $"{e.GetType().Name}: {e.Message}";
                Log.Info($"battle choices: {id} threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }

        private static void Tell(string text) => InformationManager.DisplayMessage(new InformationMessage(text, Color.FromUint(0xFFE0D080)));

        private static void BeginBattle()
        {
            FieldDeployment.Instance?.ChargeOrdered();
            Parley.Instance?.BeginBattle("the player gave the word");
        }

        /// <summary>What native's "Send troops" does (as play:simulation drives it); the hosts stop forming.</summary>
        public void SendTroops()
        {
            Parley.Instance?.BeginBattle("the player sent his troops");
            FieldDeployment.Instance?.Handover("the player sent his troops");
            if (PlayerEncounter.Current == null) return;
            if (PlayerEncounter.Battle == null) PlayerEncounter.StartBattle();
            MenuHelper.EncounterOrderAttackConsequence(null);
            LastAnswer = "troops sent";
            Log.Info("battle choices: the player sent his troops: native's simulation decides it");
        }

        public void Surrender()
        {
            if (InFight)
            {
                if (Battles?.SurrenderInFight() == true) LastAnswer = "surrendered in the fight";
                return;
            }
            Parley.Instance?.BeginBattle("the player surrendered");
            FieldDeployment.Instance?.Handover("the player surrendered");
            PlayerEncounter.PlayerSurrender = true;
            OpenEncounterMenu();
            LastAnswer = "surrendered before the fight";
        }

        public void DemandSurrender()
        {
            MobileParty enemy = Enemy();
            if (enemy == null) return;
            _askedAt = _t;
            float chance = YieldChance(enemy, out string why);
            if (BattleSettings.SocietyForceSurrender) chance = 1f;
            bool yes = MBRandom.RandomFloat < chance;
            LastAnswer = yes ? "they yield" : "they refuse";
            Log.Info($"battle choices: demanded {enemy.Name}'s surrender -- chance {chance:P0} ({why}): {LastAnswer}");
            if (!yes)
            {
                Tell($"{enemy.Name} will not lay down their arms.");
                return;
            }
            Tell($"{enemy.Name} lay down their arms.");
            if (InFight)
            {
                Battles?.EnemyYieldsInFight();
                return;
            }
            Parley.Instance?.BeginBattle("they yielded");
            FieldDeployment.Instance?.Handover("they yielded");
            if (MobileParty.MainParty.MapEvent == null) PlayerEncounter.StartBattle();
            PlayerEncounter.EnemySurrender = true;
            OpenEncounterMenu();
        }

        /// <summary>A lord by Parley's rule; anyone else from twice the player's side's strength against theirs, as it stands now.</summary>
        public static float YieldChance(MobileParty enemy, out string why)
        {
            if (enemy.LeaderHero != null) return Parley.SurrenderChance(enemy, out why);
            float ratio = Parley.Strength(MobileParty.MainParty) / Math.Max(1f, Parley.Strength(enemy));
            why = $"strength ratio {ratio:F1}";
            return ratio < 2f ? 0f : Math.Min(0.9f, 0.3f + (ratio - 2f) * 0.2f);
        }

        /// <summary>One PlayerEncounter.Update only, the encounter menu's own (Parley.ApplySurrender's lesson).</summary>
        private static void OpenEncounterMenu()
        {
            var menu = Campaign.Current.CurrentMenuContext;
            if (menu?.GameMenu?.StringId == "encounter") menu.Refresh();
            else GameMenu.ActivateGameMenu("encounter");
        }
    }
}
