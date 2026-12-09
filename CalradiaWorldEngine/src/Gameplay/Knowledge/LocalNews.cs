using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// The place's own life now, for "What news?" when the store has nothing new (news_feed; LocalNewsRules decides; tools/design/NEWS_ASK.md
    /// "Fed"). Read from the game when asked, never per frame: the notables of the place (and its town or villages) with an open issue, the
    /// bandit parties within a few hours' walk, the town's food, the village's crop. What is told becomes a fact of the place (it travels from
    /// there as news does) and the player's, with its source.
    /// </summary>
    public static class LocalNews
    {
        /// <summary>Map units: a band within this of the place has been seen from it.</summary>
        public const float BanditRange = 12f;

        public static int Told { get; private set; }

        /// <summary>What the speaker tells of their place, or null (nothing true left to tell).</summary>
        public static string Tell(Speaker s)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            Settlement place = s.Where ?? Nearest(s.Party?.Position.ToVec2() ?? MobileParty.MainParty.Position.ToVec2());
            if (k == null || place == null) return null;
            var items = new List<LocalNewsRules.Item>();
            Gather(place, items);
            var told = new HashSet<string>(k.HeldBy(place).Where(f => f.Settlement == place.StringId).Select(f => f.Text));
            int i = LocalNewsRules.Choose(items, told);
            Log.Info($"news feed: {place.Name}: {items.Count} things of its own ({string.Join("; ", items.Select(x => x.Kind.ToString()))}), {(i < 0 ? "all told" : "telling " + items[i].Kind)}");
            if (i < 0) return null;
            LocalNewsRules.Item it = items[i];
            Vec2 at = place.Position.ToVec2();
            var f = new Fact
            {
                Kind = it.Kind == LocalNewsRules.LocalKind.Bandits ? FactKind.Bandits : it.Kind == LocalNewsRules.LocalKind.Bread ? FactKind.Price : FactKind.Rumour,
                Importance = Importance.Local, Truth = Truth.True, Text = it.Text, Settlement = place.StringId, X = at.x, Y = at.y,
            };
            f = k.Add(f) ?? f;
            k.PlayerLearn(f, s.Source + " said");
            Told++;
            return it.Text;
        }

        private static Settlement Nearest(Vec2 at) =>
            Settlement.All.Where(x => x.IsTown || x.IsCastle || x.IsVillage).OrderBy(x => (x.Position.ToVec2() - at).LengthSquared).FirstOrDefault();

        private static void Gather(Settlement place, List<LocalNewsRules.Item> items)
        {
            // Places whose notables are local: the place, its town (a village's), or its villages (a town's).
            var near = new List<Settlement> { place };
            if (place.IsVillage && place.Village?.Bound != null) near.Add(place.Village.Bound);
            if (place.IsTown && place.Town?.Villages != null) foreach (Village v in place.Town.Villages) near.Add(v.Settlement);
            foreach (Settlement p in near)
                foreach (Hero h in p.Notables)
                {
                    var issue = h?.Issue;
                    if (issue == null || !issue.IsOngoingWithoutQuest || issue.Title == null) continue;
                    items.Add(new LocalNewsRules.Item { Kind = LocalNewsRules.LocalKind.Job, Text = LocalNewsRules.JobText(h.Name.ToString(), h.IsFemale, p.Name.ToString(), issue.Title.ToString()) });
                }
            Vec2 at = place.Position.ToVec2();
            MobileParty band = MobileParty.AllBanditParties.Where(b => b.IsActive && (b.Position.ToVec2() - at).Length < BanditRange)
                .OrderBy(b => (b.Position.ToVec2() - at).LengthSquared).FirstOrDefault();
            if (band != null)
            {
                Settlement toward = Settlement.All.Where(x => x.IsTown && x != place).OrderBy(x => (x.Position.ToVec2() - band.Position.ToVec2()).LengthSquared).FirstOrDefault();
                items.Add(new LocalNewsRules.Item { Kind = LocalNewsRules.LocalKind.Bandits, Text = LocalNewsRules.BanditsText(band.Name.ToString(), place.Name.ToString(), toward?.Name.ToString()) });
            }
            Town town = place.IsTown ? place.Town : place.IsVillage ? place.Village?.Bound?.Town : null;
            if (town != null && LocalNewsRules.BreadShort(town.FoodStocks, town.FoodStocksUpperLimit(), town.FoodChange))
                items.Add(new LocalNewsRules.Item { Kind = LocalNewsRules.LocalKind.Bread, Text = LocalNewsRules.BreadText(town.Name.ToString()) });
            Village village = place.IsVillage ? place.Village : place.IsTown ? place.Town?.Villages?.FirstOrDefault() : null;
            string crop = village?.VillageType?.PrimaryProduction?.Name?.ToString();
            if (village != null && !string.IsNullOrEmpty(crop) && village.VillageState == Village.VillageStates.Normal)
                items.Add(new LocalNewsRules.Item { Kind = LocalNewsRules.LocalKind.Harvest, Text = LocalNewsRules.HarvestText(village.Name.ToString(), crop, village.Bound?.Name.ToString()) });
        }
    }
}
