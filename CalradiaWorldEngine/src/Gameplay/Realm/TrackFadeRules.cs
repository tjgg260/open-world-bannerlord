using System;

namespace CalradiaWorldEngine.Gameplay.Realm
{
    /// <summary>
    /// party_tracks_fade (D074, POPIN.md row 7): a rut's alpha, so no mark appears or vanishes at once. Today a mark comes in at
    /// full alpha within 160 m (or nearer, the moment native detects its track), goes at 220 m, and goes at once when its track
    /// expires or stops being detected. Here: the age fade PartyTracks already had, times a fade by distance (whole to
    /// <see cref="NearMetres"/>, none at the show distance, so it is already invisible when it comes and when it goes), times a
    /// fade in over <see cref="Seconds"/> from when it is made and a fade out over the same once its track is gone (removed after).
    /// </summary>
    public static class TrackFadeRules
    {
        public const float NearMetres = 120f, Seconds = 2f;

        /// <summary>1 within <paramref name="near"/>, 0 at <paramref name="far"/> and beyond, smooth between.</summary>
        public static float ByDistance(float d, float near, float far)
        {
            if (d <= near) return 1f;
            if (d >= far) return 0f;
            float t = (far - d) / (far - near);
            return t * t * (3f - 2f * t);
        }

        /// <summary>The mark's alpha: <paramref name="age"/> (PartyTracks' 0.25..1 by the track's age), its distance, the seconds
        /// since it was made, and the seconds since its track went (negative: still there).</summary>
        public static float Alpha(float age, float d, float shown, float gone, float far, float near = NearMetres, float secs = Seconds)
        {
            float fadeIn = secs <= 0f ? 1f : Math.Min(1f, Math.Max(0f, shown / secs));
            float fadeOut = gone < 0f ? 1f : secs <= 0f ? 0f : Math.Min(1f, Math.Max(0f, 1f - gone / secs));
            return age * ByDistance(d, near, far) * fadeIn * fadeOut;
        }

        /// <summary>A mark whose track has gone is removed once it has faded out.</summary>
        public static bool FadedOut(float gone, float secs = Seconds) => gone >= 0f && gone >= secs;
    }
}
