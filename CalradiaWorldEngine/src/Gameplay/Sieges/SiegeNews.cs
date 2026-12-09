using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;
using CampaignSettlement = TaleWorlds.CampaignSystem.Settlements.Settlement;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// R-146, word of a host (switch siege_alarm_news; rules: SiegeNewsRules). Every campaign hour, each hostile host (a lord's
    /// party or army, or a band of 40 or more) that a village or a party of some town's realm can see sends word to that realm's
    /// towns and castles within reach: refugees and field hands on foot from a village, a rider from a party. The word is a
    /// Sighting fact in the Knowledge layer (held by its witnesses at once, and by the town when the bearer gets there), and the
    /// alarm (SiegeAlarm) acts on it once heard: <see cref="Knows"/>. A host that marches faster than the news is at the walls
    /// first (the walls' own sight is SiegeAlarm's). Pending word is not saved: a load mid-way drops it (the next hour sends
    /// it again if the host is still in sight).
    /// </summary>
    public class SiegeNews : CampaignBehaviorBase
    {
        public static SiegeNews Instance { get; private set; }
        public static bool On => BattleSettings.SiegeAlarm && BattleSettings.SiegeAlarmNews;

        private const int BanditHost = 40;

        private sealed class Tidings
        {
            public string Town, Host, Source;
            public double Seen, Heard;
            public bool Delivered;
            public Fact Fact;
        }

        /// <summary>(town id, host party id) -> the first word on its way or heard.</summary>
        private readonly Dictionary<(string, string), Tidings> _words = new Dictionary<(string, string), Tidings>();
        private readonly List<(string, string)> _old = new List<(string, string)>();

        public int Sent { get; private set; }
        public int Delivered { get; private set; }
        public string Last { get; private set; } = "";

        public SiegeNews() { Instance = this; }

        public override void RegisterEvents() => CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, Hourly);

        public override void SyncData(IDataStore dataStore) { }

        /// <summary>SiegeAlarm: whether the town has word of this host now (heard, fresh, the host still near), and from whom.</summary>
        public static bool Knows(CampaignSettlement town, MobileParty host, float hostToTownMetres, out string source)
        {
            source = null;
            SiegeNews n = Instance;
            if (!On || n == null || town == null || host == null) return false;
            if (!n._words.TryGetValue((town.StringId, host.StringId), out Tidings w)) return false;
            if (!SiegeNewsRules.Knows(CampaignTime.Now.ToHours, w.Heard, w.Seen, hostToTownMetres)) return false;
            source = w.Source;
            return true;
        }

        /// <summary>
        /// Word from another bearer that carries its own arrival time: R-156's beacon chain calls this when its last station
        /// lights in sight of its owner (<paramref name="arrivesHours"/> = campaign hours when the fire reaches the owner).
        /// The earliest word counts, as with several witnesses. Does nothing with siege_alarm_news off, so callers need no
        /// switch check of their own.
        /// </summary>
        public static void Hear(CampaignSettlement owner, MobileParty host, Vec2 seenAt, double arrivesHours, SiegeNewsRules.Bearer by, string source)
        {
            SiegeNews n = Instance;
            if (!On || n == null || owner == null || host == null || !owner.IsFortification) return;
            try { n.SendWord(owner, host, CampaignTime.Now.ToHours, arrivesHours, source ?? "the beacons", null, null, seenAt); }
            catch (Exception e) { Log.Info($"siege news: Hear failed: {e.GetType().Name}: {e.Message}"); }
        }

        private void Hourly()
        {
            if (!On || Campaign.Current == null) return;
            try { Send(); Deliver(); }
            catch (Exception e) { Log.Info($"siege news: hourly failed: {e.GetType().Name}: {e.Message}"); }
        }

        private readonly List<CampaignSettlement> _villages = new List<CampaignSettlement>();
        private readonly List<MobileParty> _riders = new List<MobileParty>();

        private void Send()
        {
            double now = CampaignTime.Now.ToHours;
            float scale = LivingWorld.Scale;
            bool night = !CampaignTime.Now.IsDayTime;
            float sight = SiegeAlarmRules.Sight(night, 0f);
            MBReadOnlyList<MobileParty> all = MobileParty.All;
            // The witnesses, once an hour: villages, and lords' parties out in the field.
            _villages.Clear();
            foreach (CampaignSettlement v in CampaignSettlement.All) if (v.IsVillage && v.MapFaction != null) _villages.Add(v);
            _riders.Clear();
            for (int k = 0; k < all.Count; k++)
            {
                MobileParty f = all[k];
                if (f != null && f.IsActive && f.CurrentSettlement == null && f.MapFaction != null && f.IsLordParty) _riders.Add(f);
            }
            for (int i = 0; i < all.Count; i++)
            {
                MobileParty host = all[i];
                if (!IsHost(host)) continue;
                Vec2 hostAt = host.Position.ToVec2();
                // Villages that see it: their people run to the realm's town or castle (their own one if it is near).
                foreach (CampaignSettlement v in _villages)
                {
                    if ((v.Position.ToVec2() - hostAt).Length * scale > sight || !FactionManager.IsAtWarAgainstFaction(host.MapFaction, v.MapFaction)) continue;
                    CampaignSettlement town = TownFor(v.MapFaction, v.Village?.Bound, v.Position.ToVec2(), scale, out float d);
                    if (town != null && SiegeNewsRules.SendsWord(true, true, d))
                        SendWord(town, host, now, SiegeNewsRules.HeardAt(now, d, SiegeNewsRules.Bearer.Foot), $"people fleeing {v.Name}", v.StringId, null, hostAt);
                }
                // The realm's lords' parties that see it send a rider.
                foreach (MobileParty f in _riders)
                {
                    if (f == host || (f.Position.ToVec2() - hostAt).Length * scale > sight || !FactionManager.IsAtWarAgainstFaction(host.MapFaction, f.MapFaction)) continue;
                    CampaignSettlement town = TownFor(f.MapFaction, null, f.Position.ToVec2(), scale, out float d);
                    if (town != null && SiegeNewsRules.SendsWord(true, true, d))
                        SendWord(town, host, now, SiegeNewsRules.HeardAt(now, d, SiegeNewsRules.Bearer.Rider), $"a rider from {f.Name}", null, f.StringId, hostAt);
                }
            }
        }

        /// <summary>A host worth word: a lord's party or army leader, or a band of 40 or more, out in the field.</summary>
        private static bool IsHost(MobileParty p)
        {
            if (p == null || !p.IsActive || p.CurrentSettlement != null || p.MapFaction == null || p.MapEvent != null) return false;
            if (p.Army != null && p.Army.LeaderParty != p) return false;   // (the army's leader carries the word for all of it)
            int men = p.MemberRoster.TotalHealthyCount;
            if (p.IsBandit) return men >= BanditHost;
            return p.IsLordParty && men >= SiegeAlarmRules.WatchMen;
        }

        /// <summary>The realm's town or castle the word goes to: the village's own one if within reach, else the nearest.</summary>
        private static CampaignSettlement TownFor(IFaction realm, CampaignSettlement own, Vec2 from, float scale, out float metres)
        {
            metres = -1f;
            if (own != null && own.IsFortification && own.MapFaction == realm)
            {
                metres = (own.Position.ToVec2() - from).Length * scale;
                if (metres <= SiegeNewsRules.NewsReach) return own;
            }
            CampaignSettlement best = null;
            float bestD = SiegeNewsRules.NewsReach;
            foreach (CampaignSettlement s in CampaignSettlement.All)
            {
                if (!s.IsFortification || s.MapFaction != realm) continue;
                float d = (s.Position.ToVec2() - from).Length * scale;
                if (d > bestD) continue;
                bestD = d;
                best = s;
            }
            if (best != null) metres = bestD;
            return best;
        }

        private void SendWord(CampaignSettlement town, MobileParty host, double now, double heard, string source, string witnessVillage, string witnessParty, Vec2 hostAt)
        {
            var key = (town.StringId, host.StringId);
            if (_words.TryGetValue(key, out Tidings w))
            {
                if (now - w.Seen < SiegeNewsRules.AgainHours)
                {
                    // (Several witnesses: the first word counts.)
                    if (!w.Delivered && heard < w.Heard) { w.Heard = heard; w.Source = source; }
                    return;
                }
            }
            int men = host.MemberRoster.TotalHealthyCount;
            w = new Tidings { Town = town.StringId, Host = host.StringId, Source = source, Seen = now, Heard = heard };
            _words[key] = w;
            Sent++;
            // The Knowledge layer's sighting: its witnesses know at once; the town when the bearer gets there (Deliver).
            KnowledgeBehavior kb = KnowledgeBehavior.Instance;
            if (kb != null && KnowledgeBehavior.Active)
            {
                var f = new Fact
                {
                    Kind = FactKind.Sighting, Importance = Importance.Local, Truth = Truth.True, X = hostAt.x, Y = hostAt.y, When = now,
                    Hero = host.LeaderHero?.StringId, Settlement = witnessVillage,
                    Text = $"{host.Name}, {men} strong, seen marching near {town.Name}",
                };
                if (host.MapFaction != null) f.Factions.Add(host.MapFaction.StringId);
                if (witnessParty != null) f.Parties[witnessParty] = now;
                w.Fact = kb.AddPrivate(f);
                if (witnessVillage != null) w.Fact.Settlements[witnessVillage] = now;
            }
            Last = $"{source} set off for {town.Name} with word of {host.Name} ({men} men); heard in {heard - now:F1} h";
            Log.Info("siege news: " + Last);
        }

        private void Deliver()
        {
            double now = CampaignTime.Now.ToHours;
            _old.Clear();
            foreach (KeyValuePair<(string, string), Tidings> kv in _words)
            {
                Tidings w = kv.Value;
                if (!w.Delivered && w.Heard <= now)
                {
                    w.Delivered = true;
                    Delivered++;
                    if (w.Fact != null) w.Fact.Settlements[w.Town] = w.Heard;
                    Log.Info($"siege news: {w.Source} reached {w.Town} with word of {w.Host} ({w.Heard - w.Seen:F1} h after it was seen)");
                }
                if (now - w.Seen > SiegeNewsRules.FreshHours + SiegeNewsRules.AgainHours) _old.Add(kv.Key);
            }
            foreach (var k in _old) _words.Remove(k);
        }
    }
}
