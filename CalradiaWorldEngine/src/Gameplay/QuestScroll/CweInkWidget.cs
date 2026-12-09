extern alias vectors;
using System;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Library;
using TaleWorlds.TwoDimension;
using NativeTexture = TaleWorlds.Engine.Texture;
using UITexture = TaleWorlds.TwoDimension.Texture;
using Vector2 = vectors::System.Numerics.Vector2;

namespace CalradiaWorldEngine.Gameplay.QuestScroll
{
    /// <summary>
    /// Pen and pencil marks on the quest scroll (Gameplay/QuestScroll), drawn by hand: each stroke a few short segments
    /// with a little wobble (seeded, so a mark keeps its shape), as the world map's canvas draws its pencil roads.
    /// Prefab: &lt;CweInkWidget Mark="..." /&gt; (registered by type name). Marks:
    /// <list type="bullet">
    /// <item>Rule: a line across the widget (under a heading, between columns: Vertical="true");</item>
    /// <item>Strike: a line struck through the middle (a finished quest's name);</item>
    /// <item>Tick: a checkmark;</item>
    /// <item>Box: a little square, for a tick to go in;</item>
    /// <item>Tally: pencil tally marks for CurrentProgress of TargetProgress (strokes in fives; the ones still to do
    /// faint); past <see cref="MaxTally"/> a pencilled bar instead. It hides itself when the task is done (the native
    /// QuestProgressVisualWidget beside it shows the tick).</item>
    /// </list>
    /// </summary>
    public class CweInkWidget : Widget
    {
        public const int MaxTally = 40;
        private static NativeTexture _white;
        private static UITexture _whiteUI;
        private int _errors;

        public CweInkWidget(UIContext context) : base(context)
        {
        }

        public string Mark { get; set; } = "Rule";
        public string InkColor { get; set; } = "#2E1E12FF";
        public float Thickness { get; set; } = 2f;
        public float InkAlpha { get; set; } = 0.85f;
        public bool Vertical { get; set; }
        public int Seed { get; set; } = 7;
        public int CurrentProgress { get; set; }
        public int TargetProgress { get; set; }

        private static UITexture White
        {
            get
            {
                if (_whiteUI != null) return _whiteUI;
                var px = new byte[4 * 4 * 4];
                for (int i = 0; i < px.Length; i++) px[i] = 255;
                _white = NativeTexture.CreateFromByteArray(px, 4, 4);
                _whiteUI = _white == null ? null : new UITexture(new EngineTexture(_white));
                return _whiteUI;
            }
        }

        protected override void OnRender(TwoDimensionContext twoDimensionContext, TwoDimensionDrawContext drawContext)
        {
            base.OnRender(twoDimensionContext, drawContext);
            UITexture tex = White;
            if (tex == null || Size.X < 1f || Size.Y < 1f) return;
            try
            {
                Color ink = Color.ConvertStringToColor(InkColor);
                float w = Size.X, h = Size.Y, t = Thickness * _scaleToUse;
                switch (Mark)
                {
                    case "Rule":
                        if (Vertical) Line(drawContext, tex, new Vector2(w * 0.5f, 0f), new Vector2(w * 0.5f, h), t, ink, InkAlpha, Seed);
                        else Line(drawContext, tex, new Vector2(0f, h * 0.5f), new Vector2(w, h * 0.5f), t, ink, InkAlpha, Seed);
                        break;
                    case "Strike":
                        Line(drawContext, tex, new Vector2(w * 0.01f, h * 0.55f), new Vector2(w * 0.97f, h * 0.45f), t, ink, InkAlpha, Seed);
                        break;
                    case "Tick":
                        Line(drawContext, tex, new Vector2(w * 0.12f, h * 0.55f), new Vector2(w * 0.4f, h * 0.88f), t * 1.3f, ink, InkAlpha, Seed);
                        Line(drawContext, tex, new Vector2(w * 0.38f, h * 0.88f), new Vector2(w * 0.92f, h * 0.1f), t * 1.1f, ink, InkAlpha, Seed + 1);
                        break;
                    case "Box":
                        float s = Math.Min(w, h) * 0.9f, x0 = (w - s) * 0.5f, y0 = (h - s) * 0.5f;
                        Line(drawContext, tex, new Vector2(x0, y0), new Vector2(x0 + s, y0), t, ink, InkAlpha, Seed);
                        Line(drawContext, tex, new Vector2(x0 + s, y0), new Vector2(x0 + s, y0 + s), t, ink, InkAlpha, Seed + 1);
                        Line(drawContext, tex, new Vector2(x0 + s, y0 + s), new Vector2(x0, y0 + s), t, ink, InkAlpha, Seed + 2);
                        Line(drawContext, tex, new Vector2(x0, y0 + s), new Vector2(x0, y0), t, ink, InkAlpha, Seed + 3);
                        break;
                    case "Tally":
                        Tally(drawContext, tex, w, h, t, ink);
                        break;
                }
            }
            catch (Exception e)
            {
                if (_errors++ < 3) Log.Info($"quest scroll: ink mark failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Strokes in fives (four down, one across), drawn left to right from the middle; the ones still to
        /// do faint. A long count is a pencilled bar with the done part gone over twice.</summary>
        private void Tally(TwoDimensionDrawContext dc, UITexture tex, float w, float h, float t, Color ink)
        {
            int target = Math.Max(0, TargetProgress), done = Math.Max(0, Math.Min(CurrentProgress, target));
            if (target == 0 || done >= target) return;
            float top = h * 0.12f, bottom = h * 0.88f;
            if (target > MaxTally)
            {
                float len = w * 0.9f, x0 = w * 0.05f, y = h * 0.5f;
                Line(dc, tex, new Vector2(x0, y), new Vector2(x0 + len, y), t, ink, InkAlpha * 0.25f, Seed);
                float doneLen = len * done / target;
                if (doneLen > 1f)
                {
                    Line(dc, tex, new Vector2(x0, y - t * 0.6f), new Vector2(x0 + doneLen, y - t * 0.6f), t, ink, InkAlpha, Seed + 1);
                    Line(dc, tex, new Vector2(x0, y + t * 0.6f), new Vector2(x0 + doneLen, y + t * 0.6f), t, ink, InkAlpha, Seed + 2);
                }
                Line(dc, tex, new Vector2(x0 + doneLen, top), new Vector2(x0 + doneLen, bottom), t, ink, InkAlpha, Seed + 3);
                return;
            }
            float step = Math.Max(6f, Math.Min(12f, h * 0.3f)) * _scaleToUse, gap = step * 1.2f;
            int groups = (target + 4) / 5;
            float total = target * step + groups * gap;
            float x = Math.Max(0f, (w - total) * 0.5f);
            for (int i = 0; i < target; i++)
            {
                float a = i < done ? InkAlpha : InkAlpha * 0.18f;
                int inGroup = i % 5;
                if (inGroup < 4)
                {
                    Line(dc, tex, new Vector2(x, top), new Vector2(x + step * 0.15f, bottom), t, ink, a, Seed + i);
                    x += step;
                }
                else
                {
                    // the fifth: across the four before it
                    Line(dc, tex, new Vector2(x - step * 4.2f, bottom - (bottom - top) * 0.25f), new Vector2(x + step * 0.1f, top + (bottom - top) * 0.2f), t, ink, a, Seed + i);
                }
                if (inGroup == 4 || i == target - 1) x += gap;
            }
        }

        /// <summary>A hand-drawn stroke: 4 segments with a little seeded wobble across the line.</summary>
        private void Line(TwoDimensionDrawContext dc, UITexture tex, Vector2 a, Vector2 b, float t, Color color, float alpha, int seed)
        {
            Vector2 d = b - a;
            float len = d.Length();
            if (len < 0.5f) return;
            Vector2 n = new Vector2(-d.Y / len, d.X / len);
            const int parts = 4;
            Vector2 prev = a;
            var rnd = new Random(seed * 7919 + (int)(a.X * 3 + a.Y * 5));
            for (int k = 1; k <= parts; k++)
            {
                float f = (float)k / parts;
                float wob = k == parts ? 0f : ((float)rnd.NextDouble() - 0.5f) * Math.Min(2.4f, len * 0.02f + 0.6f);
                Vector2 p = a + d * f + n * wob;
                Segment(dc, tex, prev, p, t * (0.85f + 0.3f * (float)rnd.NextDouble()), color, alpha);
                prev = p;
            }
        }

        private void Segment(TwoDimensionDrawContext dc, UITexture tex, Vector2 a, Vector2 b, float t, Color color, float alpha)
        {
            Vector2 d = b - a;
            float len = d.Length();
            if (len < 0.3f) return;
            float ang = (float)(Math.Atan2(d.Y, d.X) * 180.0 / Math.PI);
            SimpleMaterial m = dc.CreateSimpleMaterial();
            m.Reset(tex);
            m.NinePatchParameters = SpriteNinePatchParameters.Empty;
            m.OverlayEnabled = false;
            m.CircularMaskingEnabled = false;
            m.Color = color;
            m.ColorFactor = 1f;
            m.AlphaFactor = alpha * Context.ContextAlpha * AlphaFactor;
            m.HueFactor = 0f;
            m.SaturationFactor = 0f;
            m.ValueFactor = 0f;
            Rectangle2D r = Rectangle2D.Create();
            r.LocalPosition = new Vector2(a.X, a.Y - t * 0.5f);
            r.LocalScale = new Vector2(len + t * 0.4f, Math.Max(0.6f, t));
            r.LocalPivot = new Vector2(0f, 0.5f);
            r.LocalRotation = ang;
            r.CalculateMatrixFrame(in AreaRect);
            Vec2 uv0 = new Vec2(0f, 0f), uv1 = new Vec2(1f, 1f);
            ImageDrawObject q = ImageDrawObject.Create(in r, in uv0, in uv1);
            dc.Draw(m, in q);
        }
    }
}
