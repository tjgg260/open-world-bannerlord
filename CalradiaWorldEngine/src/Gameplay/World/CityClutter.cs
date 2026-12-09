using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Clutter hidden by distance in the streamed towns and city districts (CITIES_1200 phase 1, PLAN_LOOKS 5.2 item 3):
    /// the builder tags a piece's clutter roots (stalls, sacks, barrels, carts, laundry, small decals) "cwe_clutter";
    /// each is hidden beyond city_clutter_m from the player and shown again within it (10 m of hysteresis), a few hundred
    /// checked a frame, round-robin. Never a building or wall: only what the builder tagged. Removed pieces drop out
    /// of the list on their own. battle_settings city_clutter_m (100; 0 = off).
    /// </summary>
    internal static class CityClutter
    {
        public const string Tag = "cwe_clutter";
        private const int PerFrame = 300;
        private const float Hysteresis = 10f;
        private static readonly List<(GameEntity Entity, bool Hidden)> _all = new List<(GameEntity, bool)>();
        internal static readonly bool WorldStateAll = WorldStatics.Register("CityClutter._all", Reset, () => _all.Count);
        private static int _next;
        public static int Count => _all.Count;

        /// <summary>A piece just went into the world: its tagged clutter is tracked (shown until the next check).</summary>
        public static void Scan(GameEntity piece)
        {
            if (piece == null) return;
            var tree = new List<GameEntity>();
            piece.GetChildrenRecursive(ref tree);
            foreach (GameEntity e in tree)
                if (e != null && e.HasTag(Tag)) _all.Add((e, false));
        }

        public static void Tick(Vec2 player)
        {
            if (_all.Count == 0) return;
            float far = BattleSettings.CityClutterM;
            int n = Math.Min(PerFrame, _all.Count);
            for (int k = 0; k < n; k++)
            {
                if (_next >= _all.Count) _next = 0;
                (GameEntity e, bool hidden) = _all[_next];
                if (e == null || e.Scene == null)
                {
                    // (Its piece was removed: drop it, the last one moved into its slot.)
                    _all[_next] = _all[_all.Count - 1];
                    _all.RemoveAt(_all.Count - 1);
                    if (_all.Count == 0) return;
                    continue;
                }
                float d = (e.GlobalPosition.AsVec2 - player).Length;
                bool hide = hidden ? d > far - Hysteresis : d > far + Hysteresis;
                if (hide != hidden)
                {
                    e.SetVisibilityExcludeParents(!hide);
                    _all[_next] = (e, hide);
                }
                _next++;
            }
        }

        /// <summary>A new mission: nothing carried over.</summary>
        public static void Reset() { _all.Clear(); _next = 0; }
    }
}
