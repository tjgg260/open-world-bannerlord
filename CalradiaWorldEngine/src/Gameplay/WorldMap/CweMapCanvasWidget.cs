extern alias vectors;
using System;
using TaleWorlds.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Library;
using TaleWorlds.TwoDimension;
using UITexture = TaleWorlds.TwoDimension.Texture;
using Vector2 = vectors::System.Numerics.Vector2;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>
    /// The map, drawn by one widget (MAP_UI_ENGINE.md, recommended approach): the visible window of the sheet as one
    /// UV-cropped quad, the fog veil over it, then every mark of <see cref="WorldMapState.Marks"/> as quads -- icons from
    /// the atlas (rotated for the precise arrow), strokes as thin rotated quads with a pencil or ink grain, rings sized on
    /// the ground. It owns pan (left drag), zoom (wheel, about the cursor), hover and clicks; the view handles the keys.
    /// At zoom 1 the whole sheet fits the widget's shorter side. Prefab: &lt;CweMapCanvasWidget/&gt; (registered by type name).
    /// </summary>
    public class CweMapCanvasWidget : Widget
    {
        private bool _dragging;
        private Vector2 _dragLast;
        private float _dragMoved;

        public CweMapCanvasWidget(UIContext context) : base(context)
        {
        }

        /// <summary>The canvas of the open map (tests check the layout around it).</summary>
        public static CweMapCanvasWidget Current { get; private set; }

        protected override void OnConnectedToRoot()
        {
            base.OnConnectedToRoot();
            Current = this;
        }

        protected override void OnDisconnectedFromRoot()
        {
            if (Current == this) Current = null;
            base.OnDisconnectedFromRoot();
        }

        private float Fit => Math.Max(1f, Math.Min(Size.X, Size.Y));

        private float Scale => WorldMapState.Zoom * Fit;

        /// <summary>Texture UV -> local pixels in this widget.</summary>
        public Vector2 UVToLocal(Vec2 uv) =>
            new Vector2(Size.X * 0.5f + (uv.x - WorldMapState.CenterU) * Scale, Size.Y * 0.5f + (uv.y - WorldMapState.CenterV) * Scale);

        public Vec2 LocalToUV(Vector2 local) =>
            new Vec2(WorldMapState.CenterU + (local.X - Size.X * 0.5f) / Scale, WorldMapState.CenterV + (local.Y - Size.Y * 0.5f) / Scale);

        private Vector2 MouseLocal => EventManager.MousePosition - GlobalPosition;

        protected override void OnUpdate(float dt)
        {
            base.OnUpdate(dt);
            if (!WorldMapState.Open || Size.X < 1f || Size.Y < 1f) return;
            Vector2 m = MouseLocal;
            bool inside = m.X >= 0 && m.Y >= 0 && m.X <= Size.X && m.Y <= Size.Y;
            WorldMapState.HoverUV = inside ? LocalToUV(m) : Vec2.Invalid;
            if (_dragging)
            {
                Vector2 p = EventManager.MousePosition;
                Vector2 d = p - _dragLast;
                _dragLast = p;
                _dragMoved += Math.Abs(d.X) + Math.Abs(d.Y);
                WorldMapState.CenterU -= d.X / Scale;
                WorldMapState.CenterV -= d.Y / Scale;
                WorldMapState.ClampView();
            }
        }

        protected override void OnMousePressed()
        {
            base.OnMousePressed();
            _dragging = true;
            _dragMoved = 0f;
            _dragLast = EventManager.MousePosition;
        }

        protected override void OnMouseReleased(bool isFromInput)
        {
            base.OnMouseReleased(isFromInput);
            if (_dragging && _dragMoved < 5f) WorldMapState.PendingClick = LocalToUV(MouseLocal);
            _dragging = false;
        }

        protected override void OnMouseAlternatePressed()
        {
            base.OnMouseAlternatePressed();
            WorldMapState.PendingAltClick = LocalToUV(MouseLocal);
        }

        protected override void OnMouseScroll()
        {
            base.OnMouseScroll();
            float delta = EventManager.DeltaMouseScroll;
            if (Math.Abs(delta) < 1e-3f) return;
            ZoomAbout(MouseLocal, delta > 0 ? 1.2f : 1f / 1.2f);
        }

        /// <summary>Zooms by a factor keeping the UV under a local point where it is.</summary>
        public void ZoomAbout(Vector2 local, float factor)
        {
            Vec2 before = LocalToUV(local);
            WorldMapState.Zoom *= factor;
            WorldMapState.ClampView();
            Vec2 after = LocalToUV(local);
            WorldMapState.CenterU += before.x - after.x;
            WorldMapState.CenterV += before.y - after.y;
            WorldMapState.ClampView();
        }

        public void ZoomAboutCentre(float factor) => ZoomAbout(new Vector2(Size.X * 0.5f, Size.Y * 0.5f), factor);

        protected override void OnRender(TwoDimensionContext twoDimensionContext, TwoDimensionDrawContext drawContext)
        {
            base.OnRender(twoDimensionContext, drawContext);
            UITexture sheet = WorldMapState.SheetTexture;
            if (!WorldMapState.Open || sheet == null || !sheet.IsValid) return;
            drawContext.PushScissor(in AreaRect);
            try
            {
                // The sheet: only the part inside the widget, with the matching UV window.
                Vector2 tl = UVToLocal(new Vec2(0f, 0f)), br = UVToLocal(new Vec2(1f, 1f));
                float x0 = Math.Max(0f, tl.X), y0 = Math.Max(0f, tl.Y), x1 = Math.Min(Size.X, br.X), y1 = Math.Min(Size.Y, br.Y);
                if (x1 > x0 && y1 > y0)
                {
                    Vec2 uv0 = LocalToUV(new Vector2(x0, y0)), uv1 = LocalToUV(new Vector2(x1, y1));
                    Quad(drawContext, sheet, x0, y0, x1 - x0, y1 - y0, uv0, uv1, Color.White, 1f, 0f, 0f, 0f);
                    UITexture veil = WorldMapState.Veil;
                    if (veil != null && veil.IsValid) Quad(drawContext, veil, x0, y0, x1 - x0, y1 - y0, uv0, uv1, Color.White, 1f, 0f, 0f, 0f);
                }
                UITexture atlas = WorldMapState.Atlas;
                if (atlas == null || !atlas.IsValid) return;
                foreach (MapMark mk in WorldMapState.Marks)
                {
                    if (WorldMapState.Zoom < mk.MinZoom) continue;
                    var (c0, c1) = WorldMapState.CellUV(mk.Cell);
                    switch (mk.Kind)
                    {
                        case MarkKind.Icon:
                        {
                            Vector2 p = UVToLocal(mk.UV) + new Vector2(mk.OffsetX, mk.OffsetY) * _scaleToUse;
                            float s = mk.SizePx * _scaleToUse;
                            if (p.X < -s || p.Y < -s || p.X > Size.X + s || p.Y > Size.Y + s) break;
                            Quad(drawContext, atlas, p.X - s * 0.5f, p.Y - s * 0.5f, s, s, c0, c1, mk.Color, mk.Alpha, mk.RotationDeg, 0.5f, 0.5f);
                            break;
                        }
                        case MarkKind.Ring:
                        {
                            Vector2 p = UVToLocal(mk.UV);
                            float s = Math.Max(6f, mk.SizeUV * Scale);
                            if (p.X < -s || p.Y < -s || p.X > Size.X + s || p.Y > Size.Y + s) break;
                            Quad(drawContext, atlas, p.X - s * 0.5f, p.Y - s * 0.5f, s, s, c0, c1, mk.Color, mk.Alpha, 0f, 0.5f, 0.5f);
                            break;
                        }
                        case MarkKind.Stroke:
                        {
                            if (mk.Path == null || mk.Path.Length < 2) break;
                            float wpx = mk.SizePx * _scaleToUse;
                            Vector2 a = UVToLocal(mk.Path[0]);
                            for (int k = 1; k < mk.Path.Length; k++)
                            {
                                Vector2 b = UVToLocal(mk.Path[k]);
                                Vector2 d = b - a;
                                float len = d.Length();
                                if (len > 0.5f && !(Math.Max(a.X, b.X) < 0 || Math.Min(a.X, b.X) > Size.X || Math.Max(a.Y, b.Y) < 0 || Math.Min(a.Y, b.Y) > Size.Y))
                                {
                                    float ang = (float)(Math.Atan2(d.Y, d.X) * 180.0 / Math.PI);
                                    // a quad from a, length along x, width across, rotated about its left-middle point
                                    Quad(drawContext, atlas, a.X, a.Y - wpx * 0.5f, len + wpx * 0.3f, wpx, c0, c1, mk.Color, mk.Alpha, ang, 0f, 0.5f);
                                }
                                a = b;
                            }
                            break;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                if (_renderErrors++ < 3) Log.Info($"world map: canvas render failed: {e.GetType().Name}: {e.Message}");
            }
            finally
            {
                drawContext.PopScissor();
            }
        }

        private int _renderErrors;

        /// <summary>One textured quad in local pixels (x, y = its unrotated top-left), rotated about its pivot (fractions
        /// of its size) by rotDeg (Rectangle2D.LocalRotation, degrees).</summary>
        private void Quad(TwoDimensionDrawContext dc, UITexture tex, float x, float y, float w, float h, Vec2 uv0, Vec2 uv1,
                          Color color, float alpha, float rotDeg, float pivotX, float pivotY)
        {
            SimpleMaterial m = dc.CreateSimpleMaterial();
            m.Reset(tex);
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
            r.LocalScale = new Vector2(Math.Max(0.5f, w), Math.Max(0.5f, h));
            r.LocalPivot = new Vector2(pivotX, pivotY);
            r.LocalRotation = rotDeg;
            r.CalculateMatrixFrame(in AreaRect);
            ImageDrawObject q = ImageDrawObject.Create(in r, in uv0, in uv1);
            dc.Draw(m, in q);
        }
    }
}
