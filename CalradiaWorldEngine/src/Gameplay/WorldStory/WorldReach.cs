using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.QuestScroll;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>
    /// How what happens reaches the player, in the world and never at once: through the knowledge layer's facts, carried by real parties at their
    /// real pace; through the realm's criers; through what people say about their own town; through a host's dust on the road; and through the roadside
    /// director's refugees. Nothing is told that nobody near the player could know.
    /// </summary>
    internal static class WorldReach
    {
        /// <summary>A host in sight of its dust, and the nearest it is called dust rather than men (map units; 50 m each on the 1x map).</summary>
        private const float DustFar = 70f, DustNear = 20f;
        private const double DustEveryHours = 12, MoodEveryHours = 48, RefugeeDays = 14;

        public static int FactsAdded { get; private set; }
        public static int FactsLinked { get; private set; }
        public static int Proclaimed { get; private set; }
        public static int MoodLines { get; private set; }
        public static int Dust { get; private set; }

        // ---------------------------------------------------------------- news

        /// <summary>A chronicle line starts on its way: native's own log fact carries it when native logged the same thing (so it is not told twice),
        /// else a fact of ours, held where it happened; the realm's criers read out what native's proclamations do not.</summary>
        public static void Spread(WorldEvent e, ChronicleEntry entry)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k != null && KnowledgeBehavior.Active)
            {
                Fact f = Matching(k, e);
                if (f != null)
                {
                    FactsLinked++;
                }
                else
                {
                    f = new Fact
                    {
                        Kind = KindOf(e.Kind), Importance = e.Weight >= 2 ? Importance.Realm : Importance.Regional, Text = entry.Text, Hero = e.Hero, Settlement = e.Settlement,
                        X = e.X, Y = e.Y, When = e.Hours,
                    };
                    if (e.Kingdom != null) f.Factions.Add(e.Kingdom);
                    if (e.Kingdom2 != null) f.Factions.Add(e.Kingdom2);
                    if (f.Settlement == null) f.Settlement = LogFacts.Nearest(new Vec2(e.X, e.Y))?.StringId;
                    k.Add(f);
                    FactsAdded++;
                }
                entry.FactId = f.Id;
            }
            else
            {
                entry.Heard = true;   // (no knowledge layer in this profile: the book has only itself to go by)
            }
            Proclaim(e, entry);
        }

        private static Fact Matching(KnowledgeBehavior k, WorldEvent e)
        {
            FactKind kind = KindOf(e.Kind);
            IReadOnlyList<Fact> facts = k.Facts;
            for (int i = facts.Count - 1; i >= 0 && i >= facts.Count - 60; i--)
            {
                Fact f = facts[i];
                if (f.LogId < 0 || f.Kind != kind || Math.Abs(f.When - e.Hours) > 1.0) continue;
                if (e.Hero != null && f.Hero == e.Hero || e.Settlement != null && f.Settlement == e.Settlement || e.Kingdom != null && f.Factions.Contains(e.Kingdom)) return f;
            }
            return null;
        }

        private static FactKind KindOf(WorldEventKind kind)
        {
            switch (kind)
            {
                case WorldEventKind.RulerDied: case WorldEventKind.LordDied: return FactKind.Death;
                case WorldEventKind.WarBegan: return FactKind.War;
                case WorldEventKind.PeaceMade: return FactKind.Peace;
                case WorldEventKind.TownBesieged: return FactKind.Siege;
                case WorldEventKind.TownTaken: return FactKind.SettlementTaken;
                case WorldEventKind.TownSacked: case WorldEventKind.VillageRaided: return FactKind.Raid;
                case WorldEventKind.RulerCaptured: case WorldEventKind.RulerFreed: return FactKind.Prisoner;
                case WorldEventKind.RoyalMarriage: return FactKind.Marriage;
                case WorldEventKind.ArmyMustered: case WorldEventKind.ArmyDispersed: return FactKind.Army;
                case WorldEventKind.TownStarving: case WorldEventKind.TownRestive: case WorldEventKind.PlayerDeed: case WorldEventKind.ClaimWhispered: case WorldEventKind.RivalRose: case WorldEventKind.RulerPlot: return FactKind.Rumour;
                default: return FactKind.Kingdom;
            }
        }

        /// <summary>The criers: only what native's own proclamations (Alive/ProclamationsBehavior: war, peace, a new ruler, a new realm, a town won or lost, a
        /// clan's oath) leave out.</summary>
        private static void Proclaim(WorldEvent e, ChronicleEntry entry)
        {
            Kingdom realm = Kingdom.All.FirstOrDefault(x => x.StringId == e.Kingdom);
            if (realm == null || realm.IsEliminated) return;
            switch (e.Kind)
            {
                case WorldEventKind.RulerDied:
                case WorldEventKind.SuccessionOpened:
                case WorldEventKind.RebellionRose:
                case WorldEventKind.RulerCaptured:
                case WorldEventKind.CivilWarBegan:
                case WorldEventKind.ClaimDeclared:
                case WorldEventKind.ClaimPressed:
                case WorldEventKind.RulerDeposed:
                case WorldEventKind.ClaimWon:
                case WorldEventKind.ClaimSettled:
                case WorldEventKind.RulerFailing:
                    ProclamationsBehavior.Add(realm, entry.Text);
                    Proclaimed++;
                    break;
            }
        }

        /// <summary>Hourly: chronicle lines the player has now heard (the facts tell); a host's dust.</summary>
        public static void Hourly(StoryData d)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k != null && d.Entries.Count > 0)
            {
                List<ChronicleEntry> waiting = d.Entries.Where(x => !x.Heard && x.FactId > 0).ToList();
                if (waiting.Count > 0)
                {
                    var known = new Dictionary<int, Fact>();
                    foreach (Fact f in k.Facts) if (f.PlayerKnows) known[f.Id] = f;
                    foreach (ChronicleEntry x in waiting)
                    {
                        if (!known.TryGetValue(x.FactId, out Fact f)) continue;
                        x.Heard = true;
                        x.HeardHours = f.PlayerHeard;
                        x.HeardFrom = f.PlayerSource;
                    }
                }
            }
            ArmiesInSight(d, k);
        }

        private static void ArmiesInSight(StoryData d, KnowledgeBehavior k)
        {
            if (MobileParty.MainParty == null) return;
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            double now = CampaignTime.Now.ToHours;
            foreach (Kingdom realm in Kingdom.All)
            {
                if (realm.IsEliminated) continue;
                foreach (Army a in realm.Armies)
                {
                    MobileParty p = a.LeaderParty;
                    if (p == null || p == MobileParty.MainParty || p.Army == MobileParty.MainParty.Army && p.Army != null) continue;
                    float dist = (p.Position.ToVec2() - me).Length;
                    if (dist > DustFar || dist < DustNear) continue;
                    string stamp = "dust:" + p.StringId;
                    if (d.Stamps.TryGetValue(stamp, out double next) && now < next) continue;
                    d.Stamps[stamp] = now + DustEveryHours;
                    string line = Chronicle.T("{=cwe_ws_dust}Dust on the road, {WAY}: the host of {REALM}, some {N} men.", ("WAY", QuestScribe.WayTo(p.Position.ToVec2())), ("REALM", realm.Name?.ToString()), ("N", (a.TotalManCount / 50 * 50 + 50).ToString()));
                    Dust++;
                    InformationManager.DisplayMessage(new InformationMessage(line, Colors.Yellow));
                    Log.Info("world story: " + line);
                    if (k != null && KnowledgeBehavior.Active)
                    {
                        var f = new Fact { Kind = FactKind.Army, Importance = Importance.Local, Text = line, X = p.Position.ToVec2().x, Y = p.Position.ToVec2().y, Settlement = LogFacts.Nearest(p.Position.ToVec2())?.StringId };
                        f.Factions.Add(realm.StringId);
                        k.PlayerLearn(k.AddPrivate(f), Chronicle.T("{=cwe_ws_dust_source}your own eyes"));
                    }
                }
            }
            if (d.Stamps.Count > 400)
            {
                foreach (string old in d.Stamps.Where(s => s.Value < now - 96).Select(s => s.Key).ToList()) d.Stamps.Remove(old);
            }
        }

        // ---------------------------------------------------------------- refugees

        /// <summary>A sacked town's country is on the road (the roadside director asks, scene metres): reach of 4 km as its looted-village check.</summary>
        public static bool RefugeesFleeNear(Vec2 scene)
        {
            StoryData d = WorldStoryBehavior.On ? WorldStoryBehavior.Instance?.Data : null;
            if (d == null) return false;
            double now = CampaignTime.Now.ToHours;
            Vec2 map = LivingWorld.SceneToMap(scene);
            float reach = 4000f / LivingWorld.Scale;
            return d.Entries.Any(x => x.Kind == WorldEventKind.TownSacked && now - x.Hours < RefugeeDays * 24 && (new Vec2(x.X, x.Y) - map).Length < reach);
        }

        /// <summary>Where refugees of this village walk: not to a town just sacked, to the nearest other one. Null: as native (its bound town).</summary>
        public static Settlement RefugeeGoal(Village v)
        {
            StoryData d = WorldStoryBehavior.On ? WorldStoryBehavior.Instance?.Data : null;
            Settlement bound = v?.Bound;
            if (d == null || bound == null || !Chronicle.Recently(d, WorldEventKind.TownSacked, bound.StringId, RefugeeDays, CampaignTime.Now.ToHours)) return null;
            return Settlement.All.Where(s => s.IsTown && s != bound).OrderBy(s => s.Position.DistanceSquared(bound.Position)).FirstOrDefault();
        }

        // ---------------------------------------------------------------- a town's mood

        /// <summary>What it is like here now, as the people would say it: from the ledger and the town's own numbers. Null: nothing out of the way.</summary>
        public static string Mood(StoryData d, Settlement s)
        {
            if (s == null) return null;
            double now = CampaignTime.Now.ToHours;
            string town = s.Name?.ToString();
            if (s.IsTown || s.IsCastle)
            {
                string realm = s.MapFaction?.Name?.ToString();
                if (s.OwnerClan?.IsRebelClan == true) return Chronicle.T("{=cwe_ws_m_rebel}Nobody here pays the old taxes now, and nobody knows how long that lasts. There are men on the walls who were bakers a month ago.");
                if (d.Starving.Contains(s.StringId)) return Chronicle.T("{=cwe_ws_m_hungry}There is no bread to be had in {TOWN}. People are boiling what they can find, and they look at strangers' saddlebags.", ("TOWN", town));
                ChronicleEntry sack = Chronicle.Last(d, WorldEventKind.TownSacked, x => x.Settlement == s.StringId && now - x.Hours < 42 * 24);
                if (sack != null) return Chronicle.T("{=cwe_ws_m_sacked}Ask me again in a year. {SPAN} since they went through {TOWN}, and there are houses with nobody left in them.", ("SPAN", Chronicle.Span(now - sack.Hours)), ("TOWN", town));
                if (s.IsUnderSiege) return Chronicle.T("{=cwe_ws_m_siege}Everyone counts the sacks and watches the walls.");
                ChronicleEntry taken = Chronicle.Last(d, WorldEventKind.TownTaken, x => x.Settlement == s.StringId && now - x.Hours < 21 * 24);
                if (taken != null) return Chronicle.T("{=cwe_ws_m_taken}New masters, new tolls. We keep our heads down and our doors shut until we see what kind they are.");
                if (s.Town?.InRebelliousState == true) return Chronicle.T("{=cwe_ws_m_restive}Men talk low in the market, and stop when the guard goes by. It will not take much.");
                ChronicleEntry dead = Chronicle.Last(d, WorldEventKind.RulerDied, x => x.Kingdom == (s.MapFaction as Kingdom)?.StringId && now - x.Hours < 14 * 24);
                if (dead != null) return Chronicle.T("{=cwe_ws_m_mourning}The bells were going for days. A dead ruler, and every family in {REALM} wondering who comes next.", ("REALM", realm));
                string claim = ClaimMood(d, s, now);
                if (claim != null) return claim;
                if (s.MapFaction is Kingdom k && k.Armies.Any(a => a.LeaderParty != null && a.LeaderParty.Position.ToVec2().Distance(s.Position.ToVec2()) < 120f))
                    return Chronicle.T("{=cwe_ws_m_muster}The host is gathering not far off. That means bread goes up and sons go away.");
            }
            else if (s.IsVillage)
            {
                WorldEvent raid = d.Minor.LastOrDefault(m => m.Kind == WorldEventKind.VillageRaided && m.Settlement == s.StringId && now - m.Hours < 14 * 24);
                if (raid != null) return Chronicle.T("{=cwe_ws_m_raided}They burned what they could not carry. {SPAN} ago, and the seed corn went with it.", ("SPAN", Chronicle.Span(now - raid.Hours)));
                Settlement bound = s.Village?.Bound;
                if (bound != null && d.Starving.Contains(bound.StringId)) return Chronicle.T("{=cwe_ws_m_town_hungry}{TOWN} has no bread, and they will come out here for ours before long.", ("TOWN", bound.Name?.ToString()));
            }
            return null;
        }

        /// <summary>What a realm's claim sounds like from the street, as it builds.</summary>
        private static string ClaimMood(StoryData d, Settlement s, double now)
        {
            if (!ClaimLayer.On || !(s.MapFaction is Kingdom k)) return null;
            Claim c = ClaimLayer.Active(d).Where(x => x.Realm == k.StringId && x.Stage != ClaimStages.Latent).OrderByDescending(x => x.Ripeness).FirstOrDefault();
            if (c == null) return null;
            if (c.Stage == ClaimStages.Pressed) return Chronicle.T("{=cwe_ws_m_war}Brother against brother, and {WHO}'s men on the roads. Pick a side quietly, and hope it's the one that's standing in spring.", ("WHO", c.HeroName));
            if (c.Stage == ClaimStages.Declared) return Chronicle.T("{=cwe_ws_m_declared}{WHO} says it out loud now: {REALM} belongs to them. Everyone is waiting to see who answers.", ("WHO", c.HeroName), ("REALM", c.RealmName));
            return Chronicle.T("{=cwe_ws_m_whispered}You hear a name, if you stand near the right people: {WHO}. Nobody says why. Everybody knows why.", ("WHO", c.HeroName));
        }

        /// <summary>Walking into a town in a bad way, the player sees it: one line, once in a while.</summary>
        public static void OnPlayerEntered(StoryData d, Settlement s)
        {
            string stamp = "mood:" + s.StringId;
            double now = CampaignTime.Now.ToHours;
            if (d.Stamps.TryGetValue(stamp, out double next) && now < next) return;
            string line = Entering(d, s);
            if (line == null) return;
            d.Stamps[stamp] = now + MoodEveryHours;
            MoodLines++;
            InformationManager.DisplayMessage(new InformationMessage(line, Colors.Yellow));
            Log.Info("world story: " + line);
        }

        private static string Entering(StoryData d, Settlement s)
        {
            double now = CampaignTime.Now.ToHours;
            string town = s.Name?.ToString();
            if (d.Starving.Contains(s.StringId)) return Chronicle.T("{=cwe_ws_e_hungry}{TOWN}: thin faces at the gate, and the stalls bare.", ("TOWN", town));
            if (s.OwnerClan?.IsRebelClan == true) return Chronicle.T("{=cwe_ws_e_rebel}{TOWN}: townsmen on the gate in borrowed helmets.", ("TOWN", town));
            if (Chronicle.Recently(d, WorldEventKind.TownSacked, s.StringId, 21, now)) return Chronicle.T("{=cwe_ws_e_sacked}{TOWN}: doors hanging open, and people who do not look up.", ("TOWN", town));
            if (s.Town?.InRebelliousState == true) return Chronicle.T("{=cwe_ws_e_restive}{TOWN}: the guards are walking in threes today.", ("TOWN", town));
            return null;
        }

        // ---------------------------------------------------------------- what people say

        private static string _reply;

        /// <summary>For other lines that answer through the same reply (the rival, ClaimTalk).</summary>
        internal static void SetReply(string text) => _reply = text;

        /// <summary>Two more things to ask anyone the ask dialogue reaches ("I have some questions..."): how things are here, and what the old news was.</summary>
        internal static void AddDialogs(CampaignGameStarter st)
        {
            st.AddPlayerLine("cwe_ws_ask_mood", "cwe_ask_options", "cwe_ws_reply", "{=cwe_ws_ask_mood}How do people take things here, these days?",
                () => WorldStoryBehavior.On && Here() != null && !WorldStoryBusy(), () => _reply = MoodReply());
            st.AddPlayerLine("cwe_ws_ask_history", "cwe_ask_options", "cwe_ws_reply", "{=cwe_ws_ask_history}What do people still talk about, from the last few years?",
                () => WorldStoryBehavior.On && !WorldStoryBusy() && WorldStoryBehavior.Instance?.Data.Entries.Count > 0, () => _reply = HistoryReply());
            st.AddDialogLine("cwe_ws_reply_line", "cwe_ws_reply", "cwe_ask_options", "{=!}{CWE_WS_REPLY}",
                () => { MBTextManager.SetTextVariable("CWE_WS_REPLY", _reply ?? ""); return true; }, null);
        }

        private static bool WorldStoryBusy() => WorldStoryBehavior.Instance == null;

        private static Settlement Here() => Settlement.CurrentSettlement ?? MobileParty.MainParty?.CurrentSettlement ?? (MobileParty.MainParty != null ? LogFacts.Nearest(MobileParty.MainParty.Position.ToVec2()) : null);

        private static string MoodReply()
        {
            StoryData d = WorldStoryBehavior.Instance?.Data;
            Settlement s = Here();
            MoodLines++;
            return (d != null ? Mood(d, s) : null) ?? Chronicle.T("{=cwe_ws_m_quiet}Well enough. We've had worse years, and we'll have worse again.");
        }

        /// <summary>The widest news of this land, a little old (what would be told, not what is new): the player learns it from this speaker.</summary>
        private static string HistoryReply()
        {
            StoryData d = WorldStoryBehavior.Instance?.Data;
            Settlement s = Here();
            if (d == null) return "";
            double now = CampaignTime.Now.ToHours;
            string realm = s?.MapFaction?.StringId;
            Vec2 at = s != null ? s.Position.ToVec2() : Vec2.Zero;
            List<ChronicleEntry> told = d.Entries.Where(x => now - x.Hours > 3 * 24 && (x.Kingdom == realm || x.Kingdom2 == realm || (new Vec2(x.X, x.Y) - at).Length < 200f))
                .OrderByDescending(x => x.Weight).ThenByDescending(x => x.Hours).Take(2).ToList();
            if (told.Count == 0) return Chronicle.T("{=cwe_ws_h_none}Nothing you'd want to hear twice. It has been quiet, for us.");
            string from = Speaker.Current()?.Source ?? Chronicle.T("{=cwe_ws_h_someone}someone in passing");
            foreach (ChronicleEntry x in told)
            {
                if (x.Heard) continue;
                x.Heard = true;
                x.HeardHours = now;
                x.HeardFrom = from;
            }
            return string.Join(" ", told.Select(x => Chronicle.T("{=cwe_ws_h_ago}{SPAN} ago: {TEXT}", ("SPAN", Chronicle.Span(now - x.Hours)), ("TEXT", x.Text))));
        }
    }
}
