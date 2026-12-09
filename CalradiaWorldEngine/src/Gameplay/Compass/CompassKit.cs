using System;
using CalradiaWorldEngine.Gameplay.Wilderness;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Compass
{
    /// <summary>
    /// The needle in a bowl (R-95, tools/design/COMPASS.md 5.3; switch compass_item, default 0): a lodestone and a needle in a small bowl of water, sold by the
    /// traders at the trading posts of Nord, Aserai and Sturgia (the seafaring cultures: COMPASS.md 4) for <see cref="Price"/> denars, one to a player. Owning
    /// it steadies the compass strip in any weather and at night (Logic/CompassRules.ItemAmplitude: 2 degrees still, 6 walking, 10 at a canter) and draws a small
    /// needle at the pointer. It gives a direction and never a position.
    /// <para>Not a new item in the game's data: a loaded item entry would load for every player whatever the switch says, and a wrong one fails the game's
    /// start. It is one saved flag (<c>cwe_compass_kit</c>, an int; an old save has none and reads as "not owned") and a line in the trader's talk, so the switch
    /// off costs nothing and the data is untouched. Lost with the party's goods in captivity (not built: the flag stays).</para>
    /// </summary>
    public sealed class CompassKit : CampaignBehaviorBase
    {
        public const int Price = Logic.CompassRules.NeedlePrice;

        public static CompassKit Instance { get; private set; }

        private bool _owned;
        private string _answer = "";

        public bool Owned => _owned;

        public CompassKit()
        {
            Instance = this;
        }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);
        }

        public override void SyncData(IDataStore dataStore)
        {
            int owned = _owned ? 1 : 0;
            dataStore.SyncData("cwe_compass_kit", ref owned);
            if (dataStore.IsLoading)
            {
                Instance = this;
                _owned = owned != 0;
            }
        }

        private void AddDialogs(CampaignGameStarter st)
        {
            // On the trader's menu at a trading post (WildDialogue's node "cwe_wild_trader"): the needle, then back to the trader.
            st.AddPlayerLine("cwe_compass_kit_buy", "cwe_wild_trader", "cwe_compass_kit_reply", "{=cwe_compass_kit}A needle in a bowl, to find north by. ({CWE_COMPASS_PRICE} denars)",
                Condition, Buy, 100, Clickable);
            st.AddDialogLine("cwe_compass_kit_reply", "cwe_compass_kit_reply", "cwe_wild_trader", "{=!}{CWE_COMPASS_ANSWER}",
                () => { MBTextManager.SetTextVariable("CWE_COMPASS_ANSWER", _answer); return true; }, null);
        }

        /// <summary>The trader here is at a trading post owned by a Nord, Aserai or Sturgian town or castle, and the player has no needle yet.</summary>
        private bool Condition()
        {
            MBTextManager.SetTextVariable("CWE_COMPASS_PRICE", Price);
            if (!BattleSettings.CompassItem || !BattleSettings.Wilderness || _owned) return false;
            try
            {
                Agent a = Campaign.Current.ConversationManager.OneToOneConversationAgent as Agent;
                WildernessLife.Live l = WildernessLife.Instance?.Of(a);
                if (l == null) return false;
                return Logic.CompassRules.SellsNeedle(l.Site.Kind, l.Site.Owner?.Culture?.StringId);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private bool Clickable(out TextObject why)
        {
            why = null;
            if (Hero.MainHero.Gold >= Price) return true;
            why = new TextObject("{=cwe_wild_nocoin}You haven't the coin.");
            return false;
        }

        private void Buy()
        {
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, Price, false);
            _owned = true;
            _answer = "A lodestone and a needle, floating in a little bowl of water. It will not tell you where you are, only where north lies. Keep it level, and keep it dry.";
            Log.Info($"compass: the needle bought for {Price} denars");
        }
    }

    /// <summary>The needle in a bowl: whether the player carries one (compass_item).</summary>
    internal static class CompassItem
    {
        public static bool Has => CompassKit.Instance != null && CompassKit.Instance.Owned;
    }
}
