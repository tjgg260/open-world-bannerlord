using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// board_valley_jobs (D085): which native jobs a valley board may post. 47 of 57 towns, 67 of 76 castles, 261 of 307 villages
    /// and 92 of 99 hideouts lie outside the valley world, so a native job (escort a caravan, scout a garrison, deliver to a town)
    /// could send the player where the world has no land. A job is posted when every place it names (the settlements, heroes and
    /// parties its issue holds, as scene points) lies on the world's land (<see cref="WindowRules.Inside"/>, no rim: a target at
    /// the edge can still be ridden to); a place with no known point does not count against it. No land box (a whole-map world):
    /// every job is posted. Game-free, so the rule is tested without the game.
    /// </summary>
    public static class JobReachRules
    {
        public static bool Reachable(WindowBox land, IReadOnlyList<(float X, float Y)> places)
        {
            if (land == null || places == null) return true;
            for (int i = 0; i < places.Count; i++)
            {
                float x = places[i].X, y = places[i].Y;
                if (float.IsNaN(x) || float.IsNaN(y)) continue;
                if (!WindowRules.Inside(land, x, y, 0f)) return false;
            }
            return true;
        }

        /// <summary>The board's plain line for the jobs it holds back (null when none).</summary>
        public static string HeldBackLine(int count) =>
            count <= 0 ? null : count == 1 ? "One more notice asks for work beyond the valley's roads; nobody here can say the way."
                                           : $"{count} more notices ask for work beyond the valley's roads; nobody here can say the way.";
    }
}
