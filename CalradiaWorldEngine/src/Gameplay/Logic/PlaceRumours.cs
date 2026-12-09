using System;
using System.Collections.Generic;
using System.Linq;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>One thing a patron or a notice can say about a place that stands in the valley: where it is, in a countryman's words, and what it is.</summary>
    public sealed class PlaceLead
    {
        public string PlaceId = "", Kind = "";
        /// <summary>Whole sentence, as a patron says it.</summary>
        public string Rumour = "";
        /// <summary>Short noun phrase for a pin or a notice ("the inn by Wayhyll"), and the way there ("an hour's walk to the north-east of Sargot").</summary>
        public string What = "", Where = "";
        public float X, Y, Distance;
    }

    /// <summary>
    /// Valley places in the words of a tavern and a notice board (VALLEY_RPG_PLAN.md item 2; battle_settings tavern_place_rumours and board_places).
    /// Everything said comes from S5's place table (<see cref="LandPlaceTable"/>, the places that stand: <see cref="LandPlaceTable.Stands"/>) and the
    /// way there from <see cref="LandWords"/>; a number the table doesn't have is simply not said, and nothing is made up to fill a gap (the same rule
    /// as LandMeetings). The patron's colour is only colour: "they say". No game types: the xUnit project compiles it (PlaceRumourTests).
    /// </summary>
    public static class PlaceRumours
    {
        /// <summary>Places nearer than <see cref="MinMetres"/> to where the speaker is are in sight and not worth a word; farther than <see cref="Reach"/> are out of the valley.</summary>
        public const float MinMetres = 250f, Reach = 6500f;

        /// <summary>The kinds worth a word, in the order a notice lists them: somewhere to stay, a mill, a smith, a roadside cross, a lonely stretch, news of a hamlet, an empty holding.</summary>
        public static readonly string[] Kinds = { "inn", "alehouse", "windmill", "mill", "smithy", "cross", "lurk", "hamlet", "deserted", "deserted_hamlet" };

        /// <summary>The causes of the crosses that have an event (ModuleData/cwe_land_events.xml: land_cross_*); PlaceRumourTests reads the file and fails when this drifts from it.</summary>
        public static readonly string[] CrossCauses = { "cart_over", "drowned", "died_road", "robbed_wood" };

        /// <summary>
        /// A place a patron may send someone to: one of the <see cref="Kinds"/> that stands, and only where something happens when the rider gets there (the land's
        /// events, cwe_land_events.xml, ask for it: a mill of 150 households, a smith of 20, a hamlet of 3 still lived in, a cross with a cause, a house by the road, an
        /// empty holding, a lonely stretch). A lead to a place where nothing is asked of the rider is a trap, not a rumour.
        /// </summary>
        public static bool Tellable(LandPlace p)
        {
            if (p == null || Array.IndexOf(Kinds, p.Kind) < 0 || !LandPlaceTable.Stands(p)) return false;
            switch (p.Kind)
            {
                case "mill":
                case "windmill": return p.Households >= 150f;
                case "smithy": return p.Households >= 20f;
                case "hamlet": return p.Households >= 3f && p.Fate != "deserted";
                case "cross": return Array.IndexOf(CrossCauses, p.Cause) >= 0;
                case "deserted":
                case "deserted_hamlet": return p.Fate == "deserted" || p.Fate.Length == 0;
                default: return true;
            }
        }

        /// <summary>
        /// Every tellable place between <see cref="MinMetres"/> and <paramref name="reach"/> of (ox, oy), nearest first. <paramref name="from"/> is the speaker's
        /// own place ("Sargot"). <paramref name="anchor"/> names the settlement a place is by (its owner, or the nearest named one), or "" / null.
        /// </summary>
        public static List<PlaceLead> Leads(LandPlaceTable t, float ox, float oy, float reach, string from, Func<LandPlace, string> anchor, float[] window = null)
        {
            var list = new List<PlaceLead>();
            if (t == null) return list;
            foreach (LandPlace p in t.Places)
            {
                if (!Tellable(p)) continue;
                if (window != null && (p.X < window[0] || p.Y < window[1] || p.X > window[2] || p.Y > window[3])) continue;   // (S5's table covers the whole map; a window build only the valley)
                float dx = p.X - ox, dy = p.Y - oy, d = (float)Math.Sqrt(dx * dx + dy * dy);
                if (d < MinMetres || d > reach) continue;
                string by = anchor == null ? "" : anchor(p) ?? "";
                string where = LandWords.Where(dx, dy) + (string.IsNullOrEmpty(from) ? "" : " of " + from);
                list.Add(new PlaceLead { PlaceId = p.Id, Kind = p.Kind, X = p.X, Y = p.Y, Distance = d, Where = where, What = What(p, by), Rumour = Say(t, p, by, where) });
            }
            list.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            return list;
        }

        /// <summary>
        /// The playable window as four numbers (x0, y0, x1, y1 in the table's metres) from "1046,2115,5283,7467" or any text with "window=" before them
        /// (a table's header comment "# window=1046,2115,5283,7467"); null when there is none or it does not make a rectangle.
        /// </summary>
        public static float[] ParseWindow(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            int at = text.IndexOf("window=", StringComparison.Ordinal);
            string[] f = (at >= 0 ? text.Substring(at + 7) : text).Trim().Split(new[] { ',', ' ', ';', '	' }, StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 4) return null;
            var w = new float[4];
            for (int i = 0; i < 4; i++)
                if (!float.TryParse(f[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out w[i])) return null;
            return w[2] > w[0] && w[3] > w[1] ? w : null;
        }

        /// <summary>"the inn by Wayhyll", "Usanc's windmill": what a pin or a notice calls it.</summary>
        public static string What(LandPlace p, string by)
        {
            bool has = !string.IsNullOrEmpty(by);
            switch (p.Kind)
            {
                case "inn": return has ? $"the inn by {by}" : "a wayside inn";
                case "alehouse": return has ? $"{by}'s alehouse" : "an alehouse";
                case "windmill": return has ? $"{by}'s windmill" : "a windmill";
                case "mill": return has ? $"{by}'s mill" : "a mill";
                case "smithy": return has ? $"the smithy by {by}" : "a smithy";
                case "cross": return has ? $"the cross by {by}" : "a wayside cross";
                case "lurk": return has ? $"the lonely stretch by {by}" : "a lonely stretch of road";
                case "hamlet": return has ? $"the hamlet by {by}" : "a hamlet";
                case "deserted":
                case "deserted_hamlet": return has ? $"the empty holding by {by}" : "an empty holding";
                default: return has ? $"a place by {by}" : "a place";
            }
        }

        /// <summary>A patron's sentence about the place. A varied wording is picked by the place's own id, so the same place is always said the same way.</summary>
        public static string Say(LandPlaceTable t, LandPlace p, string by, string where)
        {
            string what = What(p, by);
            string cap = char.ToUpperInvariant(what[0]) + what.Substring(1);
            int v = (int)(Hash(p.Id) % 3u);
            switch (p.Kind)
            {
                case "inn":
                    return v == 0 ? $"{cap}, {where}: a bed and a hot meal, and the keeper hears everything that passes the door."
                         : v == 1 ? $"If you want a roof for the night, there is {what}, {where}. They say the keeper talks to anyone who buys."
                         : $"{cap}, {where}. Carters stop there, so there is always news.";
                case "alehouse":
                    return v == 0 ? $"{cap}, {where}: thin ale, thick talk. The district drinks there on market days."
                         : v == 1 ? $"There's {what}, {where}, if this room's too dear for you."
                         : $"Try {what}, {where}. They say you hear more in an alehouse than from any reeve.";
                case "windmill":
                case "mill":
                    return v == 0 ? $"{cap}, {where}: it grinds for the whole district, they say, and the miller knows who owes whom."
                         : v == 1 ? $"You'll see {what}'s {(p.Kind == "windmill" ? "sails" : "wheel")} from the road, {where}. The miller hears the whole district's business."
                         : $"Grain goes to {what}, {where}. The miller is always short of carters.";
                case "smithy":
                    return v == 0 ? $"{cap}, {where}: a smith keeps a forge there for the carters and the villages round."
                         : v == 1 ? $"There is {what}, {where}. They say he mends what the town armourers charge double for."
                         : $"If something wants mending, there is {what}, {where}.";
                case "cross":
                    return v == 0 ? $"There's a cross at the roadside, {where}{(string.IsNullOrEmpty(by) ? "" : ", near " + by)}. Travellers leave a coin there. Ask a countryman why."
                         : v == 1 ? $"{cap}, {where}: the road folk touch it as they pass. There's a story, if you find someone to tell it."
                         : $"Pass the cross, {where}{(string.IsNullOrEmpty(by) ? "" : ", by " + by)}, and listen to what the carters say there.";
                case "lurk":
                {
                    string passers = float.IsNaN(p.Flow) ? "" : LandWords.Passers(p.Flow);
                    return passers.Length == 0
                        ? $"There's a lonely stretch of road, {where}{(string.IsNullOrEmpty(by) ? "" : ", past " + by)}. Mind it: that is where people are robbed."
                        : $"There's a lonely stretch of road, {where}{(string.IsNullOrEmpty(by) ? "" : ", past " + by)}. {Capital(passers)} pass there in a day, and not all of them get through.";
                }
                case "hamlet":
                {
                    string hh = float.IsNaN(p.Households) ? "" : $" with {LandWords.Count((int)Math.Round(p.Households))} {(Math.Round(p.Households) == 1 ? "household" : "households")}";
                    int? a = AgeOf(t, p);
                    string age = a is int y && y >= 0 ? (y >= 100 ? ", older than anyone living remembers" : $", settled {LandWords.Years(y)}") : "";
                    string tail = a is int z && z >= 0 && z <= 12 ? " They are still raising roofs and want for everything." : "";
                    return $"{cap}, {where}{hh}{age}.{tail}";
                }
                case "deserted":
                case "deserted_hamlet":
                {
                    string since = AgeOf(t, p) is int a && a > 0 ? (a >= 100 ? " longer than anyone living remembers" : $" these {LandWords.Count(a)} years") : "";
                    return $"{cap}, {where}, has stood empty{since}. The district keeps away from it, and nobody will say why.";
                }
            }
            return $"{cap}, {where}.";
        }

        /// <summary>Years the place has stood in its last state: since its last change, or its founding; null when the table doesn't say.</summary>
        private static int? AgeOf(LandPlaceTable t, LandPlace p)
        {
            if (t == null || t.RunYear == int.MinValue) return null;
            if (p.Changed != int.MinValue) return t.RunYear - p.Changed;
            return t.Age(p);
        }

        private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        /// <summary>FNV-1a of a place's id: stable across runs and machines (string.GetHashCode is neither).</summary>
        public static uint Hash(string id)
        {
            uint h = 2166136261u;
            foreach (char c in id ?? "") { h ^= c; h *= 16777619u; }
            return h;
        }

        /// <summary>
        /// One lead for a patron to let slip: the kind is chosen by <paramref name="seed"/> from the kinds with an untold place, then one of that kind's
        /// three nearest untold places. Null only when there are no leads at all; when all have been told once, the told set is cleared first (the patron
        /// repeats himself rather than going quiet), which is the caller's to know: see <see cref="Fresh"/>.
        /// </summary>
        public static PlaceLead Pick(List<PlaceLead> leads, ICollection<string> told, int seed)
        {
            if (leads == null || leads.Count == 0) return null;
            var fresh = Fresh(leads, told);
            if (fresh.Count == 0) fresh = leads;
            string[] kinds = Kinds.Where(k => fresh.Any(l => l.Kind == k)).ToArray();
            string kind = kinds[(int)((uint)seed % (uint)kinds.Length)];
            var ofKind = fresh.Where(l => l.Kind == kind).Take(3).ToList();   // (leads are nearest first)
            return ofKind[(int)(((uint)seed / (uint)kinds.Length) % (uint)ofKind.Count)];
        }

        /// <summary>The leads not told yet.</summary>
        public static List<PlaceLead> Fresh(List<PlaceLead> leads, ICollection<string> told) =>
            leads.Where(l => told == null || !told.Contains(l.PlaceId)).ToList();

        /// <summary>
        /// The leads a notice board carries: at most <paramref name="max"/>, one of each kind, the nearest of each, in the order of <see cref="Kinds"/>
        /// (somewhere to stay first), alehouses only when there is no inn. A board is the same every visit while the table is the same.
        /// </summary>
        public static List<PlaceLead> Sheets(List<PlaceLead> leads, int max)
        {
            var sheets = new List<PlaceLead>();
            if (leads == null) return sheets;
            bool inn = leads.Any(l => l.Kind == "inn");
            foreach (string k in Kinds)
            {
                if (sheets.Count >= max) break;
                if (k == "alehouse" && inn) continue;
                if (k == "deserted_hamlet" && leads.Any(l => l.Kind == "deserted")) continue;
                PlaceLead l = leads.FirstOrDefault(x => x.Kind == k);
                if (l != null) sheets.Add(l);
            }
            return sheets;
        }

        /// <summary>The line on a notice: the place, the way there, the pencil.</summary>
        public static string Sheet(PlaceLead l)
        {
            string head;
            switch (l.Kind)
            {
                case "inn": case "alehouse": head = "Beds and a hearth"; break;
                case "windmill": case "mill": head = "Grain ground"; break;
                case "smithy": head = "Smith at work"; break;
                case "cross": head = "A cross on the road"; break;
                case "lurk": head = "Take care on the road"; break;
                case "hamlet": head = "New settlers"; break;
                default: head = "Empty holding"; break;
            }
            return $"{head}: {l.What}, {l.Where}.";
        }
    }
}
