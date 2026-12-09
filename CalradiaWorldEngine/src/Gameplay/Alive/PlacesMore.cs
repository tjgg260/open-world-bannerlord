using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using CalradiaWorldEngine.Gameplay.Knowledge;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// What the discoverable places give beyond the first cut (ALIVE_WORLD.md 5.3 - 5.4), each behind its own switch:
    /// <list type="bullet">
    /// <item><b>alive_places_lore:</b> ModuleData/cwe_lore_strings.xml, a few lines for each kind of place, read when it is
    /// found (the code's own lines remain the fallback).</item>
    /// <item><b>alive_places_pilgrimage:</b> praying at every shrine of one culture is a pilgrimage: renown and Mercy.</item>
    /// <item><b>alive_places_lookout_facts:</b> from a lookout the lords and armies in sight become sightings the world's
    /// knowledge holds, and the view is a position fix that adds hours to the region.</item>
    /// <item><b>alive_places_cache_scaling:</b> a cache is richer for danger (bandits near) as well as remoteness, and one
    /// in five has a map scrap that pencils a hidden place.</item>
    /// <item><b>alive_places_trails:</b> some ruins begin a trail of three to five places; each find points at the next, and
    /// the last cache holds a weapon of the culture, of the best make.</item>
    /// <item><b>alive_places_ask:</b> "Any old places hereabouts?" asked of anyone: the nearest unfound place, by direction.</item>
    /// </list>
    /// </summary>
    internal static class PlacesMore
    {
        // ---------------------------------------------------------------- lore from the string file

        private static Dictionary<string, List<string>> _lore;

        private static Dictionary<string, List<string>> LoreTable()
        {
            if (_lore != null) return _lore;
            _lore = new Dictionary<string, List<string>>();
            try
            {
                string file = Path.Combine(ModulePaths.Own, "ModuleData", "cwe_lore_strings.xml");
                if (!File.Exists(file)) { Log.Info("places: no cwe_lore_strings.xml"); return _lore; }
                var doc = new XmlDocument();
                doc.Load(file);
                foreach (XmlNode n in doc.SelectNodes("//entry"))
                {
                    string t = n.Attributes?["template"]?.Value;
                    if (string.IsNullOrEmpty(t) || string.IsNullOrWhiteSpace(n.InnerText)) continue;
                    if (!_lore.TryGetValue(t, out var list)) _lore[t] = list = new List<string>();
                    list.Add(n.InnerText.Trim());
                }
                Log.Info($"places: lore strings for {_lore.Count} kinds, {_lore.Values.Sum(l => l.Count)} lines");
            }
            catch (Exception e)
            {
                Log.Info($"places: lore strings: {e.GetType().Name}: {e.Message}");
            }
            return _lore;
        }

        /// <summary>A line from the lore file for the place, or null.</summary>
        public static string LoreFor(Places.Place pl)
        {
            if (!BattleSettings.AlivePlacesLore || !LoreTable().TryGetValue(pl.Template ?? "", out var lines) || lines.Count == 0) return null;
            return lines[Math.Abs(pl.Id.GetHashCode()) % lines.Count];
        }

        // ---------------------------------------------------------------- pilgrimage

        /// <summary>Called after a prayer: all the shrines of a culture prayed at is a pilgrimage.</summary>
        public static void Prayed(Places.Place pl)
        {
            PlacesBehavior pb = PlacesBehavior.Instance;
            if (!BattleSettings.AlivePlacesPilgrimage || pb == null || pl == null) return;
            pb.PrayedAt(pl.Id);
            string culture = pl.Culture;
            var shrines = Places.All.Where(p => p.Class == "shrine" && p.Culture == culture).Select(p => p.Id).ToList();
            if (shrines.Count == 0 || pb.PilgrimageDone(culture) || !shrines.All(pb.HasPrayedAt)) return;
            pb.PilgrimageComplete(culture);
            CultureObject c = MBObjectManager.Instance.GetObject<CultureObject>(culture);
            GainRenownAction.Apply(Hero.MainHero, 5f, false);
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Mercy, 60);
            Hero.MainHero.AddSkillXp(DefaultSkills.Charm, 60f);
            InformationManager.DisplayMessage(new InformationMessage($"You have prayed at every shrine of the {c?.Name.ToString() ?? culture} lands. Pilgrims will know you by it: renown +5.", Colors.Green));
            Log.Info($"places: pilgrimage of {culture} complete ({shrines.Count} shrines)");
        }

        // ---------------------------------------------------------------- lookouts

        /// <summary>The lords and armies in sight from a lookout become sightings the knowledge layer holds.</summary>
        public static void LookFacts(Places.Place pl)
        {
            if (!BattleSettings.AlivePlacesLookoutFacts) return;
            WorldMap.TravelFamiliarityBehavior tf = WorldMap.TravelFamiliarityBehavior.Instance;
            tf?.Familiarize(pl.At, 4f);
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !KnowledgeBehavior.Active) return;
            int n = 0;
            // R-92 line of sight: only the lords really in sight from the top (a tower's height over the sight map).
            bool real = BattleSettings.LineOfSight && Sight.SightLogic.Ready;
            float dayRange = real ? Sight.SightLogic.DayRangeMetres(MobileParty.MainParty) : 0f;
            foreach (MobileParty m in MobileParty.All.Where(x => x.IsActive && x != MobileParty.MainParty && x.LeaderHero != null && x.LeaderHero != Hero.MainHero &&
                                                                 (LivingWorld.MapToScene(x.Position.ToVec2()) - pl.At).Length < 2000f &&
                                                                 (!real || Sight.SightLogic.SeesParty(pl.At.x, pl.At.y, Sight.SightRules.EyeTower, dayRange, x))).Take(6))
            {
                Vec2 at = m.Position.ToVec2();
                Settlement near = Settlement.All.Where(s => s.IsTown || s.IsCastle || s.IsVillage).OrderBy(s => s.Position.DistanceSquared(m.Position)).FirstOrDefault();
                var f = new Fact
                {
                    Kind = FactKind.Sighting, Importance = Importance.Local, Truth = Truth.True, Hero = m.LeaderHero.StringId,
                    Text = $"{m.LeaderHero.Name} was seen on the road near {near?.Name.ToString() ?? "here"}{(m.Army != null ? " with an army" : "")}.",
                    X = at.x, Y = at.y, Settlement = near?.StringId,
                };
                k.Add(f);
                k.PlayerLearn(f, "seen from " + pl.Name);
                n++;
            }
            if (n > 0) Log.Info($"places: {n} sightings from the lookout {pl.Id}");
        }

        // ---------------------------------------------------------------- caches

        /// <summary>Danger near a cache: ordinary bandit bands within 1.5 km, a quarter richer each (up to three).</summary>
        public static float DangerScale(Places.Place pl)
        {
            if (!BattleSettings.AlivePlacesCacheScaling) return 1f;
            int bands = MobileParty.All.Count(m => m.IsActive && m.IsBandit && (LivingWorld.MapToScene(m.Position.ToVec2()) - pl.At).Length < 1500f);
            return 1f + 0.25f * Math.Min(3, bands);
        }

        /// <summary>One cache in five has a scrap of a map: a hidden place within 4 km is pencilled.</summary>
        public static string MapScrap(Places.Place pl, Random rnd)
        {
            PlacesBehavior pb = PlacesBehavior.Instance;
            if (!BattleSettings.AlivePlacesCacheScaling || pb == null || rnd.Next(5) != 0) return "";
            Places.Place hidden = Places.All.Where(o => o != pl && !pb.IsFound(o.Id) && !pb.IsHeard(o.Id) && (o.At - pl.At).Length < 4000f).OrderBy(o => (o.At - pl.At).LengthSquared).FirstOrDefault();
            if (hidden == null) return "";
            pb.SetHeard(hidden.Id);
            return $" And a scrap of a map: the {hidden.Name} is pencilled on yours.";
        }

        // ---------------------------------------------------------------- trails

        /// <summary>A found ruin may begin a trail; a place on a trail points at the next.</summary>
        public static void OnFound(Places.Place pl)
        {
            PlacesBehavior pb = PlacesBehavior.Instance;
            if (!BattleSettings.AlivePlacesTrails || pb == null) return;
            PlacesBehavior.Trail t = pb.TrailWith(pl.Id);
            if (t == null && pl.Class == "ruin" && Math.Abs(pl.Id.GetHashCode()) % 3 == 0 && pb.OpenTrails() < 3) t = Begin(pb, pl);
            if (t == null) return;
            int at = t.Ids.IndexOf(pl.Id);
            if (at < 0 || at >= t.Ids.Count - 1) return;
            Places.Place next = Places.All.FirstOrDefault(p => p.Id == t.Ids[at + 1]);
            if (next == null) return;
            pb.SetHeard(next.Id);
            Vec2 d = next.At - pl.At;
            string dir = Direction(d);
            InformationManager.DisplayMessage(new InformationMessage($"Scratched on a stone here: a mark, and beneath it an arrow pointing {dir}, a day's walk or less. {next.Name} is pencilled on your map.", Colors.Yellow));
            Log.Info($"places: trail {t.Name}: {pl.Id} points at {next.Id} ({dir})");
        }

        private static string Direction(Vec2 d)
        {
            string[] eight = { "east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east" };
            double a = Math.Atan2(d.y, d.x);
            int i = ((int)Math.Round(a / (Math.PI / 4)) + 8) % 8;
            return eight[i];
        }

        private static PlacesBehavior.Trail Begin(PlacesBehavior pb, Places.Place first)
        {
            var chain = new List<Places.Place> { first };
            var rnd = new Random(first.Id.GetHashCode());
            int want = 3 + rnd.Next(3);
            while (chain.Count < want)
            {
                Places.Place last = chain[chain.Count - 1];
                Places.Place next = Places.All.Where(p => p.Class != "lookout" && !chain.Contains(p) && !pb.IsFound(p.Id) && (p.At - last.At).Length < 3500f && (p.At - last.At).Length > 250f)
                    .OrderBy(p => (p.At - last.At).LengthSquared).FirstOrDefault();
                if (next == null) break;
                chain.Add(next);
            }
            if (chain.Count < 3) return null;
            Places.Place end = chain[chain.Count - 1];
            CultureObject c = MBObjectManager.Instance.GetObject<CultureObject>(first.Culture);
            ItemObject weapon = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.Culture == c && i.IsCraftedWeapon && (int)i.Tier >= 5 && !i.NotMerchandise).OrderBy(i => (i.StringId.GetHashCode() ^ first.Id.GetHashCode()) & 0xFFFF).FirstOrDefault();
            string[] names = { "King Aldric", "the Grey Mother", "Old Harrow", "the Pale Sultan", "Brother Anselm", "Khan Temur the Lame" };
            var t = new PlacesBehavior.Trail { Ids = chain.Select(p => p.Id).ToList(), Weapon = weapon?.StringId ?? "", Name = names[rnd.Next(names.Length)] };
            pb.AddTrail(t);
            Log.Info($"places: a trail of {chain.Count} places begins at {first.Id}, ending at {end.Id} (a weapon of {t.Name}: {weapon?.Name})");
            InformationManager.DisplayMessage(new InformationMessage($"Carved low on the wall: a mark you half remember from a story about {t.Name}. It seems to begin something.", Colors.Yellow));
            return t;
        }

        /// <summary>A search at the last place of a trail turns up the trail's weapon (instead of coins).</summary>
        public static string TrailEnd(Places.Place pl)
        {
            PlacesBehavior pb = PlacesBehavior.Instance;
            if (!BattleSettings.AlivePlacesTrails || pb == null) return null;
            PlacesBehavior.Trail t = pb.TrailWith(pl.Id);
            if (t == null || t.Done || t.Ids[t.Ids.Count - 1] != pl.Id) return null;
            if (!t.Ids.Take(t.Ids.Count - 1).All(pb.IsFound)) return null;   // the trail walked in order
            t.Done = true;
            ItemObject w = string.IsNullOrEmpty(t.Weapon) ? null : MBObjectManager.Instance.GetObject<ItemObject>(t.Weapon);
            if (w != null) MobileParty.MainParty.ItemRoster.AddToCounts(w, 1);
            GainRenownAction.Apply(Hero.MainHero, 3f, false);
            string text = $"Under the last stone, wrapped in rotten oilcloth: {w?.Name.ToString() ?? "a fine weapon"}, said to have been {t.Name}'s own. The trail ends here.";
            InformationManager.DisplayMessage(new InformationMessage(text, Colors.Green));
            Log.Info("places: " + text);
            return text;
        }

        // ---------------------------------------------------------------- asking

        /// <summary>"Any old places hereabouts?" The nearest place the player has not found, by direction.</summary>
        public static string Ask(Vec2 here)
        {
            PlacesBehavior pb = PlacesBehavior.Instance;
            if (pb == null || !BattleSettings.AlivePlacesAsk) return "Nothing I'd care to point to.";
            Places.Place p = Places.All.Where(o => !pb.IsFound(o.Id) && (o.At - here).Length < 8000f).OrderBy(o => (o.At - here).LengthSquared).FirstOrDefault();
            if (p == null) return "You've seen what there is to see round here, I'd say.";
            pb.SetHeard(p.Id);
            float km = (p.At - here).Length / 1000f;
            return $"They say there is an old {p.Template.Replace('_', ' ')} about {km:F0} km {Direction(p.At - here)} of here. I'd mark it on your map for you, if you've a map to mark.";
        }
    }
}
