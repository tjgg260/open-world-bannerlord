using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Save;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>The longest the word waits for the calm rule after the request (its window is 60 s).</summary>
        private const float CalmWordLeadS = 20f;

        /// <summary>
        /// play:autosave_calm (D087, autosave_calm_late_s): a due autosave that no menu, talk or screen comes for is made at a
        /// calm frame once it has been due autosave_calm_late_s.
        /// - It runs at the profile's value: the batch's 900 is fine, and so is set:autosave_calm_late_s=30. The off arm is =0.
        /// - The word asks for an autosave the way the game's own timer does, then leaves the player in the street with no
        ///   menu, talk or screen for up to 60 s.
        /// - When late_s is longer than the window can wait (vc13 run 20261130_223601: 900 s, FAIL after 60 s), the word ages
        ///   the due save to 20 s short of late_s (SaveService.TestAgeDue). That skips the waiting, not the decision: the calm
        ///   check (no field, talk, menu or blocker) still decides the frame, as in play.
        /// - PASS with the switch on: the save is made by the calm rule (SaveService.CalmSaves, not the wait-menu rule),
        ///   no sooner than late_s after it fell due and within 10 s of it; the log says "made at a calm frame".
        /// - With it off: nothing is saved in the 60 s (the old rule waits for a menu).
        /// - The save goes to a cwe_test_ file the test deletes.
        /// </summary>
        private IEnumerable<float> AutosaveCalm()
        {
            float lateS = BattleSettings.AutoSaveCalmLateS;
            Record($"  autosave_calm_late_s {lateS:F0} as launched, autosave_wait_menus_s {BattleSettings.AutoSaveWaitMenusS:F0}");
            yield return 3f;
            int before = SaveService.AutoSaves, calmBefore = SaveService.CalmSaves;
            SaveService.Request("timer", timer: true);
            Check(SaveService.Due != null, $"an autosave is due ({SaveService.Due ?? "none"})");
            float lead = lateS;                                   // seconds the calm rule should take from here
            if (lateS > CalmWordLeadS)
            {
                SaveService.TestAgeDue(lateS - CalmWordLeadS);
                lead = CalmWordLeadS;
                Record($"  the due save aged to {lateS - CalmWordLeadS:F0} s (late_s {lateS:F0} is longer than the word's 60 s); the calm rule decides the rest");
            }
            float waited = 0f;
            while (waited < 60f && SaveService.AutoSaves == before)
            {
                yield return 1f;
                waited += 1f;
            }
            bool saved = SaveService.AutoSaves > before;
            bool byCalm = SaveService.CalmSaves > calmBefore;
            if (lateS > 0f)
                Check(saved && byCalm && waited >= lead - 1.5f && waited <= lead + 10f,
                      $"with autosave_calm_late_s {lateS:F0} the due save was made by the calm rule {waited:F0} s after the request, {lead:F0} s expected " +
                      $"(saved {saved}, by the calm rule {byCalm}, last {SaveService.LastAutoSave ?? "none"})");
            else
                Check(!saved, $"with autosave_calm_late_s 0 no save is made in 60 s with no menu (saved {saved}; the old rule)");
            for (int i = 0; i < 20 && SaveService.IsSaving; i++) yield return 0.5f;
            Check(WorldRunning(), "world running");
        }
    }
}
