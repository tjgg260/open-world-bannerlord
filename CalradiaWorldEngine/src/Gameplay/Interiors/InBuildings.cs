using System;
using System.Collections.Generic;
using System.Globalization;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    /// <summary>
    /// Interiors inside their real buildings (tools/design/INTERIORS_IN_BUILDINGS.md; the user, 2026-11-03: the native buildings
    /// never change, the interiors are made to fit them), behind interiors_in_buildings=1 (default 0: every room a pocket as before).
    /// A room listed in interiors_in_buildings_&lt;world&gt;.tsv (settlement, location, then its local frame in the world: x y z, yaw
    /// in radians, scale, and optionally the interior scene that fits it) stands at that frame inside the building whose door
    /// leads to it, not in a pocket above the town:
    /// <list type="bullet">
    /// <item>InteriorLoader.Begin takes this frame for it, and loads it with the town; the closed-doors switch leaves it open.</item>
    /// <item>Once ready it stays shown while the town is loaded (inside the building's walls, which hide it from the street), so
    /// its cast is at its spots before anyone walks in.</item>
    /// <item>The way in and out is native's door use with a step through (the coordinator, 2026-11-04): the door's sound, a short
    /// fade (<see cref="FadeOut"/> + <see cref="FadeIn"/>), the player put inside at the room's own door, facing in, and back.
    /// PortalDoors' seamless planes and the doorway pictures leave these rooms alone.</item>
    /// </list>
    /// </summary>
    internal static class InBuildings
    {
        public const float FadeOut = 0.15f, Black = 0.05f, FadeIn = 0.15f;
        private static Dictionary<string, MatrixFrame> _frames;
        private static Dictionary<string, string> _scenes;
        private static string _scene;

        /// <summary>The room's placed frame, when interiors_in_buildings is on and the world lists it.</summary>
        public static bool TryFrame(string settlement, string location, out MatrixFrame frame)
        {
            frame = MatrixFrame.Identity;
            if (!BattleSettings.InteriorsInBuildings) return false;
            Load();
            return _frames != null && _frames.TryGetValue(settlement + "|" + location, out frame);
        }

        /// <summary>The interior scene the placement was made for (a hall's smaller wall level that fits its keep), or null: the
        /// loader's own choice.</summary>
        public static string SceneOf(string settlement, string location)
        {
            if (!BattleSettings.InteriorsInBuildings) return null;
            Load();
            return _scenes != null && _scenes.TryGetValue(settlement + "|" + location, out string s) ? s : null;
        }

        public static bool IsPlaced(string settlement, string location) => TryFrame(settlement, location, out _);

        /// <summary>An arena in its town's own grandstand ring (INTERIORS_IN_BUILDINGS.md, Arenas; the coordinator's route,
        /// 2026-11-04): the row's ninth column <c>ring=cx,cy,ratio,rmax</c>. The arena scene's ring centre (cx, cy, in the room's
        /// local frame), the ratio of the town's ring to the scene's, and the town ring's floor radius. Such a room loads only its
        /// working pieces (sets, spawns, cameras) moved in to the town's floor; its own stands, walls, crowd, floor and navmesh
        /// stay out (the town has its own), and the player is "in the arena" inside the floor radius.</summary>
        public sealed class Ring
        {
            public Vec2 Centre;    // local
            public float Ratio, RMax;
        }

        private static Dictionary<string, Ring> _rings;

        public static Ring RingOf(string settlement, string location)
        {
            if (!BattleSettings.InteriorsInBuildings) return null;
            Load();
            return _rings != null && _rings.TryGetValue(settlement + "|" + location, out Ring r) ? r : null;
        }

        /// <summary>A ring arena's local point moved in to the town's floor: its distance from the ring centre times the
        /// ratio, at most the floor radius (height unchanged).</summary>
        public static Vec3 Relay(Ring ring, Vec3 local)
        {
            Vec2 d = local.AsVec2 - ring.Centre;
            float r = d.Length;
            if (r < 1e-3f) return local;
            float r2 = Math.Min(r * ring.Ratio, ring.RMax);
            Vec2 p = ring.Centre + d * (r2 / r);
            return new Vec3(p.x, p.y, local.z);
        }

        private static void Load()
        {
            string scene = Mission.Current?.SceneName;
            if (_frames != null && scene == _scene) return;
            _scene = scene;
            _frames = new Dictionary<string, MatrixFrame>();
            _scenes = new Dictionary<string, string>();
            _rings = new Dictionary<string, Ring>();
            string file = System.IO.Path.Combine(WorldData.Root, $"interiors_in_buildings_{scene}.tsv");
            // interiors_extra_rows: a second file of the same shape whose rows apply only where the world's own table has none for that room (a room the
            // build took out, re-admitted with a row that fits: Sargot's tavern, D021). The world's own row always wins.
            string extra = BattleSettings.InteriorsExtraRows ? System.IO.Path.Combine(WorldData.Root, $"interiors_in_buildings_extra_{scene}.tsv") : null;
            bool haveMain = System.IO.File.Exists(file), haveExtra = extra != null && System.IO.File.Exists(extra);
            if (!haveMain && !haveExtra)
            {
                Log.Info($"interiors in buildings: no {System.IO.Path.GetFileName(file)}, every room a pocket");
                return;
            }
            var rows = new Dictionary<string, RoomRow>();
            var bad = new List<string>();
            int fromExtra = 0;
            if (haveMain) RoomRows.Read(System.IO.File.ReadAllLines(file), BattleSettings.ArenaInRing, rows, false, bad);
            if (haveExtra)
            {
                var before = new HashSet<string>(rows.Keys);
                fromExtra = RoomRows.Read(System.IO.File.ReadAllLines(extra), BattleSettings.ArenaInRing, rows, true, bad);
                foreach (string k in rows.Keys) if (!before.Contains(k)) Log.Info($"interiors in buildings: {k} placed from {System.IO.Path.GetFileName(extra)} (interiors_extra_rows)");
            }
            foreach (string line in bad) Log.Info($"interiors in buildings: bad row '{line}'");
            foreach (RoomRow r in rows.Values)
            {
                var f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp(r.Yaw);
                if (Math.Abs(r.Scale - 1f) > 1e-3f) f.rotation.ApplyScaleLocal(r.Scale);
                f.origin = new Vec3(r.X, r.Y, r.Z);
                _frames[r.Key] = f;
                if (r.Scene != null) _scenes[r.Key] = r.Scene;
                if (r.HasRing) _rings[r.Key] = new Ring { Centre = new Vec2(r.RingCx, r.RingCy), Ratio = r.RingRatio, RMax = r.RingRMax };
            }
            Log.Info($"interiors in buildings: {_frames.Count} rooms placed in their buildings ({string.Join(", ", _frames.Keys)}{(fromExtra > 0 ? "; " + fromExtra + " from the extra file" : "")})" +
                     (_rings.Count > 0 ? $"; {_rings.Count} arenas in their town's ring ({string.Join(", ", _rings.Keys)})" : ""));
        }

        /// <summary>The door's step: its sound at the door, and the screen faded out and in round the move.</summary>
        public static void Step(Vec3 door, bool opening)
        {
            Vec3 at = door + new Vec3(0f, 0f, 1.2f);
            SoundManager.StartOneShotEvent(opening ? "event:/mission/movement/foley/door_open" : "event:/mission/movement/foley/door_close", in at);
            bool faded = false;
            try
            {
                ScreenFadeController.BeginFadeOutAndIn(FadeOut, Black, FadeIn);
                faded = ScreenFadeController.IsFadeActive;
            }
            catch (Exception e) { Log.Info($"interiors in buildings: no fade ({e.GetType().Name})"); }
            // (the coordinator's ask after look 1: the step's sound and fade, proven by a line)
            Log.Info($"interiors in buildings: door step {(opening ? "in" : "out")} -- sound {(opening ? "door_open" : "door_close")} at ({at.x:F1},{at.y:F1},{at.z:F1}), " +
                     $"fade {FadeOut + Black + FadeIn:F2} s {(faded ? "running" : "not running (no fade handler?)")}");
        }
    }
}
