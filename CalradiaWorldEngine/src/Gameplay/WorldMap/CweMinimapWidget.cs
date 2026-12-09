extern alias vectors;
using System;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Library;
using TaleWorlds.TwoDimension;
using UITexture = TaleWorlds.TwoDimension.Texture;
using Vector2 = vectors::System.Numerics.Vector2;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>
    /// The minimap's disc (R-162; MinimapView writes <see cref="MinimapState"/>, this draws it): the sheet as one square quad about the
    /// player, turned with the camera and cut round by the material's circular mask (SimpleMaterial.CircularMasking*, as native's
    /// Widget.Render sets for CircularClipEnabled: centre = AreaRect's centre, radius in screen pixels); then the marks from the atlas
    /// (a tracked thing beyond the disc on its rim), the north mark on the rim, the player's arrow in the middle and an ink ring round the
    /// edge. Takes no input. Prefab: &lt;CweMinimapWidget/&gt; (registered by type name, as the world map's canvas).
    /// </summary>
    public class CweMinimapWidget : Widget
    {
        private static readonly Color Ink = new Color(0.16f, 0.11f, 0.07f);
        private static readonly Color WaxRed = new Color(0.62f, 0.08f, 0.06f);
        private static readonly Color Parchment = new Color(0.86f, 0.78f, 0.62f);
        private int _renderErrors;

        public CweMinimapWidget(UIContext context) : base(context)
        {
        }

        protected override void OnRender(TwoDimensionContext twoDimensionContext, TwoDimensionDrawContext drawContext)
        {
            base.OnRender(twoDimensionContext, drawContext);
            UITexture sheet = MinimapState.SheetTexture, atlas = MinimapState.Atlas;
            if (!MinimapState.Visible || sheet == null || !sheet.IsValid || atlas == null || !atlas.IsValid || Size.X < 4f || Size.Y < 4f) return;
            try
            {
                float r = Math.Min(Size.X, Size.Y) * 0.5f;
                var c = new Vector2(Size.X * 0.5f, Size.Y * 0.5f);
                Vector2 maskCentre = AreaRect.GetCenter();
                float smooth = 1.5f * _scaleToUse;
                float pxPerUV = MinimapRules.PxPerUV(r, MinimapState.UVPerRadius);
                if (pxPerUV <= 0f) return;
                float turn = MinimapState.TurnDeg;
                int sign = MinimapState.Sign;

                // The parchment under the sheet (the sea and the sheet's border show it), then the sheet, turned about the player.
                var (w0, w1) = MinimapState.CellUV("white");
                Quad(drawContext, atlas, 0f, 0f, Size.X, Size.Y, w0, w1, Parchment, 1f, 0f, 0.5f, 0.5f, maskCentre, r, smooth);
                float half = MinimapRules.SheetHalfUV(r, pxPerUV);
                float side = 2f * half * pxPerUV;
                Vec2 uv = MinimapState.CentreUV;
                Quad(drawContext, sheet, c.X - side * 0.5f, c.Y - side * 0.5f, side, side, new Vec2(uv.x - half, uv.y - half), new Vec2(uv.x + half, uv.y + half),
                     Color.White, 1f, MinimapRules.EngineDeg(turn, sign), 0.5f, 0.5f, maskCentre, r, smooth);

                // The marks.
                foreach (MiniMark mk in MinimapState.Marks)
                {
                    if (!MinimapRules.Place(mk.UV.x - uv.x, mk.UV.y - uv.y, pxPerUV, turn, r, mk.PinToRim, out float x, out float y, out bool onRim)) continue;
                    var (c0, c1) = MinimapState.CellUV(mk.Cell);
                    float s = mk.SizePx * _scaleToUse;
                    Quad(drawContext, atlas, c.X + x - s * 0.5f, c.Y + y - s * 0.5f, s, s, c0, c1, mk.Color, onRim ? mk.Alpha * 0.85f : mk.Alpha,
                         MinimapRules.EngineDeg(mk.VisualDeg, sign), 0.5f, 0.5f, maskCentre, r, smooth);
                }

                // North on the rim: the arrow cell pointing north, wherever north is turned to.
                {
                    MinimapRules.Place(0f, -1e4f, 1f, turn, r, true, out float nx, out float ny, out _);   // (north is -v on the sheet; far off, so pinned to the rim)
                    var (a0, a1) = MinimapState.CellUV("arrow");
                    float s = 13f * _scaleToUse;
                    Quad(drawContext, atlas, c.X + nx - s * 0.5f, c.Y + ny - s * 0.5f, s, s, a0, a1, Ink, 0.95f, MinimapRules.EngineDeg(turn, sign), 0.5f, 0.5f, maskCentre, r, smooth);
                }

                // The player, in the middle.
                {
                    var (a0, a1) = MinimapState.CellUV("arrow");
                    float s = 20f * _scaleToUse;
                    Quad(drawContext, atlas, c.X - s * 0.5f, c.Y - s * 0.5f, s, s, a0, a1, WaxRed, 1f, MinimapRules.EngineDeg(MinimapState.ArrowDeg, sign), 0.5f, 0.5f, maskCentre, r, smooth);
                }

                // The ink ring round the edge (unmasked, a little wider than the disc).
                {
                    var (g0, g1) = MinimapState.CellUV("ring");
                    float s = 2f * r + 4f * _scaleToUse;
                    Quad(drawContext, atlas, c.X - s * 0.5f, c.Y - s * 0.5f, s, s, g0, g1, Ink, 0.9f, 0f, 0.5f, 0.5f, maskCentre, -1f, 0f);
                }
            }
            catch (Exception e)
            {
                if (_renderErrors++ < 3) Log.Info($"minimap: render failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>One textured quad in local pixels (x, y = its unrotated top-left), rotated about its pivot by rotDeg (the engine's
        /// value), cut to the circle (maskRadius in screen pixels; negative: no mask).</summary>
        private void Quad(TwoDimensionDrawContext dc, UITexture tex, float x, float y, float w, float h, Vec2 uv0, Vec2 uv1, Color color, float alpha,
                          float rotDeg, float pivotX, float pivotY, Vector2 maskCentre, float maskRadius, float maskSmooth)
        {
            SimpleMaterial m = dc.CreateSimpleMaterial();
            m.Reset(tex);
            m.NinePatchParameters = SpriteNinePatchParameters.Empty;
            m.OverlayEnabled = false;
            m.CircularMaskingEnabled = maskRadius > 0f;
            if (maskRadius > 0f)
            {
                m.CircularMaskingCenter = maskCentre;
                m.CircularMaskingRadius = maskRadius;
                m.CircularMaskingSmoothingRadius = maskSmooth;
            }
            m.Color = color;
            m.ColorFactor = 1f;
            m.AlphaFactor = alpha * Context.ContextAlpha;
            m.HueFactor = 0f;
            m.SaturationFactor = 0f;
            m.ValueFactor = 0f;
            Rectangle2D rect = Rectangle2D.Create();
            rect.LocalPosition = new Vector2(x, y);
            rect.LocalScale = new Vector2(Math.Max(0.5f, w), Math.Max(0.5f, h));
            rect.LocalPivot = new Vector2(pivotX, pivotY);
            rect.LocalRotation = rotDeg;
            rect.CalculateMatrixFrame(in AreaRect);
            ImageDrawObject q = ImageDrawObject.Create(in rect, in uv0, in uv1);
            dc.Draw(m, in q);
        }
    }
}
