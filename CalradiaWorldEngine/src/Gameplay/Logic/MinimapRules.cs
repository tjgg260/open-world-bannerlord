using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>What a tracked thing is, as the map-UI adapter reads it (R-163 B2, tools/design/MOD_MAP_UI.md).</summary>
    public enum TrackKind { Settlement, Hero, Party, Army, Marker, Other }

    /// <summary>One thing a quest or a mod asked the game to track (VisualTrackerManager, MapTrackerManager, mod_places), in scene metres.</summary>
    public struct TrackedThing
    {
        /// <summary>A stable key: the object's string id, or its type and name for an object with none.</summary>
        public string Key;
        public TrackKind Kind;
        public float X, Y;
        public string Label;
        /// <summary>The mod that tracks it, where it can be told (its own trackable type, or a mod_places happening); null for the game's own.</summary>
        public string Source;
        /// <summary>The quest giver of a mod_places happening (drawn gold, not red).</summary>
        public bool IsGiver;
    }

    /// <summary>Why the minimap is not drawn this frame, read from the game by WorldMap/MinimapView (no game types here).</summary>
    public struct MinimapScene
    {
        public bool SwitchOn, HiddenByPlayer, HasSheet, HasPlayer, Conversation, Battle, Menu, Prisoner, Inquiry, OtherScreen, WorldMapOpen,
            PhotoMode, Indoors;
    }

    /// <summary>
    /// R-162 the minimap and R-163 B2 the map-UI adapter (tools/design/MOD_MAP_UI.md): the plain-number rules, with no game types, so the xUnit
    /// project compiles them (MinimapRulesTests). The disc's projection (sheet UV to pixels from the disc's centre, turned so the way the
    /// player faces is up), the rim (a tracked thing beyond the disc is pinned to its edge, so the player sees which way it lies), when the
    /// disc is hidden, which settlements it draws, and the merge of everything tracked into at most a few marks, nearest first.
    /// Screen rotation is clockwise-positive with y down (Rectangle2D: RotateAboutUp turns x towards +y); the engine value is
    /// visual degrees times map_arrow_sign, as for the world map's arrow.
    /// </summary>
    public static class MinimapRules
    {
        /// <summary>Marks drawn for tracked things at most (nearest first): a busy quest log must not hide the land.</summary>
        public const int MaxTracked = 10;

        /// <summary>Two tracked things of one kind closer than this (metres) are one mark (a quest tracking a hero and his party).</summary>
        public const float SameSpotM = 30f;

        /// <summary>A pinned mark sits this far inside the rim (pixels), so its icon stays on the disc.</summary>
        public const float RimInsetPx = 9f;

        /// <summary>Within this the caption says "here" rather than a distance.</summary>
        public const float HereM = 120f;

        private static readonly string[] Eight = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };

        // ---------------------------------------------------------------- when it shows

        /// <summary>Null when the disc is drawn, else why not (the log's one line). Hidden where the compass strip is, plus the open
        /// world map (it is the big map) and indoors (an interior is a pocket in the sky; the disc would show the settlement's middle).</summary>
        public static string HiddenWhy(in MinimapScene s)
        {
            if (!s.SwitchOn) return "switched off";
            if (s.HiddenByPlayer) return "hidden by the player";
            if (!s.HasSheet) return "no baked sheet";
            if (!s.HasPlayer) return "no player";
            if (s.Conversation) return "a conversation";
            if (s.Battle) return "a battle";
            if (s.Menu) return "a menu";
            if (s.Prisoner) return "a prisoner";
            if (s.Inquiry) return "a pop-up";
            if (s.OtherScreen) return "a screen is open";
            if (s.WorldMapOpen) return "the world map is open";
            if (s.PhotoMode) return "photo mode";
            if (s.Indoors) return "indoors";
            return null;
        }

        // ---------------------------------------------------------------- the projection

        /// <summary>An angle in degrees brought into -180 to 180.</summary>
        public static float Wrap180(float a)
        {
            a %= 360f;
            if (a > 180f) a -= 360f;
            else if (a <= -180f) a += 360f;
            return a;
        }

        /// <summary>The heading (0 = north, clockwise, degrees) of a step in scene metres (+y north).</summary>
        public static float HeadingOf(float dx, float dy)
        {
            float h = (float)(Math.Atan2(dx, dy) * 180.0 / Math.PI);
            return h < 0f ? h + 360f : h;
        }

        /// <summary>How far the sheet is turned on screen (visual degrees, clockwise): by minus the heading, so the way the player
        /// faces is up; none with minimap_rotate=0 (north up).</summary>
        public static float MapTurnDeg(float headingDeg, bool rotate) => rotate ? Wrap180(-headingDeg) : 0f;

        /// <summary>The engine's rotation value for a visual clockwise turn (map_arrow_sign: +1 clockwise, -1 if the engine turns the other way).</summary>
        public static float EngineDeg(float visualDeg, int sign) => sign < 0 ? -visualDeg : visualDeg;

        /// <summary>The player's arrow on the disc (visual degrees): the way the body (or the horse) goes, turned with the sheet -- straight
        /// up when the sheet turns with the camera and the player walks where he looks; the heading itself on a north-up disc.</summary>
        public static float ArrowDeg(float bodyHeadingDeg, float mapTurnDeg) => Wrap180(bodyHeadingDeg + mapTurnDeg);

        /// <summary>A visual clockwise turn of an offset in screen pixels (y down).</summary>
        public static void Turn(float x, float y, float visualDeg, out float rx, out float ry)
        {
            double a = visualDeg * Math.PI / 180.0;
            float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
            rx = x * c - y * s;
            ry = x * s + y * c;
        }

        /// <summary>Pixels per sheet UV unit so that <paramref name="radiusM"/> on the ground fills the disc's radius.
        /// <paramref name="uvPerRadius"/> is the sheet's MetresToUV(player, radiusM).</summary>
        public static float PxPerUV(float radiusPx, float uvPerRadius) => uvPerRadius > 1e-9f ? radiusPx / uvPerRadius : 0f;

        /// <summary>
        /// Where a sheet point (its UV offset from the disc's centre) is drawn, in pixels from the disc's centre. Inside the disc: true,
        /// onRim false. Beyond it: with <paramref name="pinToRim"/> it is pinned just inside the rim on the same bearing (true, onRim
        /// true); without, it is not drawn (false).
        /// </summary>
        public static bool Place(float du, float dv, float pxPerUV, float visualTurnDeg, float radiusPx, bool pinToRim, out float x, out float y, out bool onRim)
        {
            Turn(du * pxPerUV, dv * pxPerUV, visualTurnDeg, out x, out y);
            onRim = false;
            float inner = Math.Max(1f, radiusPx - RimInsetPx);
            float d = (float)Math.Sqrt(x * x + y * y);
            if (d <= inner) return true;
            if (!pinToRim) return false;
            if (d < 1e-6f) return true;
            x *= inner / d;
            y *= inner / d;
            onRim = true;
            return true;
        }

        /// <summary>The square of the sheet drawn under the disc: its half side in UV (the disc's circumscribed square, so no corner shows
        /// at any turn) -- the radius times the square root of two.</summary>
        public static float SheetHalfUV(float radiusPx, float pxPerUV) => pxPerUV > 0f ? radiusPx * 1.41421356f / pxPerUV : 0f;

        // ---------------------------------------------------------------- what is drawn

        /// <summary>Whether a settlement is drawn: towns, castles and villages within the disc (a margin for the icon); a hideout only
        /// once spotted and still held by bandits (the world map's rule).</summary>
        public static bool DrawsPlace(string kind, float distM, float radiusM, bool spotted, bool infested)
        {
            if (distM > radiusM * 1.1f) return false;
            switch (kind)
            {
                case "town": case "castle": case "village": return true;
                case "hideout": return spotted && infested;
                default: return false;
            }
        }

        /// <summary>The atlas cell and size (pixels at 1x UI scale) of a settlement's icon on the disc.</summary>
        public static (string Cell, float SizePx) PlaceIcon(string kind)
        {
            switch (kind)
            {
                case "town": return ("town", 20f);
                case "castle": return ("castle", 16f);
                case "village": return ("village", 12f);
                case "hideout": return ("hideout", 14f);
                default: return ("dot", 8f);
            }
        }

        /// <summary>The atlas cell of a tracked thing: a party's banner, an army's, else the wax pin.</summary>
        public static string TrackIcon(TrackKind k) => k == TrackKind.Party ? "banner" : k == TrackKind.Army ? "army" : "pin";

        /// <summary>
        /// Everything tracked, as marks: the game's trackers first (their labels win), then the mod_places markers. One mark per key; two of
        /// one kind within <see cref="SameSpotM"/> are one (the first kept, a giver flag carried over); then nearest the player first, at most
        /// <paramref name="cap"/>. A label or source the kept one lacks is taken from the one dropped.
        /// </summary>
        public static List<TrackedThing> Merge(IList<TrackedThing> trackers, IList<TrackedThing> modPlaces, float px, float py, int cap = MaxTracked)
        {
            var all = new List<TrackedThing>();
            var keys = new Dictionary<string, int>(StringComparer.Ordinal);
            void Add(TrackedThing t)
            {
                if (float.IsNaN(t.X) || float.IsNaN(t.Y)) return;
                int at = -1;
                if (t.Key != null && keys.TryGetValue(t.Key, out int k)) at = k;
                else
                    for (int i = 0; i < all.Count; i++)
                    {
                        TrackedThing o = all[i];
                        float dx = o.X - t.X, dy = o.Y - t.Y;
                        if (o.Kind == t.Kind && dx * dx + dy * dy <= SameSpotM * SameSpotM) { at = i; break; }
                    }
                if (at < 0)
                {
                    if (t.Key != null) keys[t.Key] = all.Count;
                    all.Add(t);
                    return;
                }
                TrackedThing kept = all[at];
                if (string.IsNullOrEmpty(kept.Label)) kept.Label = t.Label;
                if (string.IsNullOrEmpty(kept.Source)) kept.Source = t.Source;
                kept.IsGiver |= t.IsGiver;
                all[at] = kept;
            }
            if (trackers != null) foreach (TrackedThing t in trackers) Add(t);
            if (modPlaces != null) foreach (TrackedThing t in modPlaces) Add(t);
            all.Sort((a, b) =>
            {
                float da = (a.X - px) * (a.X - px) + (a.Y - py) * (a.Y - py), db = (b.X - px) * (b.X - px) + (b.Y - py) * (b.Y - py);
                int c = da.CompareTo(db);
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });
            if (cap >= 0 && all.Count > cap) all.RemoveRange(cap, all.Count - cap);
            return all;
        }

        /// <summary>The mod an assembly belongs to, for the log and the caption, by mod_places' rule (ModPlaceRules.IsModAssembly: not the
        /// game's, not .NET's, not ours), with its version tail off ("Bannerlord.Diplomacy.1.5.7" is "Diplomacy"); null for the rest and
        /// for Harmony.</summary>
        public static string SourceOfAssembly(string assemblyName)
        {
            if (!ModPlaceRules.IsModAssembly(assemblyName) || assemblyName.IndexOf("Harmony", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            return ModPlaceRules.ModName(assemblyName);
        }

        // ---------------------------------------------------------------- the caption

        /// <summary>One of the eight winds for a step in scene metres (+y north).</summary>
        public static string Wind(float dx, float dy) => Eight[(int)Math.Round(HeadingOf(dx, dy) / 45.0) % 8];

        /// <summary>The line under the disc for the nearest tracked thing: "Label, 2.4 km north-east", "Label, 600 m west", "Label, here".
        /// Distances under a kilometre are rounded to 50 m, over it to a tenth.</summary>
        public static string Caption(string label, float dx, float dy)
        {
            if (string.IsNullOrEmpty(label)) label = "Your errand";
            float d = (float)Math.Sqrt(dx * dx + dy * dy);
            if (d < HereM) return label + ", here";
            string dist = d < 1000f ? $"{Math.Max(50, (int)Math.Round(d / 50f) * 50)} m" : (d / 1000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " km";
            return $"{label}, {dist} {Wind(dx, dy)}";
        }
    }
}
