using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Where a port is in the world. A town's port is its shipyard scene (settlements.py ports: "&lt;town&gt;_port" in
    /// native_settlements_&lt;scene&gt;.tsv), placed by the world build -- on the coast, which need not be where the campaign's
    /// PortPosition maps to (the world lane moves islet shipyards onto the coast, 2026-10-21). Berths, moored ships and
    /// the harbourmaster go by the quay; fleets, the campaign and its encounters keep PortPosition. A port with no
    /// shipyard scene (castles, villages) is at its PortPosition.
    /// </summary>
    public static class PortQuays
    {
        private static string _scene;
        private static Dictionary<string, (Vec2 Centre, Vec2 Gate)> _rows;
        private static Dictionary<string, (Vec2 At, Vec2 Heading)> _berths;

        /// <summary>The port's quay in the world: its shipyard scene's centre, else the campaign port position.</summary>
        public static Vec2 Quay(Settlement s) => Find(s, out var row) ? row.Centre : LivingWorld.MapToScene(s.PortPosition.ToVec2());

        /// <summary>Whether the port has its own shipyard scene in the world (and where).</summary>
        public static bool HasScene(Settlement s, out Vec2 centre, out Vec2 gate)
        {
            bool ok = Find(s, out var row);
            centre = ok ? row.Centre : Vec2.Invalid;
            gate = ok ? row.Gate : Vec2.Invalid;
            return ok;
        }

        /// <summary>Where ships moor at a port: deep water by its quay (FindSea, 6 m), else -- a port on a navigable river
        /// (the world lane moves shipyards onto their coast or river) -- the nearest river ship lane within
        /// <paramref name="reach"/> m (native_ship_lanes: where ships sail; 2 m+ deep), heading along the river; else
        /// shallower shore water within 300 m; else deep water within 1.5 km.</summary>
        public static bool Berth(TaleWorlds.Engine.Scene scene, Settlement s, out Vec2 berth, out Vec2 heading, out bool river, float reach = 600f)
        {
            Vec2 quay = Quay(s);
            river = false;
            // D102: the world build's berth on water joined to the open sea (port_berths.py), before the nearest 6 m water,
            // which can be a shut-in lake (vc13: Lageta's ships 600 m off in one, 11.6 m of land between it and the sea).
            if (BattleSettings.NavalBerthTable && s != null)
            {
                Load();
                if (_berths.TryGetValue(SceneId(s), out var tb))
                {
                    berth = tb.At;
                    heading = tb.Heading;
                    return true;
                }
            }
            if (NavalSpikeTest.FindSea(scene, quay, out berth, out heading, reach)) return true;
            RiverLanes.Node n = RiverLanes.Nearest(Mission.Current?.SceneName, quay, reach);
            if (n != null)
            {
                berth = n.At;
                heading = n.Downstream;
                river = true;
                return true;
            }
            // Shallower water by the shore (a ship's length of 2.5 m: NavalShore, as a launch from the shore): a castle's
            // or village's port position a few metres off a coast too shallow for FindSea's 6 m all round.
            if (NavalShore.FindWater(scene, quay, 300f, out NavalShore.Spot spot, out _))
            {
                berth = spot.Water;
                heading = spot.Seaward;
                return true;
            }
            // A port position off the world's water (the campaign map's coast is not the world's): the nearest deep water
            // within 1.5 km.
            return NavalSpikeTest.FindSea(scene, quay, out berth, out heading, 1500f);
        }

        /// <summary>The port scene's settlement id in the world's tables ("town_X_port").</summary>
        public static string SceneId(Settlement s) => s.StringId + "_port";

        private static bool Find(Settlement s, out (Vec2 Centre, Vec2 Gate) row)
        {
            row = default;
            if (s == null) return false;
            Load();
            return _rows.TryGetValue(SceneId(s), out row);
        }

        private static void Load()
        {
            string scene = Mission.Current?.SceneName;
            if (_rows != null && _scene == scene) return;
            _scene = scene;
            _rows = new Dictionary<string, (Vec2, Vec2)>();
            _berths = new Dictionary<string, (Vec2, Vec2)>();
            var inv = CultureInfo.InvariantCulture;
            // port_berths.py's table (D102): id, x, y, heading x, heading y, depth; '#' lines are notes
            string bpath = Path.Combine(WorldData.Root, $"port_berths_{scene}.tsv");
            if (File.Exists(bpath))
            {
                foreach (string line in File.ReadLines(bpath))
                {
                    if (line.StartsWith("#")) continue;
                    string[] f = line.Split('\t');
                    if (f.Length < 5) continue;
                    try
                    {
                        _berths[f[0]] = (new Vec2(float.Parse(f[1], inv), float.Parse(f[2], inv)), new Vec2(float.Parse(f[3], inv), float.Parse(f[4], inv)));
                    }
                    catch (FormatException) { }
                }
                Log.Info($"port berths: {_berths.Count} sea ports' berths joined to the open sea in {Path.GetFileName(bpath)}");
            }
            string path = Path.Combine(WorldData.Root, $"native_settlements_{scene}.tsv");
            if (!File.Exists(path)) return;
            foreach (string line in File.ReadLines(path))
            {
                string[] f = line.Split('\t');
                if (f.Length < 6 || f[1] != "port") continue;
                try
                {
                    _rows[f[0]] = (new Vec2(float.Parse(f[2], inv), float.Parse(f[3], inv)), new Vec2(float.Parse(f[4], inv), float.Parse(f[5], inv)));
                }
                catch (FormatException) { }
            }
            Log.Info($"port quays: {_rows.Count} shipyard scenes in {Path.GetFileName(path)}");
        }
    }
}
