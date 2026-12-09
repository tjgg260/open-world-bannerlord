using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// R-163 run words for two integration submods (play:things_sas, play:things_diplomacy; tools/design/MOD_SUBMODS_STATUS.md): the
    /// verdicts, without the game, so tools/tests can hold them. A run word must not force the step it proves (CLAUDE.md section 3):
    /// where the world did not bring the thing about by itself in the run, the verdict is Skip with its reason, never a pass.
    /// </summary>
    public static class ModWordRules
    {
        public enum Verdict { Pass, Fail, Skip }

        public struct Result
        {
            public Verdict Verdict;
            public string Why;
            public Result(Verdict v, string why) { Verdict = v; Why = why ?? ""; }
            public override string ToString() => $"{Verdict}: {Why}";
        }

        /// <summary>A host that moved less than this (m) in the watch did not march: the column is not judged.</summary>
        public const float MarchMetres = 8f;

        /// <summary>Serve as Soldier: the host party marches as a column of shown men. No men shown is a fail (the column is not in the
        /// world); a host that stood still the whole watch (halted, camped) is not judged.</summary>
        public static Result Column(float hostMovedMetres, int menShown, int menMoved)
        {
            if (menShown <= 0) return new Result(Verdict.Fail, "no man of the host party is shown in the world");
            if (hostMovedMetres < MarchMetres) return new Result(Verdict.Skip, $"the host moved {hostMovedMetres:F1} m in the watch (halted or camped): the march is not judged");
            if (menMoved <= 0) return new Result(Verdict.Fail, $"the host moved {hostMovedMetres:F0} m but none of its {menShown} shown men moved with it");
            return new Result(Verdict.Pass, $"the host marched {hostMovedMetres:F0} m with {menShown} men shown, {menMoved} of them moving");
        }

        /// <summary>Diplomacy's envoy: it rides as a party and reaches the lord, or Diplomacy's own invisible messenger went instead (a fail),
        /// or nobody sent one in the run (Diplomacy's messengers are sent from the player's own encyclopedia or kingdom screen: never forced).</summary>
        public static Result Envoy(int sent, int fallbacks, int withParty, int arrived)
        {
            if (fallbacks > 0) return new Result(Verdict.Fail, $"{fallbacks} of Diplomacy's own messengers went instead of our envoy (an invisible point and a pop-up)");
            if (sent <= 0) return new Result(Verdict.Skip, "no messenger was sent in the run (Diplomacy sends one only from the player's own encyclopedia or kingdom screen; not forced)");
            if (withParty < sent) return new Result(Verdict.Fail, $"{sent - withParty} of {sent} envoys had no party riding in the world");
            if (arrived <= 0) return new Result(Verdict.Skip, $"{sent} envoy(s) riding, none at the lord yet when the run ended: arrival not judged");
            return new Result(Verdict.Pass, $"{arrived} of {sent} envoy(s) rode as a party and reached the lord");
        }

        /// <summary>Wars, peaces and pacts made in the run, each cried in the towns of both realms. None made: not judged.</summary>
        public static Result News(int made, int cried)
        {
            if (made <= 0) return new Result(Verdict.Skip, "no war, peace or pact was made in the run: the news is not judged");
            if (cried < made) return new Result(Verdict.Fail, $"{made - cried} of {made} made in the run were not cried in both realms");
            return new Result(Verdict.Pass, $"all {made} made in the run were cried in both realms' towns");
        }

        /// <summary>A proclamation of the player's town's realm, read by the crier there. Nothing for that realm, or no reading hour passed
        /// while the player was in the town: not judged.</summary>
        public static Result ReadAtHome(int forHome, int readAtHome, int readingHoursInside)
        {
            if (forHome <= 0) return new Result(Verdict.Skip, "no news of the home realm came in the run: the crier is not judged");
            if (readingHoursInside <= 0) return new Result(Verdict.Skip, $"{forHome} item(s) for the home realm, but no reading hour (8, 12, 17) passed with the player in town");
            if (readAtHome <= 0) return new Result(Verdict.Fail, $"{forHome} item(s) for the home realm and {readingHoursInside} reading hour(s) passed in town, none read there");
            return new Result(Verdict.Pass, $"{readAtHome} of {forHome} item(s) read by the crier in the home town");
        }

        /// <summary>Nothing over the world: no game menu was shown over the world mission, and no pop-up came up.</summary>
        public static Result Quiet(int menuLooks, int popups, string what)
        {
            if (menuLooks > 0 && popups > 0) return new Result(Verdict.Fail, $"a menu over the world in {menuLooks} look(s) and {popups} pop-up(s) ({what})");
            if (menuLooks > 0) return new Result(Verdict.Fail, $"a menu over the world in {menuLooks} look(s) ({what})");
            if (popups > 0) return new Result(Verdict.Fail, $"{popups} pop-up(s) over the world ({what})");
            return new Result(Verdict.Pass, "no menu and no pop-up over the world");
        }

        /// <summary>The crier's reading hours (CampaignTime hours of day).</summary>
        public static readonly float[] ReadingHours = { 8f, 12f, 17f };

        /// <summary>How many reading hours fall in (fromHours, toHours], both absolute campaign hours.</summary>
        public static int ReadingHoursCrossed(double fromHours, double toHours)
        {
            if (!(toHours > fromHours)) return 0;
            int n = 0;
            for (long day = (long)Math.Floor(fromHours / 24.0); day <= (long)Math.Floor(toHours / 24.0); day++)
                foreach (float h in ReadingHours)
                {
                    double at = day * 24.0 + h;
                    if (at > fromHours && at <= toHours) n++;
                }
            return n;
        }

        /// <summary>The key of a pair of realms, the same both ways round.</summary>
        public static string PairKey(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;

        /// <summary>The pairs whose war state changed between two looks (a pair missing from one look is left out: a realm born or gone).
        /// Each: the two ids and whether they are at war now.</summary>
        public static List<(string A, string B, bool War)> Changes(IDictionary<string, bool> before, IDictionary<string, bool> after)
        {
            var list = new List<(string, string, bool)>();
            if (before == null || after == null) return list;
            foreach (KeyValuePair<string, bool> kv in after)
            {
                if (!before.TryGetValue(kv.Key, out bool was) || was == kv.Value) continue;
                int bar = kv.Key.IndexOf('|');
                if (bar <= 0 || bar >= kv.Key.Length - 1) continue;
                list.Add((kv.Key.Substring(0, bar), kv.Key.Substring(bar + 1), kv.Value));
            }
            list.Sort((x, y) => string.CompareOrdinal(x.Item1 + "|" + x.Item2, y.Item1 + "|" + y.Item2));
            return list;
        }

        /// <summary>Whether a matter between realms a and b was cried in both: a proclamation for a's towns naming b, and one for b's naming a
        /// (names as the crier says them). Each item: the realm whose towns hear it, and its text.</summary>
        public static bool CriedInBoth(IEnumerable<(string Realm, string Text)> news, string a, string b)
        {
            if (news == null || string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            bool inA = false, inB = false;
            foreach ((string realm, string text) in news)
            {
                if (text == null) continue;
                if (realm == a && text.IndexOf(b, StringComparison.Ordinal) >= 0) inA = true;
                if (realm == b && text.IndexOf(a, StringComparison.Ordinal) >= 0) inB = true;
            }
            return inA && inB;
        }
    }
}
