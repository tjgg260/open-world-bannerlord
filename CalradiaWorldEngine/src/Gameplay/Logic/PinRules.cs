using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// rumour_pins_once (D088): what a patron's rumour pencils on the player's map, read from the map itself. The patrons' "told"
    /// list lived only in memory, so after a relaunch every place was told again and each telling pencilled another pin on the same
    /// spot; after loading an earlier save in the same session it skipped places that save had never heard. The pins are saved with
    /// the campaign (TravelFamiliarityBehavior), so they are the truth: a place with a pin within <see cref="SameSpotMetres"/> has
    /// been told, and a second pin there is not drawn. Game-free, so the rule is tested without the game.
    /// </summary>
    public static class PinRules
    {
        /// <summary>Two pins this close are the same spot (a place's point, a robbery's point).</summary>
        public const float SameSpotMetres = 25f;

        /// <summary>Is there a pin within <paramref name="metres"/> of (x, y)?</summary>
        public static bool IsPinned(IReadOnlyList<(float X, float Y)> pins, float x, float y, float metres = SameSpotMetres)
        {
            if (pins == null) return false;
            float r2 = metres * metres;
            for (int i = 0; i < pins.Count; i++)
            {
                float dx = pins[i].X - x, dy = pins[i].Y - y;
                if (dx * dx + dy * dy <= r2) return true;
            }
            return false;
        }

        /// <summary>The ids of the places that already have a pin on the map (fills <paramref name="told"/>, cleared first).</summary>
        public static void ToldFromPins(IReadOnlyList<(string Id, float X, float Y)> places, IReadOnlyList<(float X, float Y)> pins, HashSet<string> told)
        {
            told.Clear();
            if (places == null) return;
            for (int i = 0; i < places.Count; i++)
                if (IsPinned(pins, places[i].X, places[i].Y)) told.Add(places[i].Id);
        }
    }
}
