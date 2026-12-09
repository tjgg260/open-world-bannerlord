using System;
using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// R-157 the virtual playtest: every popup and menu the player is shown while a "boredom" or "playeye" ride runs (the user,
    /// 12-01: popups that act as menus; "only dialogue menus"). Postfixes on InformationManager.ShowInquiry,
    /// MBInformationManager.ShowMultiSelectionInquiry, GameMenu.ActivateGameMenu / SwitchToMenu and ScreenManager.PushScreen note
    /// the kind, the title or id and the calling method while <see cref="Active"/>; the ride's report lists them. Patched only in
    /// an autotest launch (GameplayHost), so play never carries it; each note is a rare event.
    /// </summary>
    public static class PopupCount
    {
        public static bool Active;
        public static readonly List<string> Seen = new List<string>();

        public static void Apply(Harmony h)
        {
            if (!AutoTest.Enabled) return;
            Try(h, typeof(InformationManager), nameof(InformationManager.ShowInquiry), nameof(AfterInquiry));
            Try(h, typeof(MBInformationManager), nameof(MBInformationManager.ShowMultiSelectionInquiry), nameof(AfterMulti));
            Try(h, typeof(GameMenu), nameof(GameMenu.ActivateGameMenu), nameof(AfterMenu));
            Try(h, typeof(GameMenu), nameof(GameMenu.SwitchToMenu), nameof(AfterMenu));
            Try(h, typeof(ScreenManager), nameof(ScreenManager.PushScreen), nameof(AfterScreen));
        }

        private static void Try(Harmony h, Type t, string method, string postfix)
        {
            try
            {
                h.Patch(AccessTools.Method(t, method), postfix: new HarmonyMethod(typeof(PopupCount), postfix));
                GameplayHost.Patched.Add($"{t.Name}.{method} (postfix, R-157 popup count, autotest only)");
            }
            catch (Exception e) { Log.Info($"popup count: {t.Name}.{method} not patched: {e.GetType().Name}: {e.Message}"); }
        }

        private static string Caller()
        {
            try
            {
                var st = new System.Diagnostics.StackTrace(3, false);
                for (int i = 0; i < st.FrameCount; i++)
                {
                    var m = st.GetFrame(i)?.GetMethod();
                    if (m?.DeclaringType == null) continue;
                    string ns = m.DeclaringType.Namespace ?? "";
                    if (ns.StartsWith("HarmonyLib", StringComparison.Ordinal) || m.DeclaringType == typeof(PopupCount)) continue;
                    return $"{m.DeclaringType.Name}.{m.Name}";
                }
            }
            catch (Exception) { }
            return "?";
        }

        private static void Note(string kind, string what)
        {
            if (!Active) return;
            if (Seen.Count < 200) Seen.Add($"{kind} \"{what}\" from {Caller()}");
        }

        private static void AfterInquiry(object[] __args) => Note("inquiry", (__args.Length > 0 ? (__args[0] as InquiryData)?.TitleText : null) ?? "?");
        private static void AfterMulti(object[] __args) => Note("multi-inquiry", (__args.Length > 0 ? (__args[0] as MultiSelectionInquiryData)?.TitleText : null) ?? "?");
        private static void AfterMenu(object[] __args) => Note("game menu", __args.Length > 0 ? __args[0] as string ?? "?" : "?");
        private static void AfterScreen(object[] __args) => Note("screen", __args.Length > 0 && __args[0] != null ? __args[0].GetType().Name : "?");
    }
}
