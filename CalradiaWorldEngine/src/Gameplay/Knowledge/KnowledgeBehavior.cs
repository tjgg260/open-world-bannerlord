using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// Who knows what (tools/design/WISHLIST_SOCIETY_WAR.md section 0): one store of facts, each with the settlements,
    /// parties and the player that hold it and since when. News moves only physically:
    /// <list type="bullet">
    /// <item><b>Witnessing:</b> a new fact is held at once by its own settlement, by settlements within
    /// <see cref="WitnessSettlementRange"/> map units, and by parties within their own spotting range (the native
    /// MapVisibilityModel). Realm-wide facts also start with the factions' rulers (a proclamation).</item>
    /// <item><b>Carrying:</b> a party entering a settlement (CampaignEvents.SettlementEntered) leaves what it knows
    /// there and takes what the settlement knows: caravans, villagers, lords and bandits carry news at their real pace
    /// along their real routes.</item>
    /// <item><b>Diffusion:</b> once a day, a fact held in a town or castle leaks to its nearest towns and castles at
    /// caravan pace (<see cref="DiffusionUnitsPerDay"/> map units a day), and between villages and their town.</item>
    /// <item><b>Sightings:</b> a lord entering a settlement is seen there (a sighting fact held by that settlement),
    /// and the player sees the lords' parties near them.</item>
    /// </list>
    /// Facts expire by importance and kind; the player's own journal keeps theirs longer. The store is on while any
    /// of its features is (news_physical, messengers, dialogue_ask) and is saved with the campaign (JSON in chunks, as
    /// TravelFamiliarityBehavior). Nothing here changes native data: the log, the encyclopedia and AI are untouched.
    /// </summary>
    public class KnowledgeBehavior : CampaignBehaviorBase
    {
        public static float WitnessSettlementRange = 25f, PlayerWitnessRange = 25f, DiffusionUnitsPerDay = 110f, NeighbourRange = 160f, RegionalReach = 600f;
        public static int MaxFacts = 800;
        /// <summary>The journal (what the player knows) is kept to this many facts; the rest of the store to <see cref="MaxFacts"/>.</summary>
        public static int MaxJournal = 400;
        /// <summary>Parties carrying one fact at most (a fact held by every party on the map costs a save and a daily tick millions of entries).</summary>
        public static int MaxCarriers = 48;
        private double _maxTravel;

        public static KnowledgeBehavior Instance { get; private set; }
        public static bool Active => BattleSettings.NewsPhysical || BattleSettings.Messengers || BattleSettings.DialogueAsk;

        /// <summary>A fact was added (PlayerNews delivers what the player witnessed; Couriers send the realm's news).</summary>
        public static event Action<Fact> FactAdded;
        /// <summary>The main party entered a settlement (PlayerNews tells the player what is said there).</summary>
        public static event Action<Settlement> PlayerEnteredSettlement;

        private sealed class Data
        {
            public int NextId = 1;
            public List<Fact> Facts = new List<Fact>();
            public List<Couriers.Errand> Errands = new List<Couriers.Errand>();
            public Dictionary<string, double> AskTimes = new Dictionary<string, double>();   // "warn:<village>", "rumour:<place>", "thanked:<hero>"
            public HashSet<string> AskShared = new HashSet<string>();                        // "<fact id>/<hero id>"
            // R-158 1b (compat_aii_person_memory): what our people remember of the player, by stable person id (AiiRules).
            public Dictionary<string, Compat.AiiRules.PersonEntry> People = new Dictionary<string, Compat.AiiRules.PersonEntry>();
            public Dictionary<string, double> Goodwill = new Dictionary<string, double>();   // R-160: hero id -> when a goodwill letter last counted
        }

        /// <summary>R-158 1b: what our (non-hero) people remember of the player, by stable person id. Saved.</summary>
        public Dictionary<string, Compat.AiiRules.PersonEntry> People => D.People ?? (D.People = new Dictionary<string, Compat.AiiRules.PersonEntry>());

        private Data D = new Data();
        private Dictionary<string, List<Settlement>> _neighbours;
        private Dictionary<string, IList<string>> _neighbourIds;   // (the same graph by id, for DiffusionRules)
        private Dictionary<string, Vec2> _placeAt;
        private HashSet<string> _villages;

        public IReadOnlyList<Fact> Facts => D.Facts;
        internal List<Couriers.Errand> Errands => D.Errands ?? (D.Errands = new List<Couriers.Errand>());
        internal Dictionary<string, double> AskTimes => D.AskTimes ?? (D.AskTimes = new Dictionary<string, double>());
        internal Dictionary<string, double> Goodwill => D.Goodwill ?? (D.Goodwill = new Dictionary<string, double>());
        internal HashSet<string> AskShared => D.AskShared ?? (D.AskShared = new HashSet<string>());
        public int Added { get; private set; }
        public int Carried { get; private set; }
        public int Diffused { get; private set; }
        public static int RaidsRecorded, RaidsUpdated;

        public KnowledgeBehavior()
        {
            Instance = this;
            Couriers.ResetSession();   // (offers the riders of an earlier campaign carried are gone with it)
        }

        internal static void Reset() => Instance = null;

        public override void RegisterEvents()
        {
            QuickNews.Hook();   // native's quick notices into the journal (quickinfo_news; none is swallowed)
            CampaignEvents.SettlementEntered.AddNonSerializedListener(this, OnSettlementEntered);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, LetterDialogue.AddDialogs);   // R-160 living_letters: a companion carries the letter
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AskDialogue.AddDialogs);   // "I have some questions..." (dialogue_ask)
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, NewsTell.AddDialogs);      // "What news?", said aloud (news_ask)
            CampaignEvents.TickEvent.AddNonSerializedListener(this, dt => { if (Active) Couriers.Tick(this, dt); });
            CampaignEvents.ArmyCreated.AddNonSerializedListener(this, a => { if (Active) Couriers.OnArmyCreated(this, a); });   // enemy orders on the road (courier_intercept)
            CampaignEvents.MobilePartyDestroyed.AddNonSerializedListener(this, (p, by) => { if (Active) Couriers.OnPartyDestroyed(this, p, by); });
            CampaignEvents.VillageStateChanged.AddNonSerializedListener(this, OnVillageStateChanged);   // a raid is news (news_raids)
            // Native withdraws a ransom or marriage offer on its own (2 days, a captive moved, a war): a rider still carrying it
            // brings a letter that native's popup cannot answer (null heroes), so his letter is void.
            CampaignEvents.OnRansomOfferCancelledEvent.AddNonSerializedListener(this,
                h => Couriers.Withdraw(d => d is TaleWorlds.CampaignSystem.MapNotificationTypes.RansomOfferMapNotification r && r.CaptiveHero == h));
            CampaignEvents.OnMarriageOfferCanceledEvent.AddNonSerializedListener(this,
                (s, m) => Couriers.Withdraw(d => d is TaleWorlds.CampaignSystem.MapNotificationTypes.MarriageOfferMapNotification o && o.Suitor == s && o.Maiden == m));
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, Companions.DeedsSpoken.AddDialogs);   // R-150 the keeper speaks of your deeds (deeds_spoken)
        }

        private static double Now => CampaignTime.Now.ToHours;

        // ---------------------------------------------------------------- adding

        /// <summary>A new fact: held where it happened and by whoever was in sight of it.</summary>
        public Fact Add(Fact f)
        {
            if (f == null) return null;
            f.Id = D.NextId++;
            double now = Now;
            if (f.When <= 0) f.When = now;
            Vec2 at = new Vec2(f.X, f.Y);
            if (f.Settlement != null) f.Settlements[f.Settlement] = f.When;
            // R-92 line of sight: beyond earshot, a witness must have a clear line to the event's dust or smoke.
            bool sight = BattleSettings.LineOfSight && Sight.SightLogic.Ready;
            foreach (Settlement s in Settlement.All)
            {
                if ((s.IsTown || s.IsCastle || s.IsVillage) && (s.Position.ToVec2() - at).Length < WitnessSettlementRange &&
                    (!sight || s.StringId == f.Settlement || Sight.SightLogic.SettlementSees(s, at))) f.Settlements[s.StringId] = f.When;
            }
            float maxSee = Math.Max(6f, Campaign.Current.Models.MapVisibilityModel.MaximumSeeingRange());
            foreach (MobileParty p in MobileParty.All)
            {
                if (!p.IsActive || p == MobileParty.MainParty || p.Party == null) continue;
                float d = (p.Position.ToVec2() - at).Length;
                if (!(d < maxSee)) continue;   // (the spotting model costs a lookup a party: only for those within its widest reach)
                if (d < 6f || d < SafeSeeing(p) && (!sight || Sight.SightLogic.WitnessSees(p, at))) f.Parties[p.StringId] = f.When;
            }
            if (f.Importance == Importance.Realm)
            {
                // A proclamation: the rulers of the factions concerned know at once, wherever they are.
                foreach (string id in f.Factions)
                {
                    IFaction fa = (IFaction)Kingdom.All.FirstOrDefault(k => k.StringId == id) ?? Clan.All.FirstOrDefault(c => c.StringId == id);
                    Hero ruler = fa?.Leader;
                    if (ruler?.PartyBelongedTo != null) f.Parties[ruler.PartyBelongedTo.StringId] = f.When;
                    if (ruler?.CurrentSettlement != null) f.Settlements[ruler.CurrentSettlement.StringId] = f.When;
                }
            }
            D.Facts.Add(f);
            Added++;
            Trim();
            try { FactAdded?.Invoke(f); }
            catch (Exception e) { Log.Info($"knowledge: a listener failed on fact {f.Id}: {e.GetType().Name}: {e.Message}"); }
            return f;
        }

        /// <summary>news_raids (vc16 news_travels): a village being raided, or looted, is a fact held where it happened. Native logs it
        /// as a VillageStateChangedLogEntry, which is no chat notification, so the log path never saw a raid. A raid begun and its
        /// looting are one fact (the text follows the raid's end).</summary>
        private void OnVillageStateChanged(Village village, Village.VillageStates was, Village.VillageStates state, MobileParty raider)
        {
            try
            {
                RaidNewsRules.Step step = RaidNewsRules.Of(state == Village.VillageStates.BeingRaided, state == Village.VillageStates.Looted, raider != null,
                    Active && BattleSettings.NewsRaids);
                Settlement s = village?.Settlement;
                if (step == RaidNewsRules.Step.None || s == null) return;
                string by = raider.LeaderHero?.Name?.ToString() ?? raider.Name?.ToString();
                string text = RaidNewsRules.Text(s.Name?.ToString() ?? s.StringId, by, step);
                double now = Now;
                List<Fact> facts = D.Facts;
                for (int i = facts.Count - 1; i >= 0 && i >= facts.Count - 200; i--)
                {
                    Fact o = facts[i];
                    if (!RaidNewsRules.SameRaid(o.LogId, o.Kind == FactKind.Raid, o.Settlement, s.StringId, o.When, now)) continue;
                    o.Text = text;
                    RaidsUpdated++;
                    return;
                }
                Vec2 at = s.Position.ToVec2();
                var f = new Fact
                {
                    Kind = FactKind.Raid, Importance = Importance.Regional, LogId = RaidNewsRules.FromVillageEvent, Text = text,
                    Settlement = s.StringId, X = at.x, Y = at.y, When = now,
                };
                if (raider.MapFaction != null) f.Factions.Add(raider.MapFaction.StringId);
                if (s.MapFaction != null && !f.Factions.Contains(s.MapFaction.StringId)) f.Factions.Add(s.MapFaction.StringId);
                if (raider == MobileParty.MainParty) { f.AboutPlayer = true; f.ByPlayer = true; }
                if (s.OwnerClan != null && s.OwnerClan == Clan.PlayerClan) { f.AboutPlayer = true; f.PlayerRealm = true; }
                Add(f);
                RaidsRecorded++;
                Log.Info($"knowledge: raid news: {text} (fact {f.Id}, held in {f.Settlements.Count} places, {f.Parties.Count} parties)");
            }
            catch (Exception e)
            {
                Log.Info($"knowledge: recording the raid on {village?.Name} failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static float SafeSeeing(MobileParty p)
        {
            try { return p.SeeingRange; } catch (Exception) { return 6f; }
        }

        /// <summary>A fact known only to whoever it is given to (an answer, a lie, a planted rumour): no witnesses.</summary>
        public Fact AddPrivate(Fact f)
        {
            f.Id = D.NextId++;
            if (f.When <= 0) f.When = Now;
            D.Facts.Add(f);
            Trim();
            return f;
        }

        /// <summary>The player learns a fact (once), from a source.</summary>
        public bool PlayerLearn(Fact f, string source)
        {
            if (f == null || f.PlayerKnows) return false;
            f.PlayerKnows = true;
            f.PlayerHeard = Now;
            f.PlayerSource = source;
            Alive.LandRobberies.Instance?.Learned(f);   // (R-125: a robbery heard of is pencilled on the map)
            return true;
        }

        // ---------------------------------------------------------------- carrying

        private void OnSettlementEntered(MobileParty party, Settlement settlement, Hero hero)
        {
            if (!Active || settlement == null) return;
            if (party == MobileParty.MainParty)
            {
                try { PlayerEnteredSettlement?.Invoke(settlement); }
                catch (Exception e) { Log.Info($"knowledge: settlement entry listener failed: {e.Message}"); }
                return;
            }
            if (party == null) return;
            if (hero != null && hero.IsLord && hero != Hero.MainHero) Sighted(hero, settlement);
            Exchange(party, settlement);
        }

        /// <summary>What the party knows stays here; what is said here goes with it (fresh enough, and wide enough news
        /// or news from nearby).</summary>
        public void Exchange(MobileParty party, Settlement settlement)
        {
            double now = Now;
            string pid = party.StringId, sid = settlement.StringId;
            Vec2 at = settlement.Position.ToVec2();
            foreach (Fact f in D.Facts)
            {
                bool p = f.Parties.ContainsKey(pid), s = f.Settlements.ContainsKey(sid);
                if (p && !s) { f.Settlements[sid] = now; Carried++; }
                else if (s && !p && f.Parties.Count < MaxCarriers && f.AgeHours(now) < 20 * 24 &&
                         (f.Importance != Importance.Local || f.Kind == FactKind.Sighting || (new Vec2(f.X, f.Y) - at).Length < 150f))
                {
                    f.Parties[pid] = now;
                }
            }
        }

        private void Sighted(Hero hero, Settlement settlement)
        {
            double now = Now;
            Fact f = D.Facts.FirstOrDefault(x => x.Kind == FactKind.Sighting && x.Hero == hero.StringId && x.Settlement == settlement.StringId && !x.PlayerKnows);
            if (f != null)
            {
                f.When = now;
                f.Settlements.Clear();
                f.Parties.Clear();
                f.Settlements[settlement.StringId] = now;
                return;
            }
            f = new Fact
            {
                Kind = FactKind.Sighting, Importance = Importance.Local, Hero = hero.StringId, Settlement = settlement.StringId, When = now,
                X = settlement.Position.ToVec2().x, Y = settlement.Position.ToVec2().y,
                Text = $"{hero.Name} was at {settlement.Name}" + (hero.PartyBelongedTo?.Army != null ? " with an army" : ""),
            };
            if (hero.MapFaction != null) f.Factions.Add(hero.MapFaction.StringId);
            f.Id = D.NextId++;
            f.Settlements[settlement.StringId] = now;
            D.Facts.Add(f);
        }

        // ---------------------------------------------------------------- hourly / daily

        private void OnHourlyTick()
        {
            if (!Active || MobileParty.MainParty == null) return;
            try { PlayerNews.Hourly(this); } catch (Exception e) { Log.Info($"knowledge: news hour failed: {e.GetType().Name}: {e.Message}"); }
            try { Couriers.Hourly(this); } catch (Exception e) { Log.Info($"knowledge: courier hour failed: {e.GetType().Name}: {e.Message}"); }
            // The lords the player sees on the road.
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            double now = Now;
            foreach (MobileParty p in MobileParty.AllLordParties)
            {
                Hero h = p.LeaderHero;
                if (h == null || !p.IsActive || (p.Position.ToVec2() - me).Length > PlayerWitnessRange) continue;
                Fact f = D.Facts.FirstOrDefault(x => x.Kind == FactKind.Sighting && x.Hero == h.StringId && x.PlayerKnows && x.PlayerSource == "you saw them");
                Settlement near = LogFacts.Nearest(p.Position.ToVec2());
                if (f == null)
                {
                    f = new Fact { Kind = FactKind.Sighting, Importance = Importance.Local, Hero = h.StringId, Id = D.NextId++ };
                    D.Facts.Add(f);
                }
                f.When = now;
                f.X = p.Position.ToVec2().x;
                f.Y = p.Position.ToVec2().y;
                f.Settlement = near?.StringId;
                f.Text = $"{h.Name} was near {near?.Name}" + (p.Army != null ? " with an army" : "");
                f.PlayerKnows = true;
                f.PlayerHeard = now;
                f.PlayerSource = "you saw them";
                f.Factions.Clear();
                if (h.MapFaction != null) f.Factions.Add(h.MapFaction.StringId);   // so it can be shared with a lord at war with it, and counts as a threat
            }
        }

        private void OnDailyTick()
        {
            if (!Active) return;
            Diffuse();
            Expire();
        }

        /// <summary>Town to town at caravan pace; village to its town and back.</summary>
        private void Diffuse()
        {
            BuildNeighbours();
            double now = Now;
            foreach (Fact f in D.Facts)
            {
                if (f.Kind == FactKind.Sighting && f.Importance == Importance.Local && f.AgeHours(now) > 3 * 24) continue;
                Vec2 origin = new Vec2(f.X, f.Y);
                Importance imp = f.Importance;
                // news_spread_chain: a place reached today passes it on today (DiffusionRules); off, the old one-pass day.
                Diffused += DiffusionRules.Spread(f.Settlements, now, _maxTravel + 24.0, BattleSettings.NewsSpreadChain,
                    id => _neighbourIds.TryGetValue(id, out IList<string> ns) ? ns : null,
                    (a, b) => _placeAt.TryGetValue(a, out Vec2 pa) && _placeAt.TryGetValue(b, out Vec2 pb) ? (pb - pa).Length / DiffusionUnitsPerDay * 24.0 : double.MaxValue,
                    (to, from) => !(imp == Importance.Local && !(_villages.Contains(to) || _villages.Contains(from)))   // local talk: only between a village and its town
                        && !(imp == Importance.Regional && _placeAt.TryGetValue(to, out Vec2 pt) && (pt - origin).Length > RegionalReach));
            }
        }

        private void BuildNeighbours()
        {
            if (_neighbours != null) return;
            _neighbours = new Dictionary<string, List<Settlement>>();
            var forts = Settlement.All.Where(s => s.IsTown || s.IsCastle).ToList();
            foreach (Settlement s in forts)
            {
                Vec2 p = s.Position.ToVec2();
                var list = forts.Where(o => o != s && (o.Position.ToVec2() - p).Length < NeighbourRange)
                    .OrderBy(o => (o.Position.ToVec2() - p).LengthSquared).Take(4).ToList();
                _neighbours[s.StringId] = list;
                foreach (Settlement n in list) _maxTravel = Math.Max(_maxTravel, (n.Position.ToVec2() - p).Length / DiffusionUnitsPerDay * 24.0);
            }
            foreach (Settlement v in Settlement.All.Where(s => s.IsVillage && s.Village?.Bound != null))
            {
                Settlement town = v.Village.Bound;
                if (!_neighbours.TryGetValue(v.StringId, out var vl)) _neighbours[v.StringId] = vl = new List<Settlement>();
                vl.Add(town);
                if (_neighbours.TryGetValue(town.StringId, out var tl) && !tl.Contains(v)) tl.Add(v);
            }
            _neighbourIds = new Dictionary<string, IList<string>>();
            _placeAt = new Dictionary<string, Vec2>();
            _villages = new HashSet<string>();
            foreach (KeyValuePair<string, List<Settlement>> e in _neighbours) _neighbourIds[e.Key] = e.Value.Select(s => s.StringId).ToList();
            foreach (Settlement s in Settlement.All)
            {
                _placeAt[s.StringId] = s.Position.ToVec2();
                if (s.IsVillage) _villages.Add(s.StringId);
            }
        }

        // the rules (lifetimes, forgetting, the trim): KnowledgeRules.cs (offline tests)
        private void Expire()
        {
            double now = Now;
            D.Facts.RemoveAll(f => KnowledgeRules.Expired(f, now));
            foreach (string key in AskTimes.Where(kv => now - kv.Value > 8 * 24 || now < kv.Value).Select(kv => kv.Key).ToList()) AskTimes.Remove(key);
            var live = new HashSet<int>(D.Facts.Select(x => x.Id));
            AskShared.RemoveWhere(key => !int.TryParse(key.Split('/')[0], out int id) || !live.Contains(id));
            foreach (Fact f in D.Facts)
            {
                // Men forget the old talk they carry.
                KnowledgeRules.ForgetOldParties(f, now);
            }
            Trim();
        }

        private void Trim()
        {
            if (D.Facts.Count <= MaxFacts) return;
            // The journal is capped on its own (its oldest heard go first), so a long game never fills the store with what the
            // player knows and then drops every new fact the moment it is added. Then the oldest local talk first, then the
            // oldest of the rest; never a fact a rider is carrying or that is due to reach the player.
            KnowledgeRules.Trim(D.Facts, new HashSet<int>(Errands.Select(e => e.Fact)), MaxFacts, MaxJournal);
        }

        // ---------------------------------------------------------------- queries

        public Fact ById(int id) => D.Facts.FirstOrDefault(f => f.Id == id);

        public IEnumerable<Fact> HeldBy(Settlement s) => s == null ? Enumerable.Empty<Fact>() : D.Facts.Where(f => f.Settlements.ContainsKey(s.StringId));

        public IEnumerable<Fact> HeldBy(MobileParty p) => p == null ? Enumerable.Empty<Fact>() : D.Facts.Where(f => f.Parties.ContainsKey(p.StringId));

        /// <summary>What a person can know: their party's and their settlement's talk, and their realm's proclamations.</summary>
        public IEnumerable<Fact> HeldBy(Hero h, Settlement where)
        {
            var set = new HashSet<Fact>();
            if (h?.PartyBelongedTo != null) foreach (Fact f in HeldBy(h.PartyBelongedTo)) set.Add(f);
            Settlement s = where ?? h?.CurrentSettlement;
            if (s != null) foreach (Fact f in HeldBy(s)) set.Add(f);
            if (h?.MapFaction != null)
            {
                string fid = h.MapFaction.StringId;
                foreach (Fact f in D.Facts.Where(x => x.Importance == Importance.Realm && x.Factions.Contains(fid))) set.Add(f);
            }
            return set;
        }

        public IEnumerable<Fact> PlayerJournal => D.Facts.Where(f => f.PlayerKnows).OrderByDescending(f => f.PlayerHeard);

        /// <summary>The newest sighting of a hero among the given facts (what a speaker, or the player, knows).</summary>
        public static Fact LatestSighting(IEnumerable<Fact> facts, string heroId) =>
            facts.Where(f => f.Kind == FactKind.Sighting && f.Hero == heroId).OrderByDescending(f => f.When).FirstOrDefault();

        public string Dump()
        {
            double now = Now;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"knowledge: {D.Facts.Count} facts (added {Added}, carried {Carried}, diffused {Diffused}); player knows {D.Facts.Count(f => f.PlayerKnows)}");
            foreach (Fact f in D.Facts.OrderByDescending(f => f.When).Take(60))
                sb.AppendLine($"  #{f.Id} {f.Kind}/{f.Importance} {f.AgeHours(now) / 24:F1} d at {f.Settlement}: {f.Text} -- {f.Settlements.Count} places, {f.Parties.Count} parties" +
                              (f.PlayerKnows ? $"; player: {f.PlayerSource}" : ""));
            return sb.ToString();
        }

        // ---------------------------------------------------------------- saving

        public override void SyncData(IDataStore dataStore)
        {
            const int Chunk = 8000;
            string json = null;
            int chunks = 0;
            if (dataStore.IsSaving && Active)
            {
                json = JsonConvert.SerializeObject(D);
                chunks = (json.Length + Chunk - 1) / Chunk;
            }
            dataStore.SyncData("cwe_knowledge_chunks", ref chunks);
            if (chunks > 0)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < chunks; i++)
                {
                    string part = dataStore.IsSaving ? json.Substring(i * Chunk, Math.Min(Chunk, json.Length - i * Chunk)) : null;
                    dataStore.SyncData("cwe_knowledge_" + i, ref part);
                    if (dataStore.IsLoading) sb.Append(part);
                }
                if (dataStore.IsLoading) json = sb.ToString();
            }
            if (dataStore.IsLoading)
            {
                Instance = this;
                try
                {
                    D = string.IsNullOrEmpty(json) ? new Data() : JsonConvert.DeserializeObject<Data>(json) ?? new Data();
                    foreach (Couriers.Errand e in Errands) if (e.Kind == "notice") e.Notice = -1;   // (the offer's native data was not saved)
                    Couriers.OnLoaded();   // (couriers_offers_saved: rebuilt from what the errand kept, on the first tick)
                }
                catch (Exception e)
                {
                    Log.Info($"knowledge: saved facts unreadable ({e.Message}); starting afresh");
                    D = new Data();
                }
            }
        }
    }
}
