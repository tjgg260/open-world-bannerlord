using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.Library;
using UITexture = TaleWorlds.TwoDimension.Texture;

namespace CalradiaWorldEngine.Gameplay.Compass
{
    /// <summary>
    /// What the compass strip draws, written by <see cref="CompassView"/> (the heading every frame, the rest once a second) and read by
    /// <see cref="CweCompassWidget"/> in its render: plain static fields, so nothing goes through ViewModel property changes (each one allocates
    /// event arguments and re-lays-out the tree) at frame rate.
    /// </summary>
    internal static class CompassState
    {
        /// <summary>The strip is on screen (the layer is shown and nothing else is in the player's way).</summary>
        public static bool Visible;

        /// <summary>Where the camera faces, degrees clockwise from north (+y), and the error the compass has now (D12), so it reads Heading + Error.</summary>
        public static float Heading, Error;

        /// <summary>The wander's current amplitude (degrees, eased) and how the strip is inked for it.</summary>
        public static float Amplitude;
        public static CompassGrade Grade;

        /// <summary>The sun and the moon: their true bearings, and whether each is up and can be seen (so is drawn).</summary>
        public static float SunBearing, MoonBearing;
        public static bool SunUp, MoonUp;

        /// <summary>The player carries a needle (compass_item): the needle mark stands at the pointer.</summary>
        public static bool HasNeedle;

        /// <summary>Tests read these.</summary>
        public static int Frames;
        public static string LastSky = "";

        public static void Reset()
        {
            Visible = false;
            Heading = Error = Amplitude = 0f;
            Grade = CompassGrade.Crisp;
            SunUp = MoonUp = HasNeedle = false;
        }
    }

    /// <summary>The compass's art: one 512 x 128 atlas of 64 x 64 cells, drawn by tools/ui/make_compass_art.py (keep the cell numbers equal).</summary>
    internal static class CompassArt
    {
        public const string FolderName = "CompassTextures", PngFile = "cwe_compass_atlas_v1.png", DdsFile = "cwe_compass_atlas_v1.dds";
        public const int Cell = 64, Cols = 8, Rows = 2;

        // row 0
        public const int RibbonLeft = 0, RibbonMiddle = 1, RibbonRight = 2, White = 3, Rosette = 4;
        // row 1 (index = row * Cols + column)
        public const int Fleur = 8, Cross = 9, LetterS = 10, LetterW = 11, Sun = 12, Moon = 13, Pointer = 14, Needle = 15;

        public static UITexture Atlas { get; private set; }
        public static string LastError { get; private set; }

        /// <summary>Loads the atlas from the module's GUI/CompassTextures (the PNG, else the DDS of the same pixels), through the map's loader.</summary>
        public static bool Load()
        {
            if (Atlas != null && Atlas.IsValid) return true;
            string dir = System.IO.Path.Combine(ModulePaths.Own, "GUI", FolderName);
            Atlas = WorldMap.WorldMapTextures.Get(dir, PngFile) ?? WorldMap.WorldMapTextures.Get(dir, DdsFile);
            if (Atlas == null || !Atlas.IsValid)
            {
                LastError = $"the compass atlas is not in {dir} (or did not load: {WorldMap.WorldMapTextures.LastError})";
                Log.Info("compass: " + LastError);
                Atlas = null;
                return false;
            }
            LastError = null;
            return true;
        }

        /// <summary>The UV rectangle of a cell, inset half a texel so neighbouring cells do not bleed in.</summary>
        public static void CellUV(int index, out Vec2 uv0, out Vec2 uv1)
        {
            int cx = index % Cols, cy = index / Cols;
            float tw = 1f / (Cell * Cols), th = 1f / (Cell * Rows);
            uv0 = new Vec2(cx * Cell * tw + tw * 0.5f, cy * Cell * th + th * 0.5f);
            uv1 = new Vec2((cx + 1) * Cell * tw - tw * 0.5f, (cy + 1) * Cell * th - th * 0.5f);
        }
    }
}
