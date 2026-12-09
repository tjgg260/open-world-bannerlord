using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.WorldStory.Sim
{
    /// <summary>One thing that really happened, as the quest parts see it: its kind, its own id, and which facts about it are known.</summary>
    public sealed class QuestCause
    {
        public string Kind, Id;
        public readonly HashSet<string> Facts = new HashSet<string>();

        public QuestCause(string kind, string id, params string[] facts)
        {
            Kind = kind;
            Id = id;
            if (facts != null) foreach (string f in facts) if (!string.IsNullOrEmpty(f)) Facts.Add(f);
        }

        public bool Has(string fact) => string.IsNullOrEmpty(fact) || Facts.Contains(fact);
    }

    /// <summary>A quest put together from parts: what it is about, what is wanted, what stands in the way, how it can be done, and what the
    /// world does if nobody comes. <see cref="Shell"/> is the arising quest that carries it in the game.</summary>
    public sealed class QuestPlan
    {
        public string Cause, CauseId, Want, Shell, Obstacle, Ignore;
        public string[] Ways;

        public override string ToString() => $"{Cause}:{Want} ({Obstacle}; {string.Join("/", Ways ?? new string[0])})";
    }

    /// <summary>
    /// The quest parts (R-126, tools/design/QUESTS_FROM_THE_WORLD.md sections 2 and 3): a quest is built from a cause, a want, an obstacle and
    /// ways through, not picked from a list. Each part names the facts it needs; without them it is not offered, and without a cause there is
    /// no quest at all. The salt (the campaign's id) orders the plans one cause allows, so the same robbery is a hunt in one campaign and a
    /// matter of getting the goods back in another, and the same campaign gives the same answer after a load. With no salt the order is the
    /// table's, which for the old causes is today's quest. Pure: no TaleWorlds types (tools/tests).
    /// </summary>
    public static class QuestParts
    {
        // Facts a cause can carry (filled by the game from the campaign; a fact that isn't known is simply absent).
        public const string FGoods = "goods";         // what was taken is a thing that can be brought back (a village's own produce)
        public const string FBand = "band";           // the band that did it is still out there
        public const string FCamp = "camp";           // the band has a camp (a hideout) someone near could point to
        public const string FNext = "next";           // a place in the enemy's path that hasn't heard
        public const string FRaider = "raider";       // the raider or host is still in the field
        public const string FVillage = "village";     // a village of people who need feeding
        public const string FTown = "town";           // a town of people who need feeding
        public const string FHost = "host";           // a host to be counted
        public const string FSpot = "spot";           // someone lives near where it happened
        public const string FRealm = "realm";         // the realm in question still stands
        public const string FOther = "other";         // a second notable in the giver's town who would pay to know first
        public const string FStory = "story";         // a story about a birth, true or not
        public const string FLedger = "r62";          // an R-62 ledger entry (feud, captive): castable once that branch is in

        private sealed class WayDef
        {
            public string Id, Needs;
        }

        private sealed class WantDef
        {
            public string Id, Shell, Ignore;
            public string[] Needs;
            public WayDef[] Ways;
            public WayDef[] Obstacles;
        }

        private static WayDef W(string id, string needs = null) => new WayDef { Id = id, Needs = needs };

        /// <summary>Which wants each cause allows, in today's order (the first is what the old templates offered).</summary>
        private static readonly Dictionary<string, string[]> CauseWants = new Dictionary<string, string[]>
        {
            ["robbed"] = new[] { "recover", "hunt" },       // bandits beat a village's carts or a caravan
            ["warloss"] = new[] { "recover", "warn" },      // a lord at war beat them
            ["raided"] = new[] { "relief", "warn" },        // a village raided and burned
            ["starving"] = new[] { "grain" },               // a town with no bread
            ["muster"] = new[] { "count", "warn" },         // a host gathered
            ["death"] = new[] { "witness" },                // a lord killed in battle, executed or murdered
            ["claim"] = new[] { "letter" },                 // a vote, a rising, a defection, a claim, a faction
            ["birth"] = new[] { "birth" },                  // a bastard or false-heir story
            ["feud"] = new[] { "settle" },                  // R-62: a feud the houses would end
            ["captive"] = new[] { "ransom" },               // R-62: a lord held for ransom
            ["band"] = new[] { "hunt", "warn" },            // R-126 phase 2: a band seen by a village or a town now (world_quests_near)
        };

        private static readonly Dictionary<string, WantDef> Wants = new Dictionary<string, WantDef>
        {
            ["recover"] = new WantDef { Id = "recover", Shell = "recover", Ignore = "loss_stands", Needs = new[] { FGoods },
                Ways = new[] { W("fight", FBand), W("buy") }, Obstacles = new[] { W("band", FBand), W("price") } },
            ["hunt"] = new WantDef { Id = "hunt", Shell = "hunt", Ignore = "band_moves_on", Needs = new[] { FBand },
                Ways = new[] { W("fight", FBand), W("find_camp", FCamp) }, Obstacles = new[] { W("band", FBand) } },
            ["warn"] = new WantDef { Id = "warn", Shell = "warn", Ignore = "word_late", Needs = new[] { FNext, FRaider },
                Ways = new[] { W("carry") }, Obstacles = new[] { W("clock") } },
            ["relief"] = new WantDef { Id = "relief", Shell = "relief", Ignore = "village_goes_hungry", Needs = new[] { FVillage },
                Ways = new[] { W("bring") }, Obstacles = new[] { W("price"), W("clock") } },
            ["grain"] = new WantDef { Id = "grain", Shell = "grain", Ignore = "fed_by_others", Needs = new[] { FTown },
                Ways = new[] { W("bring") }, Obstacles = new[] { W("price"), W("clock") } },
            ["count"] = new WantDef { Id = "count", Shell = "muster", Ignore = "host_moves_on", Needs = new[] { FHost },
                Ways = new[] { W("ride_near") }, Obstacles = new[] { W("host", FHost), W("clock") } },
            ["witness"] = new WantDef { Id = "witness", Shell = "witness", Ignore = "story_stays_muddled", Needs = new[] { FSpot },
                Ways = new[] { W("ask") }, Obstacles = new[] { W("distrust") } },
            ["letter"] = new WantDef { Id = "letter", Shell = "letter", Ignore = "contest_goes_on", Needs = new[] { FRealm },
                Ways = new[] { W("carry"), W("sell", FOther) }, Obstacles = new[] { W("rival", FOther), W("clock") } },
            ["birth"] = new WantDef { Id = "birth", Shell = "birth", Ignore = "story_stays_a_story", Needs = new[] { FStory },
                Ways = new[] { W("swear_true"), W("swear_false", FOther) }, Obstacles = new[] { W("rival", FOther) } },
            ["settle"] = new WantDef { Id = "settle", Shell = "peace", Ignore = "feud_goes_on", Needs = new[] { FLedger },
                Ways = new[] { W("carry_terms"), W("sell_terms", FOther) }, Obstacles = new[] { W("pride") } },
            ["ransom"] = new WantDef { Id = "ransom", Shell = "ransom", Ignore = "held_longer", Needs = new[] { FLedger },
                Ways = new[] { W("carry_ransom") }, Obstacles = new[] { W("price") } },
        };

        /// <summary>The cause kinds the parts know.</summary>
        public static IEnumerable<string> CauseKinds => CauseWants.Keys;

        /// <summary>The wants a cause kind allows (empty for an unknown kind).</summary>
        public static string[] WantsOf(string kind) => kind != null && CauseWants.TryGetValue(kind, out string[] w) ? w : new string[0];

        /// <summary>The shell (arising template) that carries a want; null for an unknown want.</summary>
        public static string ShellOf(string want) => want != null && Wants.TryGetValue(want, out WantDef d) ? d.Shell : null;

        /// <summary>All the plans this cause allows, in the order to try them: the table's with no salt, else by the salt over the cause's id
        /// and the want. Empty when there is no cause, the kind is unknown, or no want has the facts it needs.</summary>
        public static List<QuestPlan> Compose(QuestCause cause, string salt)
        {
            var plans = new List<QuestPlan>();
            if (cause == null || string.IsNullOrEmpty(cause.Kind) || !CauseWants.TryGetValue(cause.Kind, out string[] wants)) return plans;
            var keys = new List<double>();
            foreach (string id in wants)
            {
                if (!Wants.TryGetValue(id, out WantDef w) || !All(cause, w.Needs)) continue;
                var ways = new List<string>();
                foreach (WayDef way in w.Ways) if (cause.Has(way.Needs)) ways.Add(way.Id);
                if (ways.Count == 0) continue;
                var obstacles = new List<string>();
                foreach (WayDef o in w.Obstacles) if (cause.Has(o.Needs)) obstacles.Add(o.Id);
                string obstacle = obstacles.Count == 0 ? "none" : obstacles[WorldSalt.PickAmong(obstacles.Count, salt, cause.Id + "|" + id + "|obstacle")];
                var plan = new QuestPlan { Cause = cause.Kind, CauseId = cause.Id, Want = id, Shell = w.Shell, Obstacle = obstacle, Ignore = w.Ignore, Ways = ways.ToArray() };
                double key = string.IsNullOrEmpty(salt) ? plans.Count : WorldSalt.Unit(salt, cause.Id + "|" + id);
                int at = keys.Count;
                while (at > 0 && keys[at - 1] > key) at--;
                keys.Insert(at, key);
                plans.Insert(at, plan);
            }
            return plans;
        }

        private static bool All(QuestCause c, string[] needs)
        {
            if (needs == null) return true;
            foreach (string n in needs) if (!c.Has(n)) return false;
            return true;
        }

        /// <summary>The table checks the tests run: every cause has a want, every want a shell, an "if nobody comes" and a way that needs nothing
        /// beyond the want's own facts. Returns the problems, empty when sound.</summary>
        public static List<string> Problems()
        {
            var p = new List<string>();
            foreach (KeyValuePair<string, string[]> kv in CauseWants)
            {
                if (kv.Value.Length == 0) p.Add($"cause {kv.Key} has no want");
                foreach (string w in kv.Value) if (!Wants.ContainsKey(w)) p.Add($"cause {kv.Key}: unknown want {w}");
            }
            foreach (WantDef w in Wants.Values)
            {
                if (string.IsNullOrEmpty(w.Shell)) p.Add($"want {w.Id} has no shell");
                if (string.IsNullOrEmpty(w.Ignore)) p.Add($"want {w.Id} has no 'if nobody comes'");
                bool open = false;
                foreach (WayDef way in w.Ways) if (way.Needs == null || Array.IndexOf(w.Needs, way.Needs) >= 0) open = true;
                if (!open) p.Add($"want {w.Id}: no way is open with only its own facts");
            }
            return p;
        }
    }
}
