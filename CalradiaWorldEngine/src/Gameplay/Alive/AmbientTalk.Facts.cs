using System;
using System.Collections.Generic;
using System.IO;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    // Ambient talk's news by name (R-94, AMBIENT_TALK.md section 4b; the user, 11-14: "Ok extend voice to place names and news"): what
    // the town has heard (the knowledge layer's facts it holds) becomes TalkFacts whose places and kingdoms fill the frames' slots,
    // with the names table read once. Every 10 s with the tags; never per frame.
    public partial class AmbientTalk
    {
        /// <summary>Every name the frames can say (ModuleData/AmbientTalk/names.tsv).</summary>
        public static TalkNames Names { get; private set; }
        private readonly List<TalkFact> _facts = new List<TalkFact>(16);
        public IList<TalkFact> Facts => _facts;
        public const int MaxFacts = 12;

        private static void LoadNames()
        {
            try
            {
                string path = Path.Combine(ModulePaths.Own, "ModuleData", "AmbientTalk", "names.tsv");
                if (!File.Exists(path)) { Log.Info($"ambient talk: no names table at {path}: frames stay unsaid"); return; }
                Names = TalkNames.Parse(File.ReadAllText(path));
                foreach (string p in Names.Problems) Log.Info("ambient talk: names: " + p);
                Log.Info($"ambient talk: {Names.ById.Count} names");
            }
            catch (Exception e) { Log.Info($"ambient talk: reading the names threw {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>A faction id (a kingdom, or a clan: its kingdom) as a kingdom id the names table holds, or null.</summary>
        private static string KingdomOf(string factionId)
        {
            if (factionId == null) return null;
            foreach (Kingdom k in Kingdom.All) if (k.StringId == factionId) return k.StringId;
            foreach (Clan c in Clan.All) if (c.StringId == factionId) return c.Kingdom?.StringId;
            return null;
        }

        private static string KingdomOf(IFaction f) => f is Kingdom k ? k.StringId : (f as Clan)?.Kingdom?.StringId;

        /// <summary>What the town has heard, newest and gravest first, as frame facts; and hunger in the towns round about.</summary>
        private void RefreshFacts(Settlement s)
        {
            _facts.Clear();
            var kb = Knowledge.KnowledgeBehavior.Instance;
            string realm = KingdomOf(s.MapFaction);
            double nowH = CampaignTime.Now.ToHours;
            if (kb != null)
            {
                foreach (Knowledge.Fact f in kb.HeldBy(s))
                {
                    double age = f.AgeHours(nowH);
                    if (age > 24 * 30) continue;   // a month on, it is no longer news
                    TalkFact t = Frame(f, realm, age, s);
                    if (t != null) _facts.Add(t);
                }
            }
            // Hunger elsewhere: a town within a day's ride whose stores are nearly gone (the town's own famine is its "famine" tag).
            foreach (Town other in Town.AllTowns)
            {
                Settlement o = other.Settlement;
                if (o == s || o.Position.ToVec2().Distance(s.Position.ToVec2()) > 120f) continue;
                float change = other.FoodChange;
                if (other.FoodStocks <= 0f || (change < 0f && other.FoodStocks / -change < 5f))
                    _facts.Add(new TalkFact { Kind = "famine", Place = o.StringId, HoursAgo = 24, Ours = KingdomOf(o.MapFaction) == realm });
            }
            _facts.Sort((a, b) => Weight(b).CompareTo(Weight(a)) != 0 ? Weight(b).CompareTo(Weight(a)) : a.HoursAgo.CompareTo(b.HoursAgo));
            if (_facts.Count > MaxFacts) _facts.RemoveRange(MaxFacts, _facts.Count - MaxFacts);
        }

        private static int Weight(TalkFact f) =>
            (AmbientTalkRules.NewsWeights.TryGetValue("fact_" + f.Kind, out int w) ? w : 1) * (f.Ours ? 2 : 1) - (f.HoursAgo > 168 ? 1 : 0);

        /// <summary>One knowledge fact as a frame fact, or null for a kind frames do not speak of. The sides come from the world as it is
        /// now (the place's owner), not from the log's field order.</summary>
        /// <summary>A lord as KnownLords sees them from this town: clan, realm, ruler or not, clan tier, the nearest fief of the clan.</summary>
        private static TalkLordView ViewOf(Hero h, Settlement town)
        {
            float nearest = float.MaxValue;
            if (h.Clan != null)
                foreach (Settlement fief in h.Clan.Settlements)
                {
                    if (!fief.IsTown && !fief.IsCastle) continue;
                    float d = fief.Position.ToVec2().Distance(town.Position.ToVec2());
                    if (d < nearest) nearest = d;
                }
            return new TalkLordView
            {
                Clan = h.Clan?.StringId, Kingdom = KingdomOf(h.MapFaction), Ruler = h.Clan?.Kingdom != null && h.Clan.Kingdom.Leader == h,
                ClanTier = h.Clan?.Tier ?? 0, NearestFief = nearest,
            };
        }

        internal static TalkFact Frame(Knowledge.Fact f, string realm, double age, Settlement town)
        {
            Settlement place = f.Settlement != null ? Settlement.Find(f.Settlement) : null;
            string owner = place != null ? KingdomOf(place.MapFaction) : null;
            var kingdoms = new List<string>(2);
            foreach (string id in f.Factions) { string k = KingdomOf(id); if (k != null && !kingdoms.Contains(k)) kingdoms.Add(k); }
            string Other(string except) { foreach (string k in kingdoms) if (k != except) return k; return null; }
            var t = new TalkFact { HoursAgo = age, Place = place?.StringId };
            switch (f.Kind)
            {
                case Knowledge.FactKind.War:
                case Knowledge.FactKind.Peace:
                    if (kingdoms.Count < 2) return null;
                    t.Kind = f.Kind == Knowledge.FactKind.War ? "war" : "peace";
                    t.Ours = kingdoms.Contains(realm);
                    t.Kingdom = t.Ours ? Other(realm) : kingdoms[0];
                    t.Kingdom2 = t.Ours ? realm : kingdoms[1];
                    t.Place = null;
                    return t;
                case Knowledge.FactKind.Siege:
                    if (place == null || place.IsVillage) return null;
                    t.Kind = "siege";
                    t.Kingdom = Other(owner);   // the besiegers: a side that is not the owner's
                    t.Ours = owner == realm;
                    return t;
                case Knowledge.FactKind.SettlementTaken:
                    if (place == null || place.IsVillage) return null;
                    t.Kind = "taken";
                    t.Kingdom = owner;          // the new owner
                    t.Kingdom2 = Other(owner);  // the old
                    t.Ours = owner == realm || t.Kingdom2 == realm;
                    return t;
                case Knowledge.FactKind.Battle:
                    t.Kind = "battle";
                    t.Kingdom = kingdoms.Count > 0 ? kingdoms[0] : null;
                    t.Kingdom2 = kingdoms.Count > 1 ? kingdoms[1] : null;
                    t.Ours = kingdoms.Contains(realm);
                    return t;
                case Knowledge.FactKind.Raid:
                    if (place == null || !place.IsVillage) return null;
                    t.Kind = "raid";
                    t.Kingdom = Other(owner);   // the raiders' realm, if any is named
                    t.Ours = owner == realm;
                    return t;
                case Knowledge.FactKind.Death:
                case Knowledge.FactKind.Marriage:
                {
                    Hero h = f.Hero != null ? Hero.Find(f.Hero) : null;
                    if (h == null || h.IsHumanPlayerCharacter || (!h.IsLord && !h.IsNotable)) return null;   // lords' and notables' news
                    t.Kind = f.Kind == Knowledge.FactKind.Death ? "death" : "marriage";
                    t.Kingdom = KingdomOf(h.MapFaction) ?? (kingdoms.Count > 0 ? kingdoms[0] : null);
                    t.Ours = t.Kingdom == realm;
                    t.Place = null;
                    // The user's decision 12 (11-14): the name only where this town would know it; anyone else is "a lord of {kingdom}".
                    if (h.IsLord && town != null)
                    {
                        t.Hero = h.StringId;
                        t.Lady = h.IsFemale;
                        t.OurLord = h.Clan != null && h.Clan == town.OwnerClan;
                        t.HeroKnown = KnownLords.WouldKnow(ViewOf(h, town), new TalkTownView { OwnerClan = town.OwnerClan?.StringId, Kingdom = realm });
                    }
                    return t;
                }
                case Knowledge.FactKind.Deed:
                    if (!f.AboutPlayer && !f.ByPlayer) return null;
                    t.Kind = "deed";
                    t.Ours = owner == realm;
                    return t;
                default:
                    return null;
            }
        }
    }
}
