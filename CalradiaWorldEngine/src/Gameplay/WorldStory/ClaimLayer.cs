using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>
    /// The claim layer's clock and judgement (world_story_claims; tools/design/WORLD_STORY.md section 3): who has a claim, how the realm's troubles ripen it, when it comes out in the open.
    /// Crises come from pressure and not from age: what ripens a claim is towns lost, hunger, a captive or new ruler, lords who hate the throne. A drama clock leans on that pressure when the world
    /// has been quiet longer than the target, so a player sees it within their first hours; it speeds what is already building and can't start anything alone. Everything the layer does
    /// goes through native actions (<see cref="ClaimActions"/>), and each step runs in its own guard, because a throw in a daily listener stops campaign time.
    /// </summary>
    internal static class ClaimLayer
    {
        public const float WhisperAt = 25f, DeclareAt = 55f, PressAt = 85f;
        private const int ClaimsPerRealm = 2;

        public static bool On => WorldStoryBehavior.On && BattleSettings.WorldStoryClaims;

        public static IEnumerable<Claim> Active(StoryData d) => d.Claims.Where(c => c.Stage != ClaimStages.Ended);
        public static int Pressed(StoryData d) => d.Claims.Count(c => c.Stage == ClaimStages.Pressed);
        public static int AliveRealms() => Kingdom.All.Count(k => !k.IsEliminated);
        public static bool AtCeiling(StoryData d) => AliveRealms() >= d.RealmsAtStart + BattleSettings.WorldStoryRealmsExtra;
        public static bool AtFloor() => AliveRealms() <= BattleSettings.WorldStoryRealmsFloor;

        internal static Kingdom RealmOf(string id) => id == null ? null : Kingdom.All.FirstOrDefault(k => k.StringId == id);

        /// <summary>Lords who take part in this: never the player's own clan, never mercenary or minor bands.</summary>
        internal static bool Eligible(Clan c) => c != null && !c.IsEliminated && c != Clan.PlayerClan && !c.IsMinorFaction && !c.IsBanditFaction && !c.IsClanTypeMercenary && !c.IsUnderMercenaryService && c.Leader != null && c.Leader.IsAlive;

        internal static void Step(string what, Action a)
        {
            try { a(); }
            catch (Exception e)
            {
                WorldStoryBehavior.Instance?.NoteFailure();
                Log.Info($"claims: {what}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }

        // ---------------------------------------------------------------- the day

        public static void Daily(StoryData d)
        {
            double now = CampaignTime.Now.ToHours;
            if (d.StartHours <= 0)
            {
                d.StartHours = now;
                d.RealmsAtStart = AliveRealms();
            }
            d.RealmsMin = d.RealmsMin == 0 ? AliveRealms() : Math.Min(d.RealmsMin, AliveRealms());
            d.RealmsMax = Math.Max(d.RealmsMax, AliveRealms());
            Step("seeding", () => Seed(d, now));
            Dictionary<string, float> stress = null;
            Step("stress", () => stress = StressOfRealms(d, now));
            if (stress == null) return;
            Step("ripening", () => Ripen(d, stress, now));
            Step("pressing", () => ClaimActions.Advance(d, now));
            Step("wars", () => ClaimActions.DailyWars(d, now));
            Step("risings", () => ClaimActions.DailyRisings(d, now));
            Step("ruler falls", () => RulerFalls.Daily(d, stress, now));
            Step("consolidation", () => ClaimActions.Consolidate(d, now));
            Step("the rival", () => TheRival.Daily(d, now));
            d.PretendersMax = Math.Max(d.PretendersMax, Pressed(d));
        }

        /// <summary>Hours since the last crisis, measured against the target: the drama clock. Below 1, not due; each target gone by adds 1.</summary>
        public static float Urgency(StoryData d, double now)
        {
            float target = d.LastCrisis > 0 ? ClaimTargets.CrisisGapHours : ClaimTargets.FirstCrisisHours;
            double since = ClaimTargets.PlayHours(now - (d.LastCrisis > 0 ? d.LastCrisis : d.StartHours));
            return 1f + 2f * Math.Max(0f, (float)(since / Math.Max(1f, target)) - 0.5f);
        }

        // ---------------------------------------------------------------- who claims

        private static void Seed(StoryData d, double now)
        {
            if (d.Stamps.TryGetValue("claimseed", out double next) && now < next) return;
            d.Stamps["claimseed"] = now + 5 * 24;
            foreach (Kingdom k in Kingdom.All.Where(x => !x.IsEliminated && x.Leader != null).ToList())
            {
                if (Active(d).Count(c => c.Realm == k.StringId) >= ClaimsPerRealm) continue;
                Clan rulers = k.RulingClan;
                // Blood: an adult of the ruling house who isn't its head.
                Hero kin = rulers.Heroes.Where(h => h.IsAlive && !h.IsChild && h != k.Leader && h != Hero.MainHero && h.IsLord && !h.IsPrisoner && h.CompanionOf == null)
                    .OrderByDescending(h => h.GetSkillValue(DefaultSkills.Leadership)).FirstOrDefault();
                if (Eligible(rulers) && kin != null) Add(d, ClaimKinds.Blood, kin, k, 0.6f, now);
                // Marriage: married into the ruling house from another.
                Hero married = rulers.Heroes.Where(h => h.IsAlive && h.Spouse?.IsAlive == true && h.Spouse.Clan != rulers && h.Spouse.Clan?.Leader == h.Spouse && Eligible(h.Spouse.Clan)).Select(h => h.Spouse).FirstOrDefault();
                if (married != null) Add(d, ClaimKinds.Marriage, married, k, 0.45f, now);
                List<Clan> clans = k.Clans.Where(c => c != rulers && Eligible(c)).OrderByDescending(c => c.CurrentTotalStrength).ToList();
                // Conquest: a house holding more of the realm than the ruler's does.
                Clan big = clans.FirstOrDefault(c => c.Fiefs.Count >= 2 && c.Fiefs.Count > rulers.Fiefs.Count);
                if (big != null) Add(d, ClaimKinds.Conquest, big.Leader, k, 0.5f, now);
                // The strongest house's head: a vote away.
                if (clans.Count > 0 && (big == null || clans[0] != big)) Add(d, ClaimKinds.ElectedRival, clans[0].Leader, k, 0.4f, now);
                // A bastard or a false heir, in some realms, a hero made for it.
                if (k.Fiefs.Count >= 4 && Active(d).Count(c => c.Realm == k.StringId) < ClaimsPerRealm && MBRandom.RandomFloat < 0.3f) ClaimActions.AddHiddenHeir(d, k, now);
            }
        }

        internal static Claim Add(StoryData d, string kind, Hero h, Kingdom k, float strength, double now)
        {
            if (h == null || k == null || h == Hero.MainHero || h.Clan == Clan.PlayerClan || !h.IsAlive) return null;
            if (Active(d).Count(c => c.Realm == k.StringId) >= ClaimsPerRealm) return null;
            if (Active(d).Any(c => c.Hero == h.StringId)) return null;
            if (d.Claims.Any(c => c.Hero == h.StringId && c.Realm == k.StringId && now - c.StageSince < 40 * 24)) return null;   // (recently failed: not again at once)
            var claim = new Claim { Id = d.NextClaim++, Kind = kind, Hero = h.StringId, HeroName = h.Name?.ToString(), Realm = k.StringId, RealmName = k.Name?.ToString(), Strength = strength, Ripeness = strength * 25f, Since = now, StageSince = now };
            d.Claims.Add(claim);
            Log.Info($"claims: {claim.HeroName} has a {kind} claim on {claim.RealmName} (strength {strength:F2})");
            return claim;
        }

        /// <summary>What other events make of claims: losers of a vote, a house that lost the throne, a fallen realm's heirs, a marriage into power, a rising's leader.</summary>
        public static void OnEvent(StoryData d, WorldEvent e)
        {
            double now = e.Hours;
            switch (e.Kind)
            {
                case WorldEventKind.ClaimDeclared:
                case WorldEventKind.RulerDied:
                case WorldEventKind.SuccessionOpened:
                case WorldEventKind.RulerDeposed:
                case WorldEventKind.RebellionRose:
                case WorldEventKind.ClaimPressed:
                case WorldEventKind.KingdomRose:
                    if (e.Kind != WorldEventKind.KingdomRose || d.StartHours > 0) NoteCrisis(d, now, e.Kind.ToString());
                    break;
            }
            Kingdom k = RealmOf(e.Kingdom);
            switch (e.Kind)
            {
                case WorldEventKind.SuccessionDecided:
                {
                    if (k == null) break;
                    // The strongest house left out, and the old ruling house if it lost: both with the vote fresh in mind.
                    Clan lost = k.Clans.Where(c => c != k.RulingClan && Eligible(c)).OrderByDescending(c => c.CurrentTotalStrength).FirstOrDefault();
                    if (lost != null) { Claim a = Add(d, ClaimKinds.ElectedRival, lost.Leader, k, 0.6f, now); if (a != null) a.Ripeness = 30f; }
                    ChronicleEntry dead = Chronicle.Last(d, WorldEventKind.RulerDied, x => x.Kingdom == k.StringId);
                    Clan old = dead != null ? Clan.FindFirst(c => c.StringId == dead.Clan) : null;
                    if (old != null && old != k.RulingClan && Eligible(old) && old.Kingdom == k) { Claim a = Add(d, ClaimKinds.Deposed, old.Leader, k, 0.7f, now); if (a != null) a.Ripeness = 35f; }
                    break;
                }
                case WorldEventKind.KingdomFell:
                {
                    // Whoever survives of a fallen realm's ruling house has a claim on whoever took most of its land.
                    ChronicleEntry lost = Chronicle.Last(d, WorldEventKind.TownTaken, x => x.Kingdom2 == e.Kingdom && !string.IsNullOrEmpty(x.Kingdom));
                    Kingdom taker = RealmOf(lost?.Kingdom);
                    Clan heirs = Clan.FindFirst(c => c.StringId == e.Clan);
                    if (taker != null && !taker.IsEliminated && Eligible(heirs) && heirs.Kingdom == taker) Add(d, ClaimKinds.Deposed, heirs.Leader, taker, 0.5f, now);
                    break;
                }
                case WorldEventKind.RoyalMarriage:
                {
                    Hero other = e.Other != null ? Hero.Find(e.Other) : null;
                    Hero who = e.Hero != null ? Hero.Find(e.Hero) : null;
                    foreach ((Hero h, Hero spouse) in new[] { (who, other), (other, who) })
                    {
                        Kingdom realm = spouse?.Clan?.Kingdom;
                        if (h == null || realm == null || spouse.Clan != realm.RulingClan || h.Clan == spouse.Clan || h.Clan?.Leader != h || !Eligible(h.Clan)) continue;
                        Add(d, ClaimKinds.Marriage, h, realm, 0.45f, now);
                    }
                    break;
                }
                case WorldEventKind.RebellionRose:
                    ClaimActions.OnNativeRising(d, e, now);
                    break;
            }
        }

        internal static void NoteCrisis(StoryData d, double now, string what)
        {
            if (d.FirstCrisis <= 0 && d.StartHours > 0) d.FirstCrisis = now;
            if (d.LastCrisis > 0 && now - d.LastCrisis < 24) return;   // (one crisis's several events on one day)
            d.LastCrisis = now;
            d.Crises.Add(now);
            Log.Info($"claims: a crisis ({what}), {d.Crises.Count} so far, at play hour {ClaimTargets.PlayHours(now - d.StartHours):F1}");
        }

        // ---------------------------------------------------------------- the pressure

        /// <summary>How badly a realm is doing, from what has really happened: about 0 for a calm realm, 1 for one in serious trouble, more is possible. Each thing is told by the ledger or the campaign's own numbers.</summary>
        private static Dictionary<string, float> StressOfRealms(StoryData d, double now)
        {
            var stress = new Dictionary<string, float>();
            var ledger = new Dictionary<string, float>();
            void AddTo(string id, float x)
            {
                if (id == null) return;
                ledger.TryGetValue(id, out float was);
                ledger[id] = was + x;
            }
            for (int i = d.Entries.Count - 1; i >= 0; i--)
            {
                ChronicleEntry e = d.Entries[i];
                if (now - e.Hours > 21 * 24) break;
                switch (e.Kind)
                {
                    case WorldEventKind.TownTaken: AddTo(e.Kingdom2, 0.2f); AddTo(e.Kingdom, -0.05f); break;
                    case WorldEventKind.ClanDefected: AddTo(e.Kingdom2, 0.15f); break;
                    case WorldEventKind.ClanLeft: AddTo(e.Kingdom, 0.15f); break;
                    case WorldEventKind.SuccessionDecided: AddTo(e.Kingdom, 0.3f); break;
                    case WorldEventKind.RulerDied: AddTo(e.Kingdom, 0.3f); break;
                    case WorldEventKind.RebellionRose: AddTo(e.Kingdom, 0.25f); break;
                }
            }
            foreach (WorldEvent m in d.Minor) if (m.Kind == WorldEventKind.VillageRaided && now - m.Hours < 14 * 24) AddTo((Settlement.Find(m.Settlement ?? "")?.MapFaction as Kingdom)?.StringId, 0.02f);
            int allFiefs = Math.Max(1, Settlement.All.Count(s => s.IsFortification));
            foreach (Kingdom k in Kingdom.All)
            {
                if (k.IsEliminated || k.Leader == null) continue;
                ledger.TryGetValue(k.StringId, out float s);
                if (k.Leader.IsPrisoner) s += 0.5f;
                int foes = k.FactionsAtWarWith.OfType<Kingdom>().Count(x => !x.IsEliminated);
                if (foes >= 2) s += 0.15f * (foes - 1);
                if (foes >= 1)
                {
                    float power = Helpers.FactionHelper.GetPowerRatioToEnemies(k);
                    if (power < 0.7f) s += 0.3f;
                }
                List<Clan> clans = k.Clans.Where(c => c != k.RulingClan && Eligible(c)).ToList();
                if (clans.Count > 0)
                {
                    double rel = clans.Average(c => c.Leader.GetRelation(k.Leader));
                    if (rel < 0) s += (float)Math.Min(0.5, -rel / 50.0);
                }
                foreach (Town t in k.Fiefs)
                {
                    if (!t.IsTown) continue;
                    if (d.Starving.Contains(t.Settlement.StringId)) s += 0.15f;
                    if (t.InRebelliousState) s += 0.08f;
                }
                // Overstretch: a realm holding too much of the map has too many people to keep happy.
                float share = (float)k.Fiefs.Count / allFiefs;
                if (share > 0.3f) s += (share - 0.3f) * 2f;
                stress[k.StringId] = Math.Max(0f, s);
                d.Tension.TryGetValue(k.StringId, out float was);
                d.Tension[k.StringId] = was + (Math.Min(1f, s) * 100f - was) * 0.15f;   // (a slow gauge of the same thing)
            }
            return stress;
        }

        private static void Ripen(StoryData d, Dictionary<string, float> stress, double now)
        {
            float urgency = Urgency(d, now);
            float rate = BattleSettings.WorldStoryRipenPerDay;
            foreach (Claim c in Active(d).ToList())
            {
                Kingdom k = RealmOf(c.Realm);
                if (k == null || k.IsEliminated) { End(d, c, "the realm is gone", now); continue; }
                if (!ClaimActions.StillAlive(d, c, now)) continue;
                if (c.Stage == ClaimStages.Pressed) continue;
                stress.TryGetValue(c.Realm, out float s);
                c.Ripeness = Math.Min(100f, c.Ripeness + rate * (0.35f + s) * (0.5f + c.Strength) * urgency);
                if (c.NotBefore > now) c.Ripeness = Math.Min(c.Ripeness, WhisperAt);
                if (c.Stage == ClaimStages.Latent && c.Ripeness >= WhisperAt)
                {
                    c.Stage = ClaimStages.Whispered;
                    c.StageSince = now;
                    Emit(WorldEventKind.ClaimWhispered, 1, c);
                }
                if (c.Stage == ClaimStages.Whispered || c.Stage == ClaimStages.Declared) ClaimActions.Agitate(d, c);
            }
        }

        internal static void Emit(WorldEventKind kind, int weight, Claim c, string detail = null, Hero other = null, string settlement = null)
        {
            Kingdom k = RealmOf(c.Realm);
            Hero h = Hero.Find(c.Hero ?? "");
            var e = new WorldEvent(kind, weight) { Source = "claims", Detail = detail ?? c.Kind, Party = c.Id.ToString(), Hero = c.Hero, HeroName = c.HeroName, Kingdom = c.Realm, KingdomName = c.RealmName };
            e.WithClan(h?.Clan).WithOther(other ?? k?.Leader).At(NativeWorldEvents.RealmCentre(k));
            if (settlement != null) e.WithSettlement(Settlement.Find(settlement));
            WorldStoryBehavior.Instance?.Emit(e);
        }

        internal static void End(StoryData d, Claim c, string outcome, double now)
        {
            if (c.Stage == ClaimStages.Ended) return;
            c.Stage = ClaimStages.Ended;
            c.Outcome = outcome;
            c.StageSince = now;
            Log.Info($"claims: {c.HeroName}'s {c.Kind} claim on {c.RealmName} is over: {outcome}");
        }

        /// <summary>Whether a claim may step forward today: no more at once than the map can hold, none before the earliest hour.</summary>
        internal static bool MayPress(StoryData d, double now)
        {
            if (ClaimTargets.PlayHours(now - d.StartHours) < ClaimTargets.EarliestCrisisHours) return false;
            if (Pressed(d) >= BattleSettings.WorldStoryPretendersMax) return false;
            return !(d.Stamps.TryGetValue("press", out double next) && now < next);
        }
    }

    /// <summary>
    /// How a lord chooses, for a claim on his realm: what he thinks of the claimant against what he thinks of the ruler, his honour (an oath is an oath), his calculation (he goes with whoever looks
    /// like winning), what he stands to gain (a house with no fief has little to lose), kin, and how badly things are going. It all reads native values, so a lord's mind changes as relations change,
    /// and the player's letters count.
    /// </summary>
    internal static class ClaimSides
    {
        public static float Lean(Clan clan, Hero claimant, Hero ruler, float strength, float stress, float share)
        {
            Hero lord = clan.Leader;
            float lean = (lord.GetRelation(claimant) - lord.GetRelation(ruler)) * 0.5f;
            lean -= lord.GetTraitLevel(DefaultTraits.Honor) * 6f;
            lean += lord.GetTraitLevel(DefaultTraits.Calculating) * (share - 0.3f) * 30f;
            if (clan.Fiefs.Count == 0) lean += 6f;
            if (ruler?.Clan != null && ruler.Clan.Fiefs.Count >= 5) lean += 4f;
            if (lord.Spouse?.Clan == claimant.Clan || lord.Father?.Clan == claimant.Clan || lord.Mother?.Clan == claimant.Clan) lean += 15f;
            if (clan.Culture == claimant.Culture) lean += 2f;
            lean += stress * 12f + strength * 10f;
            return lean;
        }

        /// <summary>The clans of a realm who'd follow this claim today, and the share of its strength they and the claimant make. Native's own stay-until holds a lord who has just sworn.</summary>
        public static List<Clan> Supporters(Kingdom k, Claim c, float stress, out float share)
        {
            Hero claimant = Hero.Find(c.Hero ?? "");
            Hero ruler = k.Leader;
            share = 0f;
            var list = new List<Clan>();
            if (claimant == null || ruler == null) return list;
            float total = Math.Max(1f, k.Clans.Where(x => !x.IsUnderMercenaryService).Sum(x => x.CurrentTotalStrength));
            Clan own = claimant.Clan;
            float have = own != null && own.Kingdom == k && own != k.RulingClan ? own.CurrentTotalStrength : Math.Min(total * 0.04f, 100f);
            float threshold = BattleSettings.WorldStorySideThreshold;
            foreach (Clan clan in k.Clans.Where(x => x != k.RulingClan && x != own && ClaimLayer.Eligible(x) && x.ShouldStayInKingdomUntil.IsPast)
                         .OrderByDescending(x => Lean(x, claimant, ruler, c.Strength, stress, have / total)).ToList())
            {
                if (Lean(clan, claimant, ruler, c.Strength, stress, have / total) < threshold) break;
                list.Add(clan);
                have += clan.CurrentTotalStrength;
            }
            share = Math.Min(1f, have / total);
            return list;
        }
    }
}
