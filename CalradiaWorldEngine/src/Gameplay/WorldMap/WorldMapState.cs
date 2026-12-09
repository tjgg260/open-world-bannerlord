using System.Collections.Generic;
using TaleWorlds.Library;
using UITexture = TaleWorlds.TwoDimension.Texture;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>What a mark is drawn as: an atlas icon (fixed screen size), a stroke along a polyline (pencil or ink
    /// grain), or a ring whose size is on the ground (it scales with the zoom).</summary>
    public enum MarkKind { Icon, Stroke, Ring }

    /// <summary>One thing drawn over the sheet, in texture UV (MAP_UI_ENGINE.md 2: marks are drawn as quads each frame,
    /// never painted into a texture).</summary>
    public sealed class MapMark
    {
        public MarkKind Kind;
        public string Cell = "dot";          // atlas cell (bake.py ATLAS_CELLS)
        public Vec2 UV;                      // icon / ring centre
        public float OffsetX, OffsetY;       // icon: a fixed screen-pixel offset from UV (a tick beside its town)
        public Vec2[] Path;                  // stroke points
        public float SizePx = 24f;           // icon: screen pixels at any zoom; stroke: width in screen pixels
        public float SizeUV;                 // ring: diameter in UV (scales with zoom)
        public float RotationDeg;            // icon rotation (the precise arrow), clockwise from north
        public Color Color = Color.White;
        public float Alpha = 1f;
        public float MinZoom;                // level of detail: shown from this zoom up
        public string Hover;                 // tooltip text when the cursor is over it (icons)
        public string Link;                  // settlement id, for a click (encyclopedia)
    }

    /// <summary>
    /// The open map's shared state: the view (centre in texture UV, zoom), the textures and the marks. The canvas
    /// widget reads it every frame and writes the pan, zoom, hover and clicks back; WorldMapView owns it and rebuilds the
    /// marks at 4 Hz. (A static rather than data-bound widget properties: the widget needs the whole list each frame.)
    /// </summary>
    public static class WorldMapState
    {
        public static WorldMapSheet Sheet;
        public static UITexture SheetTexture, Atlas, Veil;
        public static float CenterU = 0.5f, CenterV = 0.5f, Zoom = 1f, MinZoom = 1f, MaxZoom = 4f;
        public static readonly List<MapMark> Marks = new List<MapMark>();
        /// <summary>Other layers' marks (the Alive world's found places), added to every rebuild of the marks.</summary>
        public static readonly List<System.Func<WorldMapSheet, IEnumerable<MapMark>>> Providers = new List<System.Func<WorldMapSheet, IEnumerable<MapMark>>>();
        public static bool Open;

        /// <summary>Written by the canvas: the UV under the cursor (or invalid), and clicks waiting for the view.</summary>
        public static Vec2 HoverUV = Vec2.Invalid;
        public static Vec2? PendingClick, PendingAltClick;
        public static bool PendingShift;

        public static void ClampView()
        {
            Zoom = MathF.Clamp(Zoom, MinZoom, MaxZoom);
            CenterU = MathF.Clamp(CenterU, 0f, 1f);
            CenterV = MathF.Clamp(CenterV, 0f, 1f);
        }

        /// <summary>Atlas UVs of a named cell.</summary>
        public static (Vec2 Min, Vec2 Max) CellUV(string cell)
        {
            int g = Sheet?.AtlasGrid ?? 8;
            int k = System.Array.IndexOf(Sheet?.AtlasCells ?? new string[0], cell);
            if (k < 0) k = System.Array.IndexOf(Sheet?.AtlasCells ?? new string[0], "dot");
            if (k < 0) k = 0;
            float s = 1f / g, e = 0.5f / (g * 128f);
            return (new Vec2((k % g) * s + e, (k / g) * s + e), new Vec2((k % g + 1) * s - e, (k / g + 1) * s - e));
        }
    }
}
