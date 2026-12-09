using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// pop_view (D069, D075; the user 2026-11-27: "I do want there to be no visible pop in for anything"): whether a thing may appear
    /// or vanish at a spot without the player seeing it happen. The player moment: riding toward Sargot, the travellers on the road
    /// ahead are already walking when he first makes them out, and the deer on the far slope go over the brow, never blink out.
    /// <para>The old rule (PartyPresence.Hidden) counted anything past 200 m from the camera as unseen, so parties, townsfolk, dogs,
    /// hideout men and (past 380 m) animals came and went in plain view out to 700 m: in the R1 ride of 11-27 (run 20261127_071234)
    /// 36 of 40 party shows were at 200-700 m. Now a spot past <see cref="NearMetres"/> is unseen only when it is outside the
    /// camera's view cone, or the thing would be under <see cref="MinPixels"/> pixels tall on a 1080-line screen with the camera's
    /// real field of view (zoom included), or the land (or something solid twice over) hides its top from the camera.</para>
    /// Game-free, so the rule is tested without the game; the rays and the camera are PartyPresence.PopView's.
    /// </summary>
    public static class PopView
    {
        /// <summary>Within this the old rule stands: in the view cone is seen, no ray.</summary>
        public const float NearMetres = 200f;
        /// <summary>Under this many pixels tall on a <see cref="ScreenLines"/>-line screen a thing counts as unseen (the Relay's bar, 11-27).</summary>
        public const float MinPixels = 4f;
        public const float ScreenLines = 1080f;
        /// <summary>The old cone's half angle; a wider screen widens it to its corners plus <see cref="MarginDegrees"/>.</summary>
        public const float BaseHalfConeDegrees = 70f;
        public const float MarginDegrees = 10f;
        /// <summary>A man on a horse, the tallest of the common walkers: what a spot is judged for when the caller names no size.</summary>
        public const float RiderMetres = 2.6f;
        /// <summary>A bird flock, judged as one thing a little larger than a bird (a cloud of dots reads as more than one).</summary>
        public const float FlockMetres = 2f;
        /// <summary>The native combat camera's vertical field of view (MissionScreen.CameraViewAngle), for when the camera's own is unreadable.</summary>
        public const float DefaultVerticalFovDegrees = 65f;

        public enum Verdict { Seen, OutOfView, Tiny, AskRay }

        /// <summary>How far a thing <paramref name="metres"/> tall must be to be under <see cref="MinPixels"/> pixels with this vertical field of view.</summary>
        public static float TinyMetres(float metres, float verticalFovRadians)
        {
            float t = (float)Math.Tan(Clamp(verticalFovRadians) * 0.5f);
            return metres * ScreenLines / (2f * t * MinPixels);
        }

        /// <summary>The cosine of the view cone's half angle: the old 70 degrees, or the screen's corner plus the margin on a screen
        /// wider than about 3:1.</summary>
        public static float ConeCos(float verticalFovRadians, float aspect)
        {
            if (!(aspect > 0.1f) || aspect > 10f) aspect = 16f / 9f;
            double tv = Math.Tan(Clamp(verticalFovRadians) * 0.5);
            double corner = Math.Atan(tv * Math.Sqrt(1.0 + aspect * aspect)) * 180.0 / Math.PI;
            double half = Math.Max(BaseHalfConeDegrees, corner + MarginDegrees);
            if (half > 179.0) half = 179.0;
            return (float)Math.Cos(half * Math.PI / 180.0);
        }

        /// <summary>The verdict for a spot <paramref name="distance"/> m from the camera at <paramref name="cosToView"/> (the cosine of
        /// the angle between the camera's look and the way to the spot), for a thing <paramref name="metres"/> tall. AskRay: only a
        /// line of sight can tell.</summary>
        public static Verdict Judge(float distance, float cosToView, float metres, float verticalFovRadians, float aspect)
        {
            if (distance < 0.5f) return Verdict.Seen;
            if (cosToView < ConeCos(verticalFovRadians, aspect)) return Verdict.OutOfView;
            if (distance > TinyMetres(metres, verticalFovRadians)) return Verdict.Tiny;
            if (distance <= NearMetres) return Verdict.Seen;
            return Verdict.AskRay;
        }

        /// <summary>Whether the rays say the thing is hidden. The top ray (camera to the thing's top): a hit short of the top by more
        /// than a metre blocks it. The land blocking the top hides everything lower on that spot (a line to a lower point runs lower
        /// all the way); a body blocking it (a wall, a trunk) hides him only when the middle ray is blocked too.</summary>
        public static bool Occluded(bool topHit, float topHitMetres, bool topHitWasLand, float topLength, bool midHit, float midHitMetres, float midLength)
        {
            if (!topHit || !(topHitMetres < topLength - 1f)) return false;
            if (topHitWasLand) return true;
            return midHit && midHitMetres < midLength - 1f;
        }

        /// <summary>How tall an animal of this species stands, for <see cref="TinyMetres"/> (unknown: a cow's size, on the large side).</summary>
        public static float AnimalMetres(string species)
        {
            switch (species)
            {
                case "hare": return 0.4f;
                case "goose":
                case "chicken": return 0.5f;
                case "wolf": return 0.9f;
                case "sheep":
                case "hog":
                case "boar": return 1.0f;
                case "deer": return 1.4f;
                case "horse": return 1.7f;
                case "camel": return 2.1f;
                default: return 1.6f;
            }
        }

        private static float Clamp(float verticalFovRadians)
        {
            const float min = (float)(5.0 * Math.PI / 180.0), max = (float)(150.0 * Math.PI / 180.0);
            if (float.IsNaN(verticalFovRadians) || verticalFovRadians < min || verticalFovRadians > max) return (float)(DefaultVerticalFovDegrees * Math.PI / 180.0);
            return verticalFovRadians;
        }
    }

    /// <summary>
    /// pop_view's line-of-sight answers kept a moment, and its rays held to a budget a tick, so a spot asked about every frame (a
    /// party waiting to spawn its next man) costs a ray a few times a second, not every frame. A "seen" answer is kept
    /// <see cref="SeenSeconds"/>: kept too long it only delays a spawn. A "hidden" answer is kept only for the tick it was found in:
    /// kept longer, a rider cresting a rise would see a man appear. Over the budget a spot counts as seen (it waits). No allocation
    /// after construction.
    /// </summary>
    public sealed class PopRays
    {
        public const float SeenSeconds = 0.3f;
        public const float CellMetres = 4f;
        public const int Slots = 512;

        private readonly long[] _key = new long[Slots];
        private readonly float[] _at = new float[Slots];
        private readonly bool[] _hidden = new bool[Slots];
        private readonly bool[] _used = new bool[Slots];
        private float _tick = float.NaN;
        private int _castThisTick;

        public int BudgetPerTick { get; }
        public int Cast { get; private set; }
        public int Refused { get; private set; }
        public int Reused { get; private set; }

        public PopRays(int budgetPerTick) { BudgetPerTick = Math.Max(1, budgetPerTick); }

        /// <summary>The cell a spot falls in (4 m in x, y and z).</summary>
        public static long Key(float x, float y, float z)
        {
            long qx = (long)Math.Floor(x / CellMetres) & 0x1FFFFF, qy = (long)Math.Floor(y / CellMetres) & 0x1FFFFF, qz = (long)Math.Floor(z / CellMetres) & 0x1FFFFF;
            return (qx << 42) | (qy << 21) | qz;
        }

        private static int SlotOf(long key)
        {
            ulong h = (ulong)key * 0x9E3779B97F4A7C15UL;
            return (int)(h >> 55) & (Slots - 1);
        }

        /// <summary>Marks the tick (any change of the time is a new tick: the budget starts again).</summary>
        public void Tick(float now)
        {
            if (now == _tick) return;
            _tick = now;
            _castThisTick = 0;
        }

        /// <summary>A kept answer for this cell, if one is still good now.</summary>
        public bool TryGet(long key, float now, out bool hidden)
        {
            int s = SlotOf(key);
            hidden = false;
            if (!_used[s] || _key[s] != key) return false;
            bool stale = _hidden[s] ? now != _at[s] : (now - _at[s] > SeenSeconds || now < _at[s]);
            if (stale) return false;
            hidden = _hidden[s];
            Reused++;
            return true;
        }

        /// <summary>Whether a ray may be cast this tick (counts it if so, a refusal if not).</summary>
        public bool TakeRay()
        {
            if (_castThisTick >= BudgetPerTick) { Refused++; return false; }
            _castThisTick++;
            Cast++;
            return true;
        }

        public void Put(long key, float now, bool hidden)
        {
            int s = SlotOf(key);
            _used[s] = true;
            _key[s] = key;
            _at[s] = now;
            _hidden[s] = hidden;
        }
    }
}
