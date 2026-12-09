using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.People
{
    /// <summary>One district of a city (CITIES_1200.md 4.4): a disc of the city's ground with a kind and a crowd weight.</summary>
    internal sealed class District
    {
        public string Settlement, Id, Kind;
        public Vec2 Centre;
        public float Radius, Density = 1f, Open = 7f, Close = 19f;

        /// <summary>Whether the district is lively at an hour: from its opening hour to its closing hour (a market's morning, a
        /// workshop quarter till dusk, a harbour all day, a tavern street into the night); wrapping past midnight allowed.</summary>
        public bool LivelyAt(float hour) => Open <= Close ? hour >= Open && hour < Close : hour >= Open || hour < Close;
    }

    /// <summary>
    /// The people side of the new districts of a city (CITIES_1200.md 4.6; battle_settings district_crowd). The world builder (S5, from the
    /// plan file's `districts` and `crowd`) writes `native_districts_&lt;world&gt;.tsv`, one row per district, tab separated:
    /// <code>settlement  district  kind  cx  cy  radius  density  open_h  close_h</code>
    /// -- <c>kind</c> lower_town, posad, medina, harbour, suburb, gardens, forum, camp or core; the disc in world coordinates; <c>density</c>
    /// the district's weight in the crowd (1 = an ordinary quarter; a forum 2, gardens 0.3); <c>open_h</c>, <c>close_h</c> the hours it
    /// is lively (default 7 and 19). The block spots go into native_spots_&lt;world&gt;.tsv with the district's id as an optional tenth
    /// column. No file, or no row for a settlement: it has no districts, and nothing here changes.
    /// </summary>
    internal static class Districts
    {
        private static Dictionary<string, List<District>> _by;
        private static string _scene;

        private static Dictionary<string, List<District>> Table()
        {
            string scene = Mission.Current?.SceneName ?? "";
            if (_by != null && _scene == scene) return _by;
            _scene = scene;
            _by = new Dictionary<string, List<District>>();
            string path = Path.Combine(WorldData.Root, $"native_districts_{scene}.tsv");
            if (!File.Exists(path)) return _by;
            var inv = CultureInfo.InvariantCulture;
            foreach (string line in File.ReadLines(path))
            {
                string[] f = line.Split('\t');
                if (f.Length < 6 || line.StartsWith("#")) continue;
                if (!float.TryParse(f[3], NumberStyles.Float, inv, out float x) || !float.TryParse(f[4], NumberStyles.Float, inv, out float y) ||
                    !float.TryParse(f[5], NumberStyles.Float, inv, out float r)) continue;
                var d = new District { Settlement = f[0], Id = f[1], Kind = f[2], Centre = new Vec2(x, y), Radius = r };
                if (f.Length > 6 && float.TryParse(f[6], NumberStyles.Float, inv, out float dens)) d.Density = dens;
                if (f.Length > 7 && float.TryParse(f[7], NumberStyles.Float, inv, out float o)) d.Open = o;
                if (f.Length > 8 && float.TryParse(f[8], NumberStyles.Float, inv, out float c)) d.Close = c;
                if (!_by.TryGetValue(d.Settlement, out List<District> l)) _by[d.Settlement] = l = new List<District>();
                l.Add(d);
            }
            Log.Info($"districts: {_by.Values.Sum(l => l.Count)} districts of {_by.Count} cities");
            return _by;
        }

        /// <summary>The settlement's districts (empty: none).</summary>
        public static List<District> Of(string settlementId) =>
            Table().TryGetValue(settlementId, out List<District> l) ? l : new List<District>();

        public static bool Has(string settlementId) => Table().ContainsKey(settlementId);

        /// <summary>Whether a point is on the ground of one of the settlement's districts (scale widens the discs: leaving 1.25).</summary>
        public static bool Contains(string settlementId, Vec2 p, float scale = 1f)
        {
            if (!BattleSettings.DistrictCrowd) return false;
            foreach (District d in Of(settlementId)) if ((p - d.Centre).LengthSquared < d.Radius * d.Radius * scale * scale) return true;
            return false;
        }

        /// <summary>The district a point lies in (the nearest centre of those whose disc holds it), or null.</summary>
        public static District At(string settlementId, Vec2 p) =>
            Of(settlementId).Where(d => (p - d.Centre).LengthSquared < d.Radius * d.Radius).OrderBy(d => (p - d.Centre).LengthSquared).FirstOrDefault();

        /// <summary>Whether a settlement is a kingdom's capital: its initial home settlement, or the seat of a ruler's clan (Hvalvik for the Nords,
        /// whose initial home is a placeholder castle).</summary>
        public static bool IsCapital(Settlement s)
        {
            if (s == null || !s.IsTown) return false;
            try
            {
                return Kingdom.All.Any(k => k.InitialHomeSettlement == s || k.InitialHomeSettlement != null && !k.InitialHomeSettlement.IsTown && k.RulingClan?.HomeSettlement == s);
            }
            catch (Exception) { return false; }
        }

        /// <summary>The tier's busy-hour crowd in view (the table of CITIES_1200.md 3.2): capitals and regional cities (prosperity 4,000 or more)
        /// above the market towns, by culture.</summary>
        public static int Budget(Settlement s)
        {
            if (s == null) return 0;
            bool capital = IsCapital(s);
            bool regional = !capital && s.IsTown && s.Town != null && s.Town.Prosperity >= 4000f;
            string c = s.Culture?.StringId ?? "";
            switch (c)
            {
                case "khuzait": return capital ? 200 : regional ? 150 : 120;
                case "battania": return capital ? 150 : regional ? 140 : 120;
                case "nord": return capital ? 200 : 150;
                case "sturgia": return capital ? 250 : regional ? 200 : 150;
                default: return capital ? 250 : regional ? 200 : 150;   // empire, vlandia, aserai
            }
        }
    }
}
