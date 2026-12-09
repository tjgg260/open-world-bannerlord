namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The water caves' data half (WaterFieldPatch's page + <see cref="DataAt"/>), one constant per word, with no game types.
    /// They must equal DATA_LAYOUT in tools/re/water_field_caves.py, which assembles the caves that read them: the offline test
    /// WaterFieldLayoutTests compares the two, and fails on any literal offset left in WaterFieldPatch.cs, so a merge cannot
    /// write one word where the caves read another (the coordinator 2026-11-15: the hotfix's dry_sea word at +0x28 against V2's
    /// gate_on there).
    /// </summary>
    internal static class WaterFieldLayout
    {
        /// <summary>The data half's offset in the page (the code half runs from 0).</summary>
        public const int DataAt = 0x1000;
        /// <summary>u64: the published field block (0: none, native everywhere).</summary>
        public const int Pub = 0x00;
        /// <summary>u64: the surf listener's return address (0: the surf filter off).</summary>
        public const int SurfRet = 0x08;
        /// <summary>u32: the hit counters on.</summary>
        public const int CntOn = 0x10;
        /// <summary>u32: cave A's hits (people).</summary>
        public const int CntA = 0x14;
        /// <summary>u32: cave B's hits (ships).</summary>
        public const int CntB = 0x18;
        /// <summary>u64: the mission scene the field belongs to.</summary>
        public const int Scene = 0x20;
        /// <summary>u32: water_dry_draw armed (One Water Field V1): cave C skips the underwater volume over DRY, and a hull over DRY
        /// gets no water (the sea is not drawn there).</summary>
        public const int GateOn = 0x28;
        /// <summary>u32: the 0.1.1 hotfix (water_field_ships_dry_sea): a hull over DRY floats on the sea while it is still drawn.</summary>
        public const int DrySea = 0x2C;
        /// <summary>u32: cave C's armed passes, always counted (S5 16-11: the underwater gate never skipped on 1.5.7, chain4h).</summary>
        public const int CntC = 0x30;
        /// <summary>u32: cave C's last WL result (0x10004 = DRY).</summary>
        public const int CRes = 0x34;
        /// <summary>f32 x, y: the camera xy cave C last read at [rsi + 0x158].</summary>
        public const int CXy = 0x38;
        /// <summary>f32 x, y: the camera's xy, written by WaterDryDraw each tick; cave C looks the field up there.</summary>
        public const int CamXy = 0x40;
    }
}
