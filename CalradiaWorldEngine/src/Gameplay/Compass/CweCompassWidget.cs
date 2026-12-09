extern alias vectors;
using System;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Library;
using TaleWorlds.TwoDimension;
using UITexture = TaleWorlds.TwoDimension.Texture;
using Vector2 = vectors::System.Numerics.Vector2;

namespace CalradiaWorldEngine.Gameplay.Compass
{
    /// <summary>
    /// The compass strip (R-95, tools/design/COMPASS.md), drawn by one widget in the manner of <c>CweMapCanvasWidget</c>: the parchment ribbon
    /// (two caps and a stretched middle), ink ticks (tinted quads of the atlas's white cell) every 5 degrees, longer every 15 and at the eight
    /// winds, the four marks of the quarters (a fleur-de-lis north, a cross east, S, W), the sun or the moon where it stands, and the red lubber
    /// mark at the middle. Everything it needs is in <see cref="CompassState"/> (written by CompassView), so a frame costs about 30 quads and no
    /// allocation: no strings, no lists, no LINQ. Prefab: &lt;CweCompassWidget/&gt; (registered by type name like the map's canvas).
    /// </summary>
    public class CweCompassWidget : Widget
    {
        private static readonly Color Ink = new Color(0.165f, 0.125f, 0.09f, 1f);

        public CweCompassWidget(UIContext context) : base(context)
        {
        }

        protected override void OnRender(TwoDimensionContext twoDimensionContext, TwoDimensionDrawContext drawContext)
        {
            base.OnRender(twoDimensionContext, drawContext);
            UITexture atlas = CompassArt.Atlas;
            if (!CompassState.Visible || atlas == null || !atlas.IsValid) return;
            float w = Size.X, h = Size.Y;
            if (w < 40f || h < 8f) return;
            CompassState.Frames++;
            drawContext.PushScissor(in AreaRect);
            try
            {
                // The ribbon: left cap, stretched middle, right cap.
                DrawCell(drawContext, atlas, CompassArt.RibbonLeft, 0f, 0f, h, h, Color.White, 1f);
                DrawCell(drawContext, atlas, CompassArt.RibbonMiddle, h, 0f, Math.Max(1f, w - 2f * h), h, Color.White, 1f);
                DrawCell(drawContext, atlas, CompassArt.RibbonRight, w - h, 0f, h, h, Color.White, 1f);

                float shown = CompassState.Heading + CompassState.Error;     // what the compass reads as the camera's bearing
                float alphaOf = CompassState.Grade == CompassGrade.Crisp ? 1f : CompassState.Grade == CompassGrade.Pale ? 0.65f : 0.5f;
                float u = h / 36f;                                          // the design is 36 px tall; everything scales with the height
                float baseY = 0.86f * h;
                float half = CompassRules.WindowDeg * 0.5f;

                // Ticks (and the four marks) at the compass's own bearings.
                int first = (int)Math.Floor((shown - half) / 5f) * 5, last = (int)Math.Ceiling((shown + half) / 5f) * 5;
                for (int b = first; b <= last; b += 5)
                {
                    int kind = CompassRules.TickKind(b);
                    if (kind == 0) continue;
                    float off = b - shown;
                    float fade = CompassRules.EdgeFade(off);
                    if (fade <= 0f) continue;
                    if (CompassState.Grade == CompassGrade.Dotted && kind == 1 && ((b / 5) & 1) != 0) continue;   // a hidden sky: the short ticks dotted
                    float x = w * 0.5f + CompassRules.XOf(off, w);
                    float tw = kind == 3 ? 2.6f * u : kind == 2 ? 1.8f * u : 1.3f * u;
                    float th = kind == 3 ? 0.30f * h : kind == 2 ? 0.22f * h : 0.13f * h;
                    DrawCell(drawContext, atlas, CompassArt.White, x - tw * 0.5f, baseY - th, tw, th, Ink, fade * alphaOf);
                    int bearing = ((b % 360) + 360) % 360;
                    if (bearing % 90 == 0)
                    {
                        int glyph = bearing == 0 ? CompassArt.Fleur : bearing == 90 ? CompassArt.Cross : bearing == 180 ? CompassArt.LetterS : CompassArt.LetterW;
                        float s = 0.52f * h;
                        float wobble = bearing == 0 && CompassState.Grade == CompassGrade.Dotted ? (float)Math.Sin(CompassState.Frames * 0.07f) * 1.5f * u : 0f;
                        DrawCell(drawContext, atlas, glyph, x - s * 0.5f, baseY - th - s - 0.02f * h + wobble, s, s, Color.White, fade * Math.Max(alphaOf, 0.75f));
                    }
                }

                // The sky is real, so the sun and the moon stand at their true bearings, whatever the compass reads.
                float headingTrue = CompassState.Heading;
                if (CompassState.SunUp) DrawBody(drawContext, atlas, CompassArt.Sun, CompassState.SunBearing, headingTrue, w, h);
                if (CompassState.MoonUp) DrawBody(drawContext, atlas, CompassArt.Moon, CompassState.MoonBearing, headingTrue, w, h);

                // The lubber mark at the middle, tip down; a needle over it when one is carried.
                float p = 0.36f * h;
                DrawCell(drawContext, atlas, CompassArt.Pointer, w * 0.5f - p * 0.5f, 0f, p, p, Color.White, 1f);
                if (CompassState.HasNeedle) DrawCell(drawContext, atlas, CompassArt.Needle, w * 0.5f - p * 0.45f, 0.30f * h, p * 0.9f, p * 1.3f, Color.White, 1f);
            }
            finally
            {
                drawContext.PopScissor();
            }
        }

        private void DrawBody(TwoDimensionDrawContext dc, UITexture atlas, int cell, float bearing, float heading, float w, float h)
        {
            float off = CompassRules.OffsetOf(bearing, heading);
            float fade = CompassRules.EdgeFade(off);
            if (fade <= 0f) return;
            float s = 0.46f * h;
            float x = w * 0.5f + CompassRules.XOf(off, w);
            DrawCell(dc, atlas, cell, x - s * 0.5f, 0.30f * h - s * 0.5f, s, s, Color.White, fade);
        }

        /// <summary>One cell of the atlas as a quad at local pixels (x, y = top-left), tinted, with an alpha.</summary>
        private void DrawCell(TwoDimensionDrawContext dc, UITexture atlas, int cell, float x, float y, float cw, float ch, Color color, float alpha)
        {
            CompassArt.CellUV(cell, out Vec2 uv0, out Vec2 uv1);
            SimpleMaterial m = dc.CreateSimpleMaterial();
            m.Reset(atlas);
            m.NinePatchParameters = SpriteNinePatchParameters.Empty;
            m.OverlayEnabled = false;
            m.CircularMaskingEnabled = false;
            m.Color = color;
            m.ColorFactor = 1f;
            m.AlphaFactor = alpha * Context.ContextAlpha;
            m.HueFactor = 0f;
            m.SaturationFactor = 0f;
            m.ValueFactor = 0f;
            Rectangle2D r = Rectangle2D.Create();
            r.LocalPosition = new Vector2(x, y);
            r.LocalScale = new Vector2(Math.Max(0.5f, cw), Math.Max(0.5f, ch));
            r.LocalPivot = new Vector2(0f, 0f);
            r.LocalRotation = 0f;
            r.CalculateMatrixFrame(in AreaRect);
            ImageDrawObject q = ImageDrawObject.Create(in r, in uv0, in uv1);
            dc.Draw(m, in q);
        }
    }
}
