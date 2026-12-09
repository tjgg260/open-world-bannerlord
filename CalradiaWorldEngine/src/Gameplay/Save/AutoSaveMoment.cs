namespace CalradiaWorldEngine.Gameplay.Save
{
    /// <summary>
    /// When a due autosave is made (D064, light-4 2026-11-24). A save freezes one frame for 1.0-2.1 s: native
    /// SaveContext serializes ~1,400 parties (S2's save_trace: CollectSaveDatas 836 of 1196 ms, 650 MB allocated; every
    /// behaviour's SyncData together 53 ms). The cost is native; the lever is the moment.
    /// <list type="bullet">
    /// <item><b>Off (autosave_wait_menus_s=0, today):</b> under an open wait menu, or the frame the world comes back from
    /// a menu, a talk or a screen -- the frame the player gets control back, so the walk-in to Sargot stops for a second.</item>
    /// <item><b>On (autosave_wait_menus_s=S):</b> only under an open wait menu (resting, waiting in town, captivity), where
    /// the hours are passing and nothing is the player's to move. A save that has waited S real seconds for one falls
    /// back to today's moment, so a player who never rests is still saved.</item>
    /// </list>
    /// Pure (no game types) so the offline tests hold the rule.
    /// </summary>
    public static class AutoSaveMoment
    {
        /// <param name="waitMenu">a wait menu is open over the world this frame</param>
        /// <param name="returning">the world is back this frame from a menu, a talk or a screen</param>
        /// <param name="dueForS">real seconds the save has been due</param>
        /// <param name="waitMenusS">autosave_wait_menus_s: 0 = today's rule</param>
        public static bool Now(bool waitMenu, bool returning, double dueForS, float waitMenusS)
        {
            if (waitMenu) return true;
            if (!returning) return false;
            return waitMenusS <= 0f || dueForS >= waitMenusS;
        }

        /// <summary>
        /// autosave_calm_late_s (D087): a save that no menu, talk or screen ever came for. The valley can be ridden and fought
        /// for 20-30 minutes with no menu at all, and a save tried at the one return there was found the field of bodies open
        /// and was refused, so nothing was saved. With <paramref name="lateS"/> &gt; 0 a due save is also made at a calm frame
        /// (no fight, no encounter, no menu, no talk, no field of bodies open): the frame the field of bodies is brought in (a
        /// natural beat after a fight), or any calm frame once it has been due <paramref name="lateS"/> seconds. 0: off.
        /// </summary>
        /// <param name="calm">nothing blocks a save and the field of bodies is not open</param>
        /// <param name="fieldJustClosed">the field of bodies was open last frame and is closed now</param>
        public static bool NowOrCalm(bool waitMenu, bool returning, double dueForS, float waitMenusS, bool calm, bool fieldJustClosed, float lateS)
        {
            if (Now(waitMenu, returning, dueForS, waitMenusS)) return true;
            if (!(lateS > 0f) || !calm) return false;
            return fieldJustClosed || dueForS >= lateS;
        }
    }
}
