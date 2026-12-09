using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>What a furlong's work depends on (R-121 week 5, tools/design/SARGOT_PEOPLE.md P1): the labour a field asks of its village.</summary>
    public enum FieldTask { Dig, Harvest }

    /// <summary>
    /// One row of <c>native_worksites_&lt;scene&gt;.tsv</c>: <c>kind x y z facing_deg village_id [radius] [crop] [furlong] [home_x home_y home_z] [farm]</c> (the world lane's countryside.py and, for fields, the land-growth builder write it).
    /// No game types, so tests/CalradiaWorldEngine.Tests runs it. The reading is exactly what WorkSites.Of read inline before this file (the radius defaults to 7 m when absent or 1 m or less; the facing is
    /// degrees from +y); the new part is the eighth column, the crop of a furlong.
    /// </summary>
    public struct WorkSiteRow
    {
        public string Kind, Village, Crop, Furlong;
        public float X, Y, Z, FacingDeg, Radius;
        /// <summary>D158 (FarmYardRules): a farm yard site's own home, the house door (columns 10-12), and the farm's land_places id (column 13).</summary>
        public bool HasHome;
        public float HomeX, HomeY, HomeZ;
        public string Farm;
    }

    public static class WorkSiteRows
    {
        /// <summary>The row of one line, or false for a comment, a blank line, a row with fewer than six columns or a number that does not read. The kind is returned lower-cased and trimmed; whether the kind is KNOWN is the caller's.</summary>
        public static bool TryParse(string line, out WorkSiteRow row)
        {
            row = default(WorkSiteRow);
            if (string.IsNullOrEmpty(line) || line[0] == '#') return false;
            string[] f = line.Split('\t');
            var inv = CultureInfo.InvariantCulture;
            if (f.Length < 6 || !float.TryParse(f[1], NumberStyles.Float, inv, out float x) || !float.TryParse(f[2], NumberStyles.Float, inv, out float y) ||
                !float.TryParse(f[3], NumberStyles.Float, inv, out float z) || !float.TryParse(f[4], NumberStyles.Float, inv, out float deg)) return false;
            float r = f.Length > 6 && float.TryParse(f[6], NumberStyles.Float, inv, out float rr) && rr > 1f ? rr : 7f;
            row = new WorkSiteRow
            {
                Kind = f[0].Trim().ToLowerInvariant(), X = x, Y = y, Z = z, FacingDeg = deg, Village = f[5].Trim(), Radius = r,
                Crop = f.Length > 7 ? FieldRules.ParseCrop(f[7]) : "",
                Furlong = f.Length > 8 ? f[8].Trim() : "",   // (the ninth column: the furlong's id, the same as land_work's last column; S5 04bee53d)
                Farm = f.Length > 12 ? f[12].Trim() : "",
            };
            // D158: the home, all three numbers or none (a row whose home does not read is an ordinary site with its village's homes)
            if (f.Length > 11 && float.TryParse(f[9], NumberStyles.Float, inv, out float hx) && float.TryParse(f[10], NumberStyles.Float, inv, out float hy) &&
                float.TryParse(f[11], NumberStyles.Float, inv, out float hz))
            {
                row.HasHome = true;
                row.HomeX = hx;
                row.HomeY = hy;
                row.HomeZ = hz;
            }
            return true;
        }
    }

    /// <summary>
    /// The pure rules of field work (battle_settings field_work, default 0): which crop a furlong carries, what it asks of its people in a season, and how many furlongs and workers one place may hold. The calendar of
    /// hours, the weather and the holy days stay WorkCalendar's; this only says which of a furlong's spots matter in which season. The seasonal table is a proposal from the farming year of the 1100-1300 open fields
    /// (spring corn sown in spring, winter corn sown in autumn, fallow ploughed in summer, both corns reaped in late summer), to be judged by the dawn, noon and dusk ride, not a measured fact.
    /// </summary>
    public static class FieldRules
    {
        public const string WinterCorn = "winter_corn", SpringCorn = "spring_corn", Fallow = "fallow", Grass = "grass";

        /// <summary>The other planned land (S5's --land-growth-work-kinds): rows of kind field with one of these as the crop. Only field_work_plan staffs them (from the plan's rows of that kind); without it they are skipped.</summary>
        public const string Vine = "vine", Olive = "olive", Flax = "flax", Garden = "garden", Meadow = "meadow";

        /// <summary>A crop word that only the land plan works (no season table of its own).</summary>
        public static bool PlanOnly(string crop) => crop == Vine || crop == Olive || crop == Flax || crop == Garden || crop == Meadow;

        /// <summary>The plan's kind of land a field row stands for: its crop for the plan-only kinds, else "field" (the three corns, or none).</summary>
        public static string LandKind(string crop) => PlanOnly(crop) ? crop : "field";

        /// <summary>The most workers one furlong holds, and the most furlongs staffed round the player at once: 24 by day (SARGOT_PEOPLE.md section 4).</summary>
        public const int WorkersPerFurlong = 6, FurlongsNear = 4;

        /// <summary>The campaign's season numbers (CampaignTime.Seasons): spring 0, summer 1, autumn 2, winter 3.</summary>
        public const int Spring = 0, Summer = 1, Autumn = 2, Winter = 3;

        /// <summary>The crop named in a row, as the builder writes it (S5, 2026-11-22: <c>winter</c>, <c>spring</c>, <c>fallow</c> for a field, <c>grass</c> for a pasture) or spelled out ("winter corn", "Winter_Corn", " spring-corn "):
        /// the canonical id (winter_corn, spring_corn, fallow, grass); anything else is "" (no crop: the furlong is worked as a plain site).</summary>
        public static string ParseCrop(string text)
        {
            string t = (text ?? "").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            if (t == "winter") t = WinterCorn;
            else if (t == "spring") t = SpringCorn;
            return t == WinterCorn || t == SpringCorn || t == Fallow || t == Grass || PlanOnly(t) ? t : "";
        }

        /// <summary>The share of this furlong's spots of this task that are worth using, 0 to 1, in this season (0 spring .. 3 winter) and day of the season (0 based). It multiplies WorkCalendar.Share, which already
        /// carries the hours and the farming year in general: so a crop only ever narrows the year. No crop (an old row, a furlong the builder did not name) leaves the calendar as it is (1).</summary>
        public static float CropShare(string crop, FieldTask task, int season, int dayOfSeason)
        {
            if (string.IsNullOrEmpty(crop)) return 1f;
            if (PlanOnly(crop)) return 0f;   // (the plan alone works these; the calendar never does)
            if (task == FieldTask.Harvest) return crop == Fallow ? 0f : 1f;   // both corns are reaped in the calendar's harvest weeks; a fallow carries nothing
            switch (crop)
            {
                case SpringCorn:   // sown in spring, hoed through the summer, the stubble turned in autumn
                    return season == Spring || season == Summer ? 1f : season == Autumn ? 0.5f : 0f;
                case WinterCorn:   // sown in autumn, standing through the winter and spring; a little weeding in summer
                    return season == Autumn ? 1f : season == Summer ? 0.5f : 0f;
                case Fallow:       // ploughed twice to kill the weeds: late spring and summer
                    return season == Summer ? 1f : season == Spring && dayOfSeason >= 5 ? 0.5f : 0f;
            }
            return 1f;
        }

        /// <summary>Fills <paramref name="into"/> (cleared first) with the ids of the at most <paramref name="max"/> nearest furlongs: the ones to staff; the rest wait until the player is closer. Ties keep the order given, a repeated id counts once.
        /// Input: id and distance in metres. No LINQ and no allocation beyond the set's own growth: WorkLife calls it every second.</summary>
        public static void Nearest(List<KeyValuePair<string, float>> furlongs, int max, HashSet<string> into)
        {
            into.Clear();
            if (furlongs == null || max <= 0) return;
            for (int k = 0; k < max; k++)
            {
                int best = -1;
                for (int i = 0; i < furlongs.Count; i++)
                {
                    if (into.Contains(furlongs[i].Key)) continue;
                    if (best < 0 || furlongs[i].Value < furlongs[best].Value) best = i;
                }
                if (best < 0) break;
                into.Add(furlongs[best].Key);
            }
        }

        /// <summary>Where the day's workers may go: the cap of a furlong, or of a plain site where a site is not a field.</summary>
        public static int Cap(bool isField, int plainSiteCap) => isField ? WorkersPerFurlong : plainSiteCap;
    }
}
