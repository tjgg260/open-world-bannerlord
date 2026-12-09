namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// far_shells_drop_own_frame (light-4, R-121, 2026-11-25): the loader's scratch scene, which every read walks, is dropped
    /// when full (scratch_batch reads; a shell chunk counts far_shell_scratch_weight). Today the drop runs inline at the
    /// start of the next read, so the frame that reads a heavy chunk also clears the last five: town_V6's chunks 16-19 read
    /// in 42-71 ms as the scratch filled and 29 ms right after another unit emptied it (rm89vc6 pair 20261125_011516 /
    /// _015856; town_B5's shell, read into a fresh scratch, had no chunk over 25 ms). On: a full scratch is dropped on a
    /// frame of its own and the chunk is read on the next. Pure so the offline tests hold the rule.
    /// </summary>
    public static class FarShellRules
    {
        /// <summary>This frame drops the scratch scene instead of reading a chunk.</summary>
        public static bool DropFirst(bool on, bool haveScratch, int inScratch, int fullAt) => on && haveScratch && inScratch >= fullAt;
    }
}
