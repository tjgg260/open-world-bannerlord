using System;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// naval_ship_pool's rules (SeaRaiderCamps' pool of ownerless raider ships), game-free (xUnit ShipPoolRulesTests). The ships are
    /// spawned while the loading screen is up and parked in War Sails' removed-ship pool; a camp takes one and gives it back.
    /// </summary>
    public static class ShipPoolRules
    {
        /// <summary>The most ships pooled: a parked hull is still in memory. One ownerless ship a camp at a time
        /// (SeaRaiderCamps.Moor), and few sea camps within the 1,500 m show radius at once.</summary>
        public const int MaxSize = 4;

        /// <summary>Spawns that may fail while filling before the pool stops trying (a hull that will not spawn).</summary>
        public const int MaxFillFailures = 2;

        public enum Slot { Empty, Parked, InUse, Dead }

        /// <summary>The pool's size from the switch: 0 (off) to <see cref="MaxSize"/>.</summary>
        public static int Size(int setting) => Math.Max(0, Math.Min(MaxSize, setting));

        /// <summary>Whether to spawn another ship into the pool this frame: only under the loading screen (in play it would be the very
        /// frame cost the pool is for), one a frame, until full or failing.</summary>
        public static bool FillNow(Slot[] slots, int failures, bool loadingScreenUp)
        {
            if (slots == null || !loadingScreenUp || failures >= MaxFillFailures) return false;
            return Array.IndexOf(slots, Slot.Empty) >= 0;
        }

        /// <summary>A parked ship for a mooring (its index), or -1: none parked, so the camp spawns one in play as before.</summary>
        public static int Take(Slot[] slots)
        {
            if (slots == null) return -1;
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] == Slot.Parked) return i;
            return -1;
        }

        /// <summary>A ship going from a camp goes back to the pool only if it came from it and nobody is aboard or steering it (removing
        /// the player's ship crashes the HUD; a parked ship's crew would be left in the sea); otherwise it is removed as before.</summary>
        public static bool ParkOnReturn(bool fromPool, bool anyoneAboard, bool playerControlled) => fromPool && !anyoneAboard && !playerControlled;

        /// <summary>The slot after a give-back: parked, or dead when the park failed (then it is removed and never taken again).</summary>
        public static Slot AfterReturn(bool parked) => parked ? Slot.Parked : Slot.Dead;

        /// <summary>No visible pop-in or pop-out (the user, 11-27; D076): with the rule on (naval_ship_pool or naval_pop_unseen), a
        /// ship appears, goes, parks or is moved only where <see cref="ShipSightRules.Seen"/> is false. A distance alone never
        /// counts: a hull is still over 4 px tall at 6 km. Off: as before.</summary>
        public static bool MayAppearOrGo(bool ruleOn, bool seen) => !ruleOn || !seen;

        /// <summary>A camp ship that has sailed off: when it goes (removed, or parked back in the pool). Rule on: only unseen, then at
        /// once past the hide radius or after 20 s. No time limit forces it out in view. Off: the old rule (past the hide radius;
        /// hidden by the party rule after 20 s; anyway after 150 s).</summary>
        public static bool GoneAfterLeaving(bool ruleOn, bool seen, bool pastHideRadius, bool hiddenOldRule, float secondsSinceLeft)
        {
            if (ruleOn) return !seen && (pastHideRadius || secondsSinceLeft > 20f);
            return pastHideRadius || (hiddenOldRule && secondsSinceLeft > 20f) || secondsSinceLeft > 150f;
        }

        /// <summary>NavalPartyMirror's catch-up (a ship far behind its party moved to it). Rule on: only when neither the place it
        /// leaves nor the place it lands is seen. Off: the old 500 m test.</summary>
        public static bool MayCatchUp(bool ruleOn, bool seenFrom, bool seenTo, bool oldFarEnough) => ruleOn ? !seenFrom && !seenTo : oldFarEnough;
    }

    /// <summary>
    /// The shared pop-in rule for ships (the user, 11-27; look_qa POPIN.md): a spot is seen when it is inside the camera's view
    /// cone (the screen's diagonal plus a 10° margin), not hidden behind land or a building, and the object there is at least
    /// <see cref="MinPixels"/> pixels tall on a 1080-line screen. Game-free (ShipSightTests); the camera and the ray are in ShipSight.
    /// </summary>
    public static class ShipSightRules
    {
        public const float MinPixels = 4f, ScreenLines = 1080f, MarginDegrees = 10f;

        /// <summary>A ship's height for the pixel test: hull and mast, on the tall side, so a ship is counted seen longer.</summary>
        public const float ShipHeight = 30f;

        /// <summary>How many lines tall an object of this height is at this distance, under this vertical field of view (radians).</summary>
        public static float PixelsTall(float heightM, float distM, float verticalFovRad, float lines = ScreenLines)
        {
            if (distM <= 0.01f) return float.MaxValue;
            double half = Math.Tan(Math.Max(0.01, verticalFovRad) * 0.5);
            return (float)(heightM * lines / (2.0 * distM * half));
        }

        /// <summary>Half the view cone's angle (radians): out to the screen's corner, plus the margin.</summary>
        public static float HalfCone(float horizontalFovRad, float verticalFovRad)
        {
            double th = Math.Tan(horizontalFovRad * 0.5), tv = Math.Tan(verticalFovRad * 0.5);
            return (float)(Math.Atan(Math.Sqrt(th * th + tv * tv)) + MarginDegrees * Math.PI / 180.0);
        }

        /// <summary>Inside the cone: the cosine of the angle between the camera's look and the way to the spot.</summary>
        public static bool InCone(float cosToSpot, float halfConeRad) => halfConeRad >= Math.PI || cosToSpot >= Math.Cos(halfConeRad);

        /// <summary>Seen: in the cone, not occluded, and tall enough. No camera known: counted seen (wait; never pop on a guess).</summary>
        public static bool Seen(bool cameraKnown, bool inCone, bool occluded, float pixelsTall) =>
            !cameraKnown || (inCone && !occluded && pixelsTall >= MinPixels);
    }
}
