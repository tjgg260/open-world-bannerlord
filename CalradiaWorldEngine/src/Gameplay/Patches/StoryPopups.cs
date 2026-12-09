using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Patches
{
    /// <summary>
    /// War Sails' "Call of the Oceans" pop-up (NavalInitializationCampaignBehavior.OnCharacterCreationIsOver, a sandbox
    /// start): off by default (battle_settings.txt story_popups=0), for free play too. Its inquiry has one button,
    /// Continue, with no action (the DLC passes null), and everything else the method does -- the 6 focus points --
    /// runs before or after the call whatever the player clicks. So the call is replaced (a transpiler on that one
    /// method, not a patch on InformationManager.ShowInquiry, which is small enough to be inlined into its callers) by
    /// <see cref="ShowInquiry"/>: Continue taken at once, its action (if a later DLC version gives it one) run, nothing
    /// shown. story_popups=1 shows it as native.
    /// </summary>
    internal static class StoryPopups
    {
        public static int Suppressed { get; private set; }
        public static string LastSuppressed { get; private set; }

        /// <summary>Stands in for InformationManager.ShowInquiry in the DLC's intro.</summary>
        public static void ShowInquiry(InquiryData data, bool pauseGameActiveState, bool prioritize)
        {
            if (BattleSettings.StoryPopups || data == null)
            {
                InformationManager.ShowInquiry(data, pauseGameActiveState, prioritize);
                return;
            }
            Suppressed++;
            LastSuppressed = data.TitleText;
            Log.Info($"story pop-up \"{data.TitleText}\" not shown (story_popups=0): its \"{data.AffirmativeText}\" taken " +
                     $"({(data.AffirmativeAction != null ? "its action run" : "it has no action")})");
            data.AffirmativeAction?.Invoke();
        }

        /// <summary>Every call to InformationManager.ShowInquiry in the method goes through <see cref="ShowInquiry"/>.</summary>
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            MethodInfo native = typeof(InformationManager).GetMethod(nameof(InformationManager.ShowInquiry), new[] { typeof(InquiryData), typeof(bool), typeof(bool) });
            MethodInfo ours = typeof(StoryPopups).GetMethod(nameof(ShowInquiry), BindingFlags.Static | BindingFlags.Public);
            if (native == null || ours == null)
            {
                // (native null: every call whose operand is not a MethodInfo -- a constructor -- would compare equal and
                // be replaced, invalid IL in the DLC's method.)
                Log.Info($"harmony: {original.DeclaringType?.Name}.{original.Name}: ShowInquiry not found -- story pop-ups left native");
                foreach (CodeInstruction ins in instructions) yield return ins;
                yield break;
            }
            int n = 0;
            foreach (CodeInstruction ins in instructions)
            {
                if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt) && ins.operand as MethodInfo == native)
                {
                    n++;
                    yield return new CodeInstruction(OpCodes.Call, ours) { labels = ins.labels, blocks = ins.blocks };
                    continue;
                }
                yield return ins;
            }
            Log.Info($"harmony: {original.DeclaringType?.Name}.{original.Name}: {n} story pop-up call(s) now go through story_popups");
        }
    }
}
