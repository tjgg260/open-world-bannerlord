using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// compat_fourberie_rumours (F3) and compat_fourberie_witnesses (F4) (tools/design/COMPAT_FOURBERIE.md): what a Fourberie scheme leaves
    /// behind in the world. Game-free, so xUnit-tested (FourberieRulesTests). Fourberie shows each scheme's end as a result game menu, so
    /// the menu id (read from the native GameMenuOpened event, never from its DLL) says which scheme ended and how. A scheme of persuasion
    /// or pressure (a scam, an incited rebellion, a forced tribute, extortion, a gang trial) leaves a **rumour** the market tells the
    /// next day. A crime (a murder, a heist, a robbery, sabotage, a prison break) leaves a **deed** if someone saw it, and news of an
    /// unnamed crime if no one did; a failed one was seen by definition. Ids as of Fourberie 1.4.5.1: a table that no longer matches
    /// simply matches nothing, and the hooks stand down.
    /// </summary>
    public static class FourberieRules
    {
        public enum Scheme { Scam, Plot, Tribute, Extortion, GangTrial, Assassination, Heist, Robbery, Sabotage, PrisonBreak }

        public enum Where { Town, Castle, Village }

        public struct Result
        {
            public Scheme Scheme;
            public bool Success;
            public Where Where;
            public Result(Scheme scheme, bool success, Where where) { Scheme = scheme; Success = success; Where = where; }
            /// <summary>A crime (deed or unnamed news), or a rumour (hearsay)?</summary>
            public bool IsCrime => Scheme == Scheme.Assassination || Scheme == Scheme.Heist || Scheme == Scheme.Robbery || Scheme == Scheme.Sabotage || Scheme == Scheme.PrisonBreak;
        }

        /// <summary>The result menus of Fourberie 1.4.5.1 (FourberieBehavior's AddGameMenu ids), by id. The spy scan's result
        /// (<c>town_scansuccess</c>) is deliberately absent: nobody in the town hears of it.</summary>
        private static readonly Dictionary<string, Result> Table = new Dictionary<string, Result>(StringComparer.Ordinal)
        {
            ["town_scamsuccess"] = new Result(Scheme.Scam, true, Where.Town),
            ["town_scamfailed"] = new Result(Scheme.Scam, false, Where.Town),
            ["town_plotsuccess"] = new Result(Scheme.Plot, true, Where.Town),
            ["town_plotfailed"] = new Result(Scheme.Plot, false, Where.Town),
            ["town_tributesuccess"] = new Result(Scheme.Tribute, true, Where.Town),
            ["village_extosuccess"] = new Result(Scheme.Extortion, true, Where.Village),
            ["village_exto_fail"] = new Result(Scheme.Extortion, false, Where.Village),
            ["town_domisuccess"] = new Result(Scheme.GangTrial, true, Where.Town),
            ["town_assasuccess"] = new Result(Scheme.Assassination, true, Where.Town),
            ["town_asstrapsucc"] = new Result(Scheme.Assassination, true, Where.Town),
            ["town_carambushsuccess"] = new Result(Scheme.Heist, true, Where.Town),
            ["castle_robsuccess"] = new Result(Scheme.Robbery, true, Where.Castle),
            ["castle_rob_fail"] = new Result(Scheme.Robbery, false, Where.Castle),
            ["castle_sabotagesuccess"] = new Result(Scheme.Sabotage, true, Where.Castle),
            ["castle_sabotagefailed"] = new Result(Scheme.Sabotage, false, Where.Castle),
            ["fb_prison_break_success"] = new Result(Scheme.PrisonBreak, true, Where.Town),
        };

        public static int KnownMenus => Table.Count;
        public static IEnumerable<string> MenuIds => Table.Keys;

        /// <summary>Is this game menu the end of a scheme we tell of?</summary>
        public static bool TryResult(string menuId, out Result result)
        {
            result = default(Result);
            return !string.IsNullOrEmpty(menuId) && Table.TryGetValue(menuId, out result);
        }

        // ---------------- F3: the rumour ----------------

        public const int TextCap = 200;

        /// <summary>The market's version: hearsay, no doer named, in the place's name. "" for a result nobody gossips about (a crime, a
        /// failed tribute...).</summary>
        public static string RumourText(Result r, string place)
        {
            string p = Clean(place);
            if (p.Length == 0 || r.IsCrime) return "";
            switch (r.Scheme)
            {
                case Scheme.Scam:
                    return r.Success ? $"They say someone has been cheating the stalls of {p}. Count your change." : $"They say a cheat was run out of the market at {p}.";
                case Scheme.Plot:
                    return r.Success ? $"They say the people of {p} are tired of their lords, and will listen to anyone who says so." : $"They say a man was driven out of {p} for speaking against the lords.";
                case Scheme.Tribute:
                    return r.Success ? $"They say the shopkeepers of {p} pay a gang now, and sleep the sounder for it." : "";
                case Scheme.Extortion:
                    return r.Success ? $"They say a gang has begun calling on the farms of {p}, and no one will say who." : $"They say the farmers of {p} sent a gang away with their dogs.";
                case Scheme.GangTrial:
                    return r.Success ? $"They say the gangs of {p} have a new master, and he is nobody's friend." : "";
                default:
                    return "";
            }
        }

        /// <summary>Hours until the market has it: between <see cref="DelayMin"/> and <see cref="DelayMin"/> + <see cref="DelaySpread"/>, by seed
        /// (the same scheme in the same town on the same day is told at the same hour).</summary>
        public const int DelayMin = 10, DelaySpread = 12;
        public static int DelayHours(int seed) => DelayMin + (int)((uint)seed % (uint)DelaySpread);

        /// <summary>At most this many rumours planted a campaign day, and none while the same line is still on its way.</summary>
        public const int RumoursPerDay = 3;
        public const int PendingMax = 8;
        /// <summary>A rumour told this long after it was due is stale (a long wait on the road): it is dropped, not told.</summary>
        public const double StaleHours = 72.0;

        public sealed class Pending
        {
            public double DueHours;
            public string SettlementId, Text;
        }

        /// <summary>Rumours on their way to the market.</summary>
        public sealed class RumourQueue
        {
            private readonly List<Pending> _list = new List<Pending>();
            private double _day = double.NaN;
            private int _today;

            /// <summary>Plants a rumour due <paramref name="seed"/>-hours from now, if the day's budget and the queue allow and the line
            /// isn't already on its way. Returns false (nothing planted) otherwise.</summary>
            public bool Plant(double nowHours, string settlementId, string text, int seed)
            {
                if (string.IsNullOrEmpty(settlementId) || string.IsNullOrEmpty(text)) return false;
                double day = Math.Floor(nowHours / 24.0);
                if (day != _day) { _day = day; _today = 0; }
                if (_today >= RumoursPerDay || _list.Count >= PendingMax) return false;
                foreach (Pending p in _list) if (p.SettlementId == settlementId && p.Text == text) return false;
                _list.Add(new Pending { DueHours = nowHours + DelayHours(seed), SettlementId = settlementId, Text = text });
                _today++;
                return true;
            }

            /// <summary>The rumours due now (oldest due first), taken off the queue; ones more than <see cref="StaleHours"/> late are dropped.</summary>
            public List<Pending> Due(double nowHours)
            {
                var due = new List<Pending>();
                for (int i = _list.Count - 1; i >= 0; i--)
                {
                    Pending p = _list[i];
                    if (p.DueHours > nowHours) continue;
                    _list.RemoveAt(i);
                    if (nowHours - p.DueHours <= StaleHours) due.Add(p);
                }
                due.Sort((a, b) => a.DueHours.CompareTo(b.DueHours));
                return due;
            }

            public int Count => _list.Count;
            public void Clear() { _list.Clear(); _day = double.NaN; _today = 0; }
        }

        // ---------------- F4: the crime ----------------

        /// <summary>The deed's text for the news: third person without the doer ("broke into the strongroom at Sargot Castle").</summary>
        public static string DeedText(Result r, string place)
        {
            string p = Clean(place);
            if (p.Length == 0 || !r.IsCrime) return "";
            switch (r.Scheme)
            {
                case Scheme.Assassination: return $"killed a man in the alleys of {p}";
                case Scheme.Heist: return $"took a caravan on the road out of {p}";
                case Scheme.Robbery: return r.Success ? $"broke into the strongroom at {p}" : $"was caught breaking into the strongroom at {p}";
                case Scheme.Sabotage: return r.Success ? $"sabotaged the defences of {p}" : $"was caught sabotaging the defences of {p}";
                case Scheme.PrisonBreak: return $"broke a prisoner out of the dungeon at {p}";
                default: return "";
            }
        }

        /// <summary>The news of the crime when no one saw who did it: the deed without a doer, as an event.</summary>
        public static string UnnamedNews(Result r, string place)
        {
            string p = Clean(place);
            if (p.Length == 0 || !r.IsCrime || !r.Success) return "";
            switch (r.Scheme)
            {
                case Scheme.Assassination: return $"A man was found dead in the alleys of {p}. No one saw who did it.";
                case Scheme.Heist: return $"A caravan was taken on the road out of {p}. No one saw who did it.";
                case Scheme.Robbery: return $"The strongroom at {p} was broken into in the night. No one saw who did it.";
                case Scheme.Sabotage: return $"Something was sabotaged at the defences of {p} in the night. No one saw who did it.";
                case Scheme.PrisonBreak: return $"A prisoner is gone from the dungeon at {p}. No one saw who did it.";
                default: return "";
            }
        }

        /// <summary>Is a crime told as the player's deed (someone saw it, or it failed: caught), or as news of an unnamed crime?</summary>
        public static bool IsSeen(Result r, bool witnessFound) => r.IsCrime && (!r.Success || witnessFound);

        // ---------------- both: no second telling ----------------

        /// <summary>GameMenuOpened can fire again for the same menu (back from an inventory, a talk): the same result in the same place
        /// within <see cref="WindowHours"/> is one scheme.</summary>
        public const double WindowHours = 2.0;

        public sealed class RepeatGuard
        {
            private readonly Dictionary<string, double> _last = new Dictionary<string, double>(StringComparer.Ordinal);

            public bool TryTake(string menuId, string settlementId, double nowHours)
            {
                if (string.IsNullOrEmpty(menuId)) return false;
                string key = menuId + "|" + settlementId;
                if (_last.TryGetValue(key, out double at) && nowHours - at < WindowHours) return false;
                _last[key] = nowHours;
                if (_last.Count > 200)
                {
                    var old = new List<string>();
                    foreach (var kv in _last) if (nowHours - kv.Value >= WindowHours) old.Add(kv.Key);
                    foreach (string k in old) _last.Remove(k);
                }
                return true;
            }

            public void Clear() => _last.Clear();
        }

        private static string Clean(string s) => string.IsNullOrWhiteSpace(s) ? "" : s.Replace('\n', ' ').Replace('\r', ' ').Trim().TrimEnd('.');
    }
}
