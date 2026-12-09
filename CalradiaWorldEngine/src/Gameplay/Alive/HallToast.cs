using System;
using CalradiaWorldEngine.Gameplay.Compat.FeastMod;
using CalradiaWorldEngine.Gameplay.Knowledge;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// A toast with a guest of a hall gathering (tools/design/COMPAT_FEASTMOD.md F4; compat_feastmod_talk): one line in the native lord
    /// talk, once per guest per gathering (KnowledgeBehavior.AskTimes), +1 relation (+2 of the player's culture) -- FeastMod's own
    /// "Mingle" numbers, in talk. At a funeral it is condolence, at a rally an ear for the cause. The answer says the warmth in words.
    /// </summary>
    internal static class HallToast
    {
        private static object _starter;
        private static Hero _hero;
        private static HallGathering _g;
        private static string _answer = "";
        public static int Toasts { get; private set; }

        /// <summary>Called by each compat behaviour that provides gatherings at session start; added once per campaign starter.</summary>
        public static void AddDialogs(CampaignGameStarter st)
        {
            if (st == null || ReferenceEquals(st, _starter) || !BattleSettings.CompatFeastModTalk) return;
            _starter = st;
            st.AddPlayerLine("cwe_hall_toast", "hero_main_options", "cwe_hall_toast_reply", "{=!}{CWE_HALL_TOAST}", Can, Drink, 110);
            st.AddDialogLine("cwe_hall_toast_answer", "cwe_hall_toast_reply", "hero_main_options", "{=!}{CWE_HALL_TOAST_ANSWER}",
                () => { MBTextManager.SetTextVariable("CWE_HALL_TOAST_ANSWER", _answer); return true; }, null);
        }

        private static bool Can()
        {
            _g = null;
            _hero = null;
            if (!BattleSettings.CompatFeastModTalk) return false;
            Hero h = Hero.OneToOneConversationHero;
            if (h == null || h == Hero.MainHero || KnowledgeBehavior.Instance == null) return false;
            Settlement s = Settlement.CurrentSettlement ?? h.CurrentSettlement;
            HallGathering g = HallGatherings.For(s);
            if (g == null || g.IsGuest == null || !g.IsGuest(h.StringId)) return false;
            if (KnowledgeBehavior.Instance.AskTimes.ContainsKey(FeastRules.ToastKey(g.Key, h.StringId))) return false;
            _g = g;
            _hero = h;
            MBTextManager.SetTextVariable("CWE_HALL_TOAST", FeastRules.ToastLine(g.Kind));
            return true;
        }

        private static void Drink()
        {
            try
            {
                if (_g == null || _hero == null) return;
                float rel = _hero.GetRelationWithPlayer();
                _answer = FeastRules.ToastAnswer(_g.Kind, rel);
                KnowledgeBehavior.Instance.AskTimes[FeastRules.ToastKey(_g.Key, _hero.StringId)] = CampaignTime.Now.ToHours;
                int gain = FeastRules.ToastGain(_hero.Culture != null && _hero.Culture == Hero.MainHero.Culture);
                if (rel < 100f) ChangeRelationAction.ApplyPlayerRelation(_hero, gain, false, false);
                Toasts++;
                Log.Info($"alive: a toast with {_hero.Name} at {_g.Title} (+{gain})");
            }
            catch (Exception e) { Log.Info($"alive: hall toast failed: {e.GetType().Name}: {e.Message}"); _answer = "Your health."; }
        }
    }
}
