using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Companions;
using CalradiaWorldEngine.Gameplay.Knowledge;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// What a roadside scene leaves behind (ALIVE_WORLD.md 1.4): the choice as news about the player, carried on by the
    /// people who saw it (alive_roadside_facts), the wounded man's battle told first-hand, and the companions' remark
    /// afterwards (alive_roadside_banter). Called from <see cref="Happenings.Resolve"/> and the wounded man's greeting.
    /// </summary>
    internal static class RoadsideExtras
    {
        /// <summary>The choices that are no deed at all (nothing was done, so nothing is told).</summary>
        private static readonly HashSet<string> Silent = new HashSet<string> { "went on", "rode on", "left him", "news" };

        public static int Facts { get; private set; }
        public static string LastFact { get; private set; } = "";

        public static void Resolved(Happenings.Live l, string choice)
        {
            try
            {
                if (BattleSettings.AliveRoadsideFacts) Deed(l, choice);
                if (BattleSettings.AliveRoadsideBanter) Remark(choice);
            }
            catch (Exception e)
            {
                Log.Info($"happenings: aftermath of {choice}: {e.GetType().Name}: {e.Message}");
            }
        }

        // ---------------------------------------------------------------- facts

        private static string Phrase(Happenings.Live l, string choice)
        {
            if (choice.StartsWith("volunteers")) return "took on volunteers from the road";
            if (choice.StartsWith("looted")) return "stripped a wounded soldier of his gear";
            switch (choice)
            {
                case "alms": return "gave alms to pilgrims";
                case "prayed": return "prayed with pilgrims on the road";
                case "fed": return "fed refugees from a burned village";
                case "turned away": return "turned refugees away";
                case "helped mend it": return "stopped to mend a carter's wheel";
                case "bought": return "bought a carter's load";
                case "robbed": return "robbed a carter on the road";
                case "water": return "gave a wounded soldier water";
                case "tended: he lives and joins": return "dressed a wounded soldier's wounds, and he went with them";
                case "tended: he died": return "tried to save a dying soldier";
            }
            return null;
        }

        /// <summary>Who is told: a stranger, unless the player's name is known (renown).</summary>
        internal static string Who() =>
            Hero.MainHero.Clan != null && Hero.MainHero.Clan.Renown >= 250f ? Hero.MainHero.Name.ToString() : "a stranger in a traveller's cloak";

        private static void Deed(Happenings.Live l, string choice)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !KnowledgeBehavior.Active || Silent.Contains(choice)) return;
            string what = Phrase(l, choice);
            if (what == null) return;
            Vec2 map = LivingWorld.SceneToMap(l.At);
            Settlement goal = l.Goal ?? l.Village?.Bound ?? l.Near;
            string where = l.Near != null ? $" on the road near {l.Near.Name}" : " on the road";
            var f = new Fact
            {
                Kind = FactKind.Deed, Importance = Importance.Local, Truth = Truth.True,
                Text = $"{Who()} {what}{where}.",
                X = map.x, Y = map.y, Settlement = l.Near?.StringId,
                Hero = null,
            };
            k.Add(f);
            // Held by the people who saw it, who carry it to where they were going.
            if (goal != null) f.Settlements[goal.StringId] = f.When;
            Facts++;
            LastFact = f.Text;
            Log.Info($"happenings: fact {f.Id}: {f.Text} (held also by {goal?.Name})");
        }

        /// <summary>A deed told with its own words (the scenes added to the director: a child brought home, refugees
        /// escorted, a funeral attended). Held by the village or town concerned.</summary>
        public static void LongDeed(Happenings.Live l, string what)
        {
            if (!BattleSettings.AliveRoadsideFacts) return;
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !KnowledgeBehavior.Active) return;
            Vec2 map = LivingWorld.SceneToMap(l.At);
            Settlement where = l.Home ?? l.Goal ?? l.Near;
            var f = new Fact
            {
                Kind = FactKind.Deed, Importance = Importance.Local, Truth = Truth.True,
                Text = $"{Who()} {what}.", X = map.x, Y = map.y, Settlement = where?.StringId,
            };
            k.Add(f);
            if (where != null) f.Settlements[where.StringId] = f.When;
            Facts++;
            LastFact = f.Text;
            Log.Info($"happenings: fact {f.Id}: {f.Text}");
        }

        /// <summary>A duel's result, which the region repeats.</summary>
        public static void DuelFact(Happenings.Live l, Hero won, Hero lost)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !KnowledgeBehavior.Active || won == null || lost == null) return;
            Vec2 map = LivingWorld.SceneToMap(l.At);
            var f = new Fact
            {
                Kind = FactKind.Deed, Importance = Importance.Regional, Truth = Truth.True,
                Text = $"{won.Name} bested {lost.Name} in a duel on the road near {l.Near?.Name.ToString() ?? "there"}.",
                X = map.x, Y = map.y, Settlement = l.Near?.StringId, Hero = won.StringId,
            };
            k.Add(f);
            Facts++;
            LastFact = f.Text;
            Log.Info($"happenings: fact {f.Id}: {f.Text}");
        }

        /// <summary>The wounded soldier tells you who won and who fell, first-hand (once a scene).</summary>
        public static void WoundedTells(Happenings.Live l)
        {
            if (l == null || l.Told || l.Battle == null || !BattleSettings.AliveRoadsideFacts) return;
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !KnowledgeBehavior.Active) return;
            l.Told = true;
            Vec2 map = LivingWorld.SceneToMap(new Vec2(l.Battle.X, l.Battle.Y));
            var f = new Fact
            {
                Kind = FactKind.Battle, Importance = Importance.Regional, Truth = Truth.True,
                Text = $"{l.Battle.Winner} broke {l.Battle.Loser} in a fight on the road near {l.Near?.Name.ToString() ?? "here"}.",
                X = map.x, Y = map.y, Settlement = l.Near?.StringId,
                When = l.Battle.Hour,
            };
            k.Add(f);
            k.PlayerLearn(f, "a wounded soldier");
            Log.Info($"happenings: the wounded man told the battle (fact {f.Id}): {f.Text}");
        }

        // ---------------------------------------------------------------- banter

        private static void Remark(string choice)
        {
            BanterTrigger? t = null;
            if (choice == "robbed" || choice.StartsWith("looted") || choice == "finished him") t = BanterTrigger.RoadCruel;
            else if (choice == "bought") t = BanterTrigger.RoadCheap;
            else if (choice == "alms" || choice == "prayed" || choice == "fed" || choice == "helped mend it" || choice == "water" || choice.StartsWith("tended") || choice.StartsWith("volunteers") ||
                     choice == "took the child home" || choice == "stood aside" || choice == "condolence" || choice == "stopped the duel" || choice.StartsWith("escorted") || choice.StartsWith("walked with") || choice.StartsWith("handed over")) t = BanterTrigger.RoadKind;
            if (t == null) return;
            Banter b = Banter.Instance;
            if (b == null) return;
            b.QueueExternal(t.Value, 8f);
            Log.Info($"happenings: companions will remark ({t}) after '{choice}'");
        }
    }
}
