using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Knowledge;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The beggar's ears (battle_settings beggar_rumours): native's beggars of the market tell a story of their own misfortune and say
    /// "the Heavens repay kindness" (CommonVillagersCampaignBehavior). A coin changes that: "Here is a coin -- what have you heard?"
    /// costs 5 denars and the beggar tells what the town is saying that the player does not know yet (the knowledge layer's local
    /// and regional facts held by the settlement, newest first), the player learning it from "a beggar in {town}". With nothing new
    /// to tell, the line is not offered (nobody pays for nothing); native's talk is unchanged.
    /// </summary>
    public class BeggarTalk : CampaignBehaviorBase
    {
        public const int Coin = 5;
        public static int Told { get; private set; }
        public static string Last { get; private set; } = "";

        private static Fact _fact;

        public override void RegisterEvents() => CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);

        public override void SyncData(IDataStore dataStore) { }

        private static bool IsBeggar
        {
            get
            {
                Settlement s = Settlement.CurrentSettlement;
                CharacterObject c = CharacterObject.OneToOneConversationCharacter;
                return BattleSettings.BeggarRumours && s?.Culture != null && c != null && (c == s.Culture.Beggar || c == s.Culture.FemaleBeggar);
            }
        }

        private static bool HasRumour()
        {
            _fact = null;
            Settlement s = Settlement.CurrentSettlement;
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (s == null || k == null || !KnowledgeBehavior.Active) return false;
            _fact = k.HeldBy(s).Where(x => !x.PlayerKnows && x.Importance != Importance.Realm && x.Kind != FactKind.Sighting && !string.IsNullOrEmpty(x.Text))
                .OrderByDescending(x => x.When).FirstOrDefault();
            return _fact != null;
        }

        private static void AddDialogs(CampaignGameStarter s)
        {
            s.AddDialogLine("cwe_beggar_talk", "town_or_village_talk", "cwe_beggar_player", "{=kFWmcRpV}The Heavens repay kindness with kindness, my {?PLAYER.GENDER}lady{?}lord{\\?}.", () => IsBeggar, null, 150);
            s.AddPlayerLine("cwe_beggar_coin", "cwe_beggar_player", "cwe_beggar_info", "{=!}Here is a coin. What have you heard in the market? ({COIN}{GOLD_ICON})",
                () => { MBTextManager.SetTextVariable("COIN", Coin); return Hero.MainHero.Gold >= Coin && HasRumour(); }, Pay, 150);
            s.AddDialogLine("cwe_beggar_told", "cwe_beggar_info", "close_window", "{=!}{CWE_BEGGAR_INFO}", null, null, 150);
            s.AddPlayerLine("cwe_beggar_leave", "cwe_beggar_player", "close_window", "{=!}Keep well.", null, null, 100);
        }

        private static void Pay()
        {
            Fact f = _fact;
            string text = "Bless you, my lord. Though I have heard nothing you would not know already.";
            try
            {
                GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, Coin, true);
                if (f != null && KnowledgeBehavior.Instance?.PlayerLearn(f, $"a beggar in {Settlement.CurrentSettlement?.Name}") == true)
                {
                    text = $"Bless you. They say in the market... {f.Text}";
                    Told++;
                    Last = f.Text;
                    Log.Info($"alive: a beggar in {Settlement.CurrentSettlement?.Name} told the player: {f.Text}");
                }
            }
            catch (Exception e) { Log.Info($"alive: the beggar's coin {e.GetType().Name}: {e.Message}"); }
            MBTextManager.SetTextVariable("CWE_BEGGAR_INFO", text);
        }
    }
}
