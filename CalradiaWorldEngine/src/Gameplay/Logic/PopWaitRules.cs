using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// pop_view_props (D122; the user 2026-11-27: "I do want there to be no visible pop in for anything"): the props and lights
    /// that came and went in plain view, held until the player cannot see the change happen. The player moment: at dawn I ride
    /// past a lord's camp that is breaking; when I look back from the rise, the tents are fewer, and none winked out as I watched.
    /// At dusk Sargot's torches are burning when I turn my head, never all lighting in one frame.
    /// <para>The callers (AiCamps.Sites, TownLights, WildernessLife's inn yard, WorkLife's stuck worker, Signposts) ask
    /// PartyPresence.Hidden(at, metres) (pop_view's rule) and use these rules for what to do with its answer. Game-free, so the
    /// rules are tested without the game.</para>
    /// </summary>
    public static class PopWaitRules
    {
        /// <summary>A tent, the tallest of a camp's props: what a camp's props are judged for.</summary>
        public const float CampPropMetres = 4.5f;
        /// <summary>A lit torch or brazier at night: the flame's glow reads larger than its 0.5 m.</summary>
        public const float FlameMetres = 3f;
        /// <summary>An inn yard's door torches and fire, judged at the yard's centre as one thing.</summary>
        public const float InnYardMetres = 3f;
        /// <summary>A signpost: a 3 m post with its arms.</summary>
        public const float SignpostMetres = 3f;
        /// <summary>A light waits this long for the player to look away before it changes anyway (5 minutes: a dusk that never
        /// comes for a torch he stares at would read as a fault too).</summary>
        public const float LightCapSeconds = 300f;
        /// <summary>A breaking camp's prop waits this long for the player to look away (15 minutes); past it, it goes.</summary>
        public const float CampCapSeconds = 900f;

        /// <summary>Whether a change held for the player's view may happen now: unseen, or held past its cap (a cap of 0 or less
        /// never forces it).</summary>
        public static bool MayChange(bool hidden, float waitedSeconds, float capSeconds)
        {
            if (hidden) return true;
            if (!(capSeconds > 0f) || float.IsNaN(waitedSeconds)) return false;
            return waitedSeconds >= capSeconds;
        }

        public enum CampFar { Keep, StrikeUnseen, PackNow }

        /// <summary>A camp the player has left behind. Within <paramref name="keepMetres"/>: kept (the camp's own rules). Past it:
        /// struck a prop at a time, each one unseen. Past <paramref name="packMetres"/>, where a tent is under pop_view's
        /// 4 pixels (<see cref="PackMetres"/>): packed at once, which nobody can see.</summary>
        public static CampFar Far(float distance, float keepMetres, float packMetres)
        {
            if (float.IsNaN(distance) || distance <= keepMetres) return CampFar.Keep;
            if (distance > Math.Max(packMetres, keepMetres)) return CampFar.PackNow;
            return CampFar.StrikeUnseen;
        }

        /// <summary>How far a camp must be to be packed at once: where a tent is under 4 pixels with this vertical field of view
        /// (pop_view's <see cref="PopView.TinyMetres"/>), and never nearer than 600 m.</summary>
        public static float PackMetres(float verticalFovRadians) => Math.Max(600f, PopView.TinyMetres(CampPropMetres, verticalFovRadians));

        /// <summary>A worker who makes no headway to his work point: put at it only when neither he nor the point is seen (the old
        /// rule also put him there after 45 s in plain view: a 77 m jump the audit saw).</summary>
        public static bool MayPutWorker(bool workerHidden, bool pointHidden) => workerHidden && pointHidden;
    }
}
