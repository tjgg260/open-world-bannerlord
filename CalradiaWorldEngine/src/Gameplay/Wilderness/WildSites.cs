using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Wilderness
{
    /// <summary>
    /// The wilderness sites of the world (tools/world/wilderness.py: wilderness_sites_&lt;scene&gt;.tsv in the world data
    /// folder): inns, relay posts, trading posts, forts, towers, beacons, campgrounds, village satellites, landmarks,
    /// hermitages, ruins and tolls, each owned by a settlement (WILDERNESS_DESIGN.md 5.1: world-only objects, not
    /// campaign Settlements; they follow their owner's culture, clan and realm at runtime).
    /// </summary>
    public sealed class WildSite
    {
        public string Id, Kind, Culture, OwnerId, Template;
        public Vec2 At;
        public float Z, Heading, Radius;
        public HashSet<string> Flags = new HashSet<string>();

        private Settlement _owner;
        public Settlement Owner => _owner ?? (_owner = string.IsNullOrEmpty(OwnerId) ? null : Settlement.Find(OwnerId));
        /// <summary>The fortification whose market, tavern data and tax the site borrows: the owner, or a village's
        /// bound town or castle.</summary>
        public Settlement Market => Owner?.IsVillage == true ? Owner.Village?.Bound : Owner;
        public string Name => $"{Kind.Replace('_', ' ')} near {Owner?.Name?.ToString() ?? "nowhere"}";
    }

    public static class WildSites
    {
        private static List<WildSite> _all;
        private static string _scene;

        public static string LastError { get; private set; }

        public static IReadOnlyList<WildSite> All(string scene)
        {
            if (_all != null && _scene == scene) return _all;
            _scene = scene;
            _all = new List<WildSite>();
            string path = Path.Combine(ModulePaths.Data, $"wilderness_sites_{scene}.tsv");
            if (!File.Exists(path))
            {
                LastError = $"no {Path.GetFileName(path)} in the world data (tools/world/wilderness.py writes it)";
                Log.Info("wilderness: " + LastError);
                return _all;
            }
            var inv = CultureInfo.InvariantCulture;
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split('\t');
                if (f.Length < 11) continue;
                try
                {
                    _all.Add(new WildSite
                    {
                        Id = f[0], Kind = f[1], Culture = f[2], OwnerId = f[3],
                        At = new Vec2(float.Parse(f[4], inv), float.Parse(f[5], inv)), Z = float.Parse(f[6], inv),
                        Heading = float.Parse(f[7], inv), Radius = float.Parse(f[8], inv),
                        Flags = new HashSet<string>(f[9].Split(',').Where(x => x.Length > 0)), Template = f[10],
                    });
                }
                catch (FormatException)
                {
                }
            }
            Log.Info($"wilderness: {_all.Count} sites ({string.Join(", ", _all.GroupBy(s => s.Kind).Select(g => $"{g.Count()} {g.Key}"))})");
            return _all;
        }

        public static IEnumerable<WildSite> Near(string scene, Vec2 at, float radius) => All(scene).Where(s => (s.At - at).LengthSquared < radius * radius);

        public static void Reset() => _all = null;
    }
}
