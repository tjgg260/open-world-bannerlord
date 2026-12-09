namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// map_sheet_window_origin (D084): the traveller sheet (M key) on a window world. The sheet is baked once for the whole map
    /// (GUI/MapTextures, world_size_m 52096), in whole-map scene metres, where scene = map units x 50 with no origin. A window world
    /// such as the valley (rm89vc*) lays its scene from its own corner: scene = map x 50 - (cx0, cy0) = map x 50 - (11396, 16280).
    /// Everything the sheet drew from the valley (the tick at Sargot, the pencilled route, the "about here" ring, quest rings,
    /// rumoured hideouts) therefore landed 11.4 km west and 16.3 km south of its place, out past the south-west coast.
    /// The fix moves a scene point into the sheet's metres by the world's origin, and back for a click; the sheet's own landmarks
    /// and road links come the other way, so every caller keeps using scene metres. A world with a bake of its own (its folder
    /// under GUI/MapTextures, e.g. cwe_naval_x15) is in its own scene metres: no shift. Game-free, so it is tested without the game.
    /// </summary>
    public static class MapSheetFrame
    {
        /// <summary>Sheet metres minus scene metres: the world's origin for the whole map's bake, none for a world's own bake.</summary>
        public static void Offset(float originX, float originY, bool ownBake, out float dx, out float dy)
        {
            if (ownBake || float.IsNaN(originX) || float.IsNaN(originY)) { dx = 0f; dy = 0f; return; }
            dx = originX;
            dy = originY;
        }

        /// <summary>Is this bake folder the world's own (GUI/MapTextures/&lt;scene&gt;) rather than the whole map's?</summary>
        public static bool IsOwnBake(string folder, string scene)
        {
            if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(scene)) return false;
            string f = folder.TrimEnd('\\', '/');
            int cut = f.LastIndexOfAny(new[] { '\\', '/' });
            string last = cut >= 0 ? f.Substring(cut + 1) : f;
            return string.Equals(last, scene, System.StringComparison.OrdinalIgnoreCase);
        }
    }
}
