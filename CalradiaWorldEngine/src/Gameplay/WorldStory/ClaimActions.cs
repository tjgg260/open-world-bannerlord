using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>
    /// What a claim does to the world, all by native actions (v1.5.5). Three routes, by what the claimant has: enough of the realm behind them and the throne just changes hands (a coup); some of it
    /// and land, and they leave with their friends and proclaim a realm of their own (secession, a civil war); a town about to go, and a hidden heir leads its rising, which proclaims a realm if it
    /// holds. Then the war is watched daily until it ends one of four ways: the old realm's last lords swear to the new; the new realm's lords go back; a peace that recognises the split; or one
    /// of them has no land and native's own discontinuation ends it. Afterwards small realms may fold into larger ones. Nothing here is copied from any mod.
    /// </summary>
    internal static class ClaimActions
    {
        public const float CoupShare = 0.5f, SecessionShare = 0.12f;
        private const double DeclaredMinDays = 3, PressGapDays = 8, RisingHoldsDays = 5;
        private const int MovedAtOnce = 5;

        private static TextObject Txt(string text, params (string, string)[] vars)
        {
            var t = new TextObject(text);
            foreach ((string k, string v) in vars) t.SetTextVariable(k, v ?? "");
            return t;
        }

        /// <summary>A clan can change sides today: not in a fight, not at a siege.</summary>
        private static bool Free(Clan c) => c.WarPartyComponents.All(w => w.MobileParty?.MapEvent == null && w.MobileParty?.SiegeEvent == null);

        /// <summary>Out of any army of the old realm: an army's members follow its leader, whoever he serves now.</summary>
        private static void OutOfArmies(Clan c)
        {
            foreach (WarPartyComponent w in c.WarPartyComponents.ToList())
            {
                MobileParty p = w.MobileParty;
                if (p?.Army == null) continue;
                if (p.Army.LeaderParty == p) DisbandArmyAction.ApplyByObjectiveFinished(p.Army);
                else p.Army = null;
            }
        }

        /// <summary>Whether the claimant lives; a dead one's claim passes to the next head of the house, or ends. False: it ended today.</summary>
        internal static bool StillAlive(StoryData d, Claim c, double now)
        {
            Hero h = Hero.Find(c.Hero ?? "");
            if (h != null && h.IsAlive) return true;
            Clan house = h?.Clan;
            if (house != null && house != Clan.PlayerClan && house.Leader != null && house.Leader != h && house.Leader.IsAlive && !house.IsEliminated && c.Stage != ClaimStages.Latent)
            {
                c.Hero = house.Leader.StringId;
                c.HeroName = house.Leader.Name?.ToString();
                c.Strength = Math.Max(0.2f, c.Strength - 0.15f);
                c.Ripeness = Math.Min(c.Ripeness, ClaimLayer.DeclareAt - 1f);
                if (c.Stage == ClaimStages.Declared) c.Stage = ClaimStages.Whispered;
                ClaimLayer.Emit(WorldEventKind.ClaimPassed, 1, c);
                return true;
            }
            ClaimLayer.End(d, c, "the claimant is dead", now);
            return false;
        }

        /// <summary>A hidden heir: a real hero, unspawned, who steps out if the claim gets that far (Hero.CharacterStates.NotSpawned keeps them out of the AI until then).</summary>
        internal static void AddHiddenHeir(StoryData d, Kingdom k, double now)
        {
            Settlement town = k.Settlements.Where(s => s.IsTown).OrderBy(s => s.Town.Loyalty).FirstOrDefault();
            CharacterObject template = k.Culture?.RebelliousHeroTemplates?.Count > 0 ? k.Culture.RebelliousHeroTemplates.GetRandomElement() : null;
            if (town == null || template == null) return;
            Hero heir = HeroCreator.CreateSpecialHero(template, town, null, null, MBRandom.RandomInt(19, 34));
            string kind = MBRandom.RandomFloat < 0.5f ? ClaimKinds.Bastard : ClaimKinds.FalseHeir;
            Claim c = ClaimLayer.Add(d, kind, heir, k, kind == ClaimKinds.Bastard ? 0.4f : 0.3f, now);
            if (c == null) return;   // (a hero with no claim stays unspawned and harmless)
            c.RisingClan = null;
        }

        // ---------------------------------------------------------------- coming out in the open

        /// <summary>The ripest claim steps forward: one a day, and only as the map and the clock allow.</summary>
        internal static void Advance(StoryData d, double now)
        {
            Claim declare = ClaimLayer.Active(d).Where(c => c.Stage == ClaimStages.Whispered && c.Ripeness >= ClaimLayer.DeclareAt && c.NotBefore <= now).OrderByDescending(c => c.Ripeness).FirstOrDefault();
            if (declare != null && ClaimLayer.Active(d).Count(c => c.Stage == ClaimStages.Declared) < BattleSettings.WorldStoryPretendersMax + 1 && ClaimTargets.PlayHours(now - d.StartHours) >= ClaimTargets.EarliestCrisisHours * 0.5f)
            {
                declare.Stage = ClaimStages.Declared;
                declare.StageSince = now;
                ClaimLayer.Emit(WorldEventKind.ClaimDeclared, 2, declare);
            }
            // A claim said out loud that nobody acts on loses its moment, and makes room.
            foreach (Claim stale in ClaimLayer.Active(d).Where(c => c.Stage == ClaimStages.Declared && now - c.StageSince > 30 * 24).ToList()) Fizzle(d, stale, "the moment passed", now);
            if (!ClaimLayer.MayPress(d, now)) return;
            foreach (Claim c in ClaimLayer.Active(d).Where(x => x.Stage == ClaimStages.Declared && x.Ripeness >= ClaimLayer.PressAt && now - x.StageSince >= DeclaredMinDays * 24).OrderByDescending(x => x.Ripeness).ToList())
            {
                if (ClaimLayer.Active(d).Any(x => x.Stage == ClaimStages.Pressed && x.Realm == c.Realm)) continue;
                if (Press(d, c, now))
                {
                    d.Stamps["press"] = now + PressGapDays * 24;
                    return;
                }
            }
        }

        /// <summary>The claim tries its route. True when the world changed.</summary>
        internal static bool Press(StoryData d, Claim c, double now)
        {
            Kingdom k = ClaimLayer.RealmOf(c.Realm);
            Hero h = Hero.Find(c.Hero ?? "");
            if (k == null || k.IsEliminated || k.Leader == null || h == null || !h.IsAlive || h.IsPrisoner) return false;
            if (k.Fiefs.Count < 3) { Fizzle(d, c, "too little left of the realm to fight over", now); return false; }
            float stress = d.Tension.TryGetValue(k.StringId, out float t) ? t / 100f : 0f;
            bool hidden = h.IsNotSpawned;
            if (hidden) return Rising(d, c, k, h, now);
            List<Clan> supporters = ClaimSides.Supporters(k, c, stress, out float share);
            Log.Info($"claims: {c.HeroName} presses a {c.Kind} claim on {k.Name}: {supporters.Count} houses behind them, {share:P0} of its strength: {string.Join(", ", supporters.Select(x => x.Name))}");
            bool playerRules = k.Leader == Hero.MainHero;
            if (share >= CoupShare && !playerRules && Eligible(h)) return Coup(d, c, k, h, supporters, now);
            if (share >= SecessionShare && !ClaimLayer.AtCeiling(d) && Secession(d, c, k, h, supporters, now)) return true;
            if (share < SecessionShare) { Fizzle(d, c, "nobody came", now); return false; }
            return false;
        }

        private static bool Eligible(Hero h) => h.Clan != null && h.Clan != Clan.PlayerClan;

        /// <summary>The claim comes to nothing, for now. The ruler remembers.</summary>
        internal static void Fizzle(StoryData d, Claim c, string why, double now)
        {
            Kingdom k = ClaimLayer.RealmOf(c.Realm);
            Hero h = Hero.Find(c.Hero ?? "");
            if (h != null && k?.Leader != null && h != k.Leader && h.IsAlive) ChangeRelationAction.ApplyRelationChangeBetweenHeroes(k.Leader, h, -10, false);
            c.Ripeness = 15f;
            c.Stage = ClaimStages.Latent;
            c.StageSince = now;
            c.NotBefore = now + 14 * 24;
            ClaimLayer.Emit(WorldEventKind.ClaimFailed, 2, c, why);
        }

        /// <summary>Enough of the realm is behind them: the ruling house changes, with no new realm. The old house goes on with a claim of its own.</summary>
        private static bool Coup(StoryData d, Claim c, Kingdom k, Hero h, List<Clan> supporters, double now)
        {
            Hero old = k.Leader;
            Clan oldHouse = k.RulingClan;
            Clan house = HouseOf(d, c, h, k);
            if (house == null) return false;
            if (house.Kingdom != k) { Log.Info($"claims: {c.HeroName}'s house isn't of {k.Name}: no coup"); return false; }
            if (h != house.Leader) ChangeClanLeaderAction.ApplyWithSelectedNewLeader(house, h);
            ChangeRulingClanAction.Apply(k, house);
            if (old != null && old.IsAlive) ChangeRelationAction.ApplyRelationChangeBetweenHeroes(old, h, -30, false);
            c.Route = "coup";
            ClaimLayer.Emit(WorldEventKind.RulerDeposed, 2, c, c.Kind, old);
            ClaimLayer.End(d, c, "took the throne", now);
            if (oldHouse != null && ClaimLayer.Eligible(oldHouse))
            {
                Claim back = ClaimLayer.Add(d, ClaimKinds.Deposed, oldHouse.Leader, k, 0.65f, now);
                if (back != null) back.Ripeness = 30f;
            }
            return true;
        }

        /// <summary>The house the claimant leads: their own if they head it; a head of a house other than the ruler's stands as they are. A cadet of the ruling house founds a new one, as the rising's clans do.</summary>
        private static Clan HouseOf(StoryData d, Claim c, Hero h, Kingdom k)
        {
            if (h.Clan != null && h.Clan.Leader == h && h.Clan != k.RulingClan) return h.Clan;
            if (h.Clan != null && h.Clan != k.RulingClan && h.Clan != Clan.PlayerClan) return h.Clan;
            return FoundCadet(h, k);
        }

        private static Clan FoundCadet(Hero h, Kingdom k)
        {
            Settlement home = h.Clan?.HomeSettlement ?? k.Settlements.FirstOrDefault(s => s.IsTown) ?? k.Settlements.FirstOrDefault();
            if (home == null) return null;
            // Out of the old house, as native moves one who marries away (MarriageAction.HandleClanChangeAfterMarriageForHero).
            MobileParty party = h.PartyBelongedTo;
            if (party != null && (party.MapEvent != null || party.SiegeEvent != null)) return null;
            if (h.GovernorOf != null) ChangeGovernorAction.RemoveGovernorOf(h);
            if (party != null)
            {
                if (party.Army != null)
                {
                    if (party.Army.LeaderParty == party) DisbandArmyAction.ApplyByObjectiveFinished(party.Army);
                    else party.Army = null;
                }
                bool led = party.LeaderHero == h;
                party.MemberRoster.RemoveTroop(h.CharacterObject);
                MakeHeroFugitiveAction.Apply(h);
                if (led && party.IsLordParty) DisbandPartyAction.StartDisband(party);
            }
            string family = h.Name?.ToString() ?? "";
            TextObject name = Txt("{=cwe_ws_house}House of {NAME}", ("NAME", family));
            Clan clan = Clan.CreateClan("cwe_house_" + h.StringId);
            clan.ChangeClanName(name, name);
            clan.Culture = h.Culture ?? k.Culture;
            Banner banner = Banner.CreateRandomClanBanner(h.StringId.GetHashCode());
            clan.Banner = banner;
            clan.Color = banner.GetPrimaryColor();
            clan.Color2 = banner.GetFirstIconColor();
            clan.SetInitialHomeSettlement(home);
            clan.IsNoble = true;
            clan.AddRenown(350f, false);
            clan.Kingdom = k;
            clan.SetLeader(h);
            clan.CalculateMidSettlement();
            CampaignEventDispatcher.Instance.OnClanCreated(clan, false);
            h.ChangeState(Hero.CharacterStates.Active);
            if (h.PartyBelongedTo == null) Helpers.MobilePartyHelper.SpawnLordParty(h, home);
            Log.Info($"claims: {h.Name} founds {clan.Name}, a cadet house of {k.Name}");
            return clan;
        }

        /// <summary>Their friends and their land go with them: a realm of their own, at war with the old one and at peace with its other enemies. KingdomManager fires KingdomCreatedEvent; the source's daily check would catch it if not.</summary>
        internal static bool Secession(StoryData d, Claim c, Kingdom k, Hero h, List<Clan> supporters, double now)
        {
            Clan house = HouseOf(d, c, h, k);
            if (house == null || !Free(house)) return false;
            List<Clan> going = supporters.Where(Free).Take(MovedAtOnce).ToList();
            if (house.Fiefs.Count + going.Sum(x => x.Fiefs.Count) == 0) { Log.Info($"claims: {c.HeroName} has no land to stand on yet"); return false; }
            if (h != house.Leader) ChangeClanLeaderAction.ApplyWithSelectedNewLeader(house, h);
            OutOfArmies(house);
            ChangeKingdomAction.ApplyByLeaveWithRebellionAgainstKingdom(house, false);
            Kingdom realm = Proclaim(d, c, house, k, k.Culture);
            foreach (Clan clan in going)
            {
                OutOfArmies(clan);
                ChangeKingdomAction.ApplyByJoinToKingdomByDefection(clan, k, realm, CampaignTime.DaysFromNow(21f), false);
            }
            if (!k.IsEliminated && !realm.IsEliminated && !realm.IsAtWarWith(k)) DeclareWarAction.ApplyByClaimOnThrone(realm, k);
            c.Route = "secession";
            c.Stage = ClaimStages.Pressed;
            c.StageSince = now;
            c.PressedAt = now;
            c.NewRealm = realm.StringId;
            ClaimLayer.Emit(WorldEventKind.ClaimPressed, 2, c, "secession");
            return true;
        }

        /// <summary>A realm for this house, on the native path. Its name is told by the claim, and it is at war only with the realm it claims.</summary>
        private static Kingdom Proclaim(StoryData d, Claim c, Clan house, Kingdom parent, CultureObject culture)
        {
            string rulerName = house.Leader?.Name?.ToString() ?? "";
            TextObject name = c.Route == "rising" && c.RisingClan != null
                ? Txt("{=cwe_ws_realm_free}Free {TOWN}", ("TOWN", house.HomeSettlement?.Name?.ToString() ?? house.Name?.ToString()))
                : Txt("{=cwe_ws_realm_claim}{OLD} under {RULER}", ("OLD", parent?.InformalName?.ToString() ?? parent?.Name?.ToString()), ("RULER", rulerName));
            Banner banner = Banner.CreateRandomClanBanner(house.StringId.GetHashCode());
            uint c1 = banner.GetPrimaryColor(), c2 = banner.GetFirstIconColor();
            Kingdom realm = Campaign.Current.KingdomManager.CreateKingdom(name, name, culture ?? house.Culture, house, null, null, name, null, "cwe_realm_" + c.Id, banner, c1, c2, c1, c2);
            foreach (IFaction other in realm.FactionsAtWarWith.ToList())
            {
                if (other == parent || other.IsEliminated || Campaign.Current.Models.DiplomacyModel.IsAtConstantWar(realm, other)) continue;
                MakePeaceAction.Apply(realm, other);
                Helpers.FactionHelper.FinishAllRelatedHostileActionsOfFactionToFaction(realm, other);
                Helpers.FactionHelper.FinishAllRelatedHostileActionsOfFactionToFaction(other, realm);
            }
            return realm;
        }

        // ---------------------------------------------------------------- risings

        /// <summary>A hidden heir's agents work on the realm's unhappiest town, which is how it comes to be restive at all.</summary>
        internal static void Agitate(StoryData d, Claim c)
        {
            Hero h = Hero.Find(c.Hero ?? "");
            if (h == null || !h.IsNotSpawned) return;
            Town t = ClaimLayer.RealmOf(c.Realm)?.Fiefs.Where(x => x.IsTown && x.OwnerClan != Clan.PlayerClan).OrderBy(x => x.Loyalty).FirstOrDefault();
            if (t != null) t.Loyalty = Math.Max(0f, t.Loyalty - 1.5f);
        }

        /// <summary>A hidden heir steps out where a town will have them: the native rebellion, and its people find their leader. Without such a town the claim waits.</summary>
        private static bool Rising(StoryData d, Claim c, Kingdom k, Hero h, double now)
        {
            if (ClaimLayer.AtCeiling(d)) return false;
            int restive = Campaign.Current.Models.SettlementLoyaltyModel.RebelliousStateStartLoyaltyThreshold;
            Settlement town = k.Settlements.Where(s => s.IsTown && s.Town.Loyalty <= restive && !s.IsUnderSiege && s.Town.GarrisonParty != null && s.OwnerClan != Clan.PlayerClan && Settlement.CurrentSettlement != s && s.Party.MapEvent == null).OrderBy(s => s.Town.Loyalty).FirstOrDefault();
            if (town == null) return false;
            d.Stamps["expectrising"] = now;
            Campaign.Current.GetCampaignBehavior<RebellionsCampaignBehavior>().StartRebellionEvent(town);
            Clan rebels = town.OwnerClan;
            if (rebels == null || !rebels.IsRebelClan) { Log.Info($"claims: {town.Name}'s rising did not take"); return false; }
            h.ChangeState(Hero.CharacterStates.Active);
            h.Clan = rebels;
            ChangeClanLeaderAction.ApplyWithSelectedNewLeader(rebels, h);
            if (h.PartyBelongedTo == null) Helpers.MobilePartyHelper.SpawnLordParty(h, town);
            h.ChangeHeroGold(20000);
            c.Route = "rising";
            c.Stage = ClaimStages.Pressed;
            c.StageSince = now;
            c.PressedAt = now;
            c.RisingClan = rebels.StringId;
            ClaimLayer.Emit(WorldEventKind.ClaimPressed, 2, c, "rising", null, town.StringId);
            return true;
        }

        /// <summary>A rising native made by itself: sometimes its leader says they're more than a rebel. (Not the one the layer just started.)</summary>
        internal static void OnNativeRising(StoryData d, WorldEvent e, double now)
        {
            if (d.Stamps.TryGetValue("expectrising", out double at) && Math.Abs(now - at) < 1.0) return;
            Hero leader = e.Hero != null ? Hero.Find(e.Hero) : null;
            Kingdom k = ClaimLayer.RealmOf(e.Kingdom);
            Clan rebels = e.Clan != null ? Clan.FindFirst(x => x.StringId == e.Clan) : null;
            if (leader == null || k == null || rebels == null || !rebels.IsRebelClan || MBRandom.RandomFloat > 0.5f) return;
            if (ClaimLayer.Pressed(d) >= BattleSettings.WorldStoryPretendersMax || ClaimLayer.Active(d).Any(x => x.Stage == ClaimStages.Pressed && x.Realm == k.StringId)) return;
            var c = new Claim
            {
                Id = d.NextClaim++, Kind = ClaimKinds.FalseHeir, Hero = leader.StringId, HeroName = leader.Name?.ToString(), Realm = k.StringId, RealmName = k.Name?.ToString(), Strength = 0.3f, Ripeness = ClaimLayer.PressAt,
                Since = now, StageSince = now, PressedAt = now, Route = "rising", Stage = ClaimStages.Pressed, RisingClan = rebels.StringId,
            };
            d.Claims.Add(c);
            ClaimLayer.Emit(WorldEventKind.ClaimDeclared, 2, c);
        }

        /// <summary>Risings that have held long enough proclaim a realm; ones that fell end. Native turns a rebel clan into an ordinary one at 30 days, realm or no realm.</summary>
        internal static void DailyRisings(StoryData d, double now)
        {
            foreach (Claim c in ClaimLayer.Active(d).Where(x => x.Stage == ClaimStages.Pressed && x.Route == "rising" && x.NewRealm == null).ToList())
            {
                Clan rebels = Clan.FindFirst(x => x.StringId == c.RisingClan);
                if (rebels == null || rebels.IsEliminated || rebels.Settlements.Count == 0)
                {
                    ClaimLayer.Emit(WorldEventKind.ClaimLost, 2, c, "rising");
                    ClaimLayer.End(d, c, "the rising fell", now);
                    continue;
                }
                if (now - c.PressedAt < RisingHoldsDays * 24 || ClaimLayer.AtCeiling(d) || rebels.Kingdom != null || !Free(rebels) || rebels.Leader == null) continue;
                Kingdom parent = ClaimLayer.RealmOf(c.Realm);
                Kingdom realm = null;
                ClaimLayer.Step("proclaiming a realm", () => realm = Proclaim(d, c, rebels, parent, rebels.Culture));
                if (realm == null) { c.PressedAt = now; continue; }   // (try again after another hold, not every day)
                c.NewRealm = realm.StringId;
                if (parent != null && !parent.IsEliminated && !realm.IsAtWarWith(parent)) DeclareWarAction.ApplyByClaimOnThrone(realm, parent);
                ClaimLayer.Emit(WorldEventKind.ClaimRealm, 2, c, "rising");
            }
        }

        // ---------------------------------------------------------------- the war

        /// <summary>Each civil war, once a day: lords choosing sides as it goes, and whether it is over.</summary>
        internal static void DailyWars(StoryData d, double now)
        {
            foreach (Claim c in ClaimLayer.Active(d).Where(x => x.Stage == ClaimStages.Pressed && x.NewRealm != null).ToList())
            {
                Kingdom parent = ClaimLayer.RealmOf(c.Realm), realm = ClaimLayer.RealmOf(c.NewRealm);
                if (realm == null || realm.IsEliminated)
                {
                    ClaimLayer.Emit(WorldEventKind.ClaimLost, 2, c, c.Route);
                    ClaimLayer.End(d, c, "their realm fell", now);
                    continue;
                }
                if (parent == null || parent.IsEliminated)
                {
                    ClaimLayer.Emit(WorldEventKind.ClaimWon, 2, c, "survived");
                    ClaimLayer.End(d, c, "outlived the old realm", now);
                    continue;
                }
                if (!realm.IsAtWarWith(parent))
                {
                    ClaimLayer.Emit(WorldEventKind.ClaimSettled, 2, c);
                    ClaimLayer.End(d, c, "peace: the split stands", now);
                    d.Settled[realm.StringId] = now;
                    continue;
                }
                ClaimLayer.Step("the war's sides", () => Rally(d, c, parent, realm, now));
                ClaimLayer.Step("the war's end", () => JudgeWar(d, c, parent, realm, now));
            }
        }

        private static void Rally(StoryData d, Claim c, Kingdom parent, Kingdom realm, double now)
        {
            if (d.Stamps.TryGetValue("rally:" + c.Id, out double next) && now < next) return;
            d.Stamps["rally:" + c.Id] = now + 2 * 24;
            Hero claimant = realm.Leader, ruler = parent.Leader;
            if (claimant == null || ruler == null) return;
            float a = realm.CurrentTotalStrength, b = parent.CurrentTotalStrength;
            float share = a / Math.Max(1f, a + b);
            d.Tension.TryGetValue(parent.StringId, out float t);
            float threshold = BattleSettings.WorldStorySideThreshold;
            Clan join = parent.Clans.Where(x => x != parent.RulingClan && ClaimLayer.Eligible(x) && x.ShouldStayInKingdomUntil.IsPast && Free(x))
                .OrderByDescending(x => ClaimSides.Lean(x, claimant, ruler, c.Strength, t / 100f, share)).FirstOrDefault();
            if (join != null && ClaimSides.Lean(join, claimant, ruler, c.Strength, t / 100f, share) >= threshold)
            {
                OutOfArmies(join);
                ChangeKingdomAction.ApplyByJoinToKingdomByDefection(join, parent, realm, CampaignTime.DaysFromNow(21f));
                return;
            }
            Clan back = realm.Clans.Where(x => x != realm.RulingClan && ClaimLayer.Eligible(x) && x.ShouldStayInKingdomUntil.IsPast && Free(x))
                .OrderBy(x => ClaimSides.Lean(x, claimant, ruler, c.Strength, t / 100f, share)).FirstOrDefault();
            if (back != null && ClaimSides.Lean(back, claimant, ruler, c.Strength, t / 100f, share) < -threshold)
            {
                OutOfArmies(back);
                ChangeKingdomAction.ApplyByJoinToKingdomByDefection(back, realm, parent, CampaignTime.DaysFromNow(21f));
            }
        }

        private static void JudgeWar(StoryData d, Claim c, Kingdom parent, Kingdom realm, double now)
        {
            float a = realm.CurrentTotalStrength, b = parent.CurrentTotalStrength;
            double age = (now - c.PressedAt) / 24.0;
            // The old realm has lost: its last lords swear to the new one, and native ends it when it has no land.
            if (parent.Fiefs.Count <= 1 && a > 2f * b && parent != Clan.PlayerClan.Kingdom && !ClaimLayer.AtFloor())
            {
                foreach (Clan x in parent.Clans.ToList().Where(y => ClaimLayer.Eligible(y) && Free(y)).OrderBy(y => y == parent.RulingClan ? 1 : 0))
                {
                    OutOfArmies(x);
                    ChangeKingdomAction.ApplyByJoinToKingdomByDefection(x, parent, realm, CampaignTime.DaysFromNow(14f));
                }
                ClaimLayer.Emit(WorldEventKind.ClaimWon, 2, c, "merged");
                ClaimLayer.End(d, c, "won: the old realm's lords swore to the new", now);
                return;
            }
            // The rising has lost: its lords go back, and the claimant with them. Native ends the realm when it has no land.
            if (realm.Fiefs.Count <= 1 && b > 3f * a && age >= 10 && realm != Clan.PlayerClan.Kingdom)
            {
                foreach (Clan x in realm.Clans.ToList().Where(y => ClaimLayer.Eligible(y) && Free(y)).OrderBy(y => y == realm.RulingClan ? 1 : 0))
                {
                    OutOfArmies(x);
                    ChangeKingdomAction.ApplyByJoinToKingdomByDefection(x, realm, parent, CampaignTime.DaysFromNow(30f));
                }
                ClaimLayer.Emit(WorldEventKind.ClaimLost, 2, c, "submitted");
                ClaimLayer.End(d, c, "lost: the lords went back", now);
                return;
            }
            // Neither can finish it: peace, and the split stands. A realm of the map, until it folds.
            if (age >= BattleSettings.WorldStoryWarMaxDays && realm.Fiefs.Count >= 1)
            {
                MakePeaceAction.Apply(realm, parent);
                Helpers.FactionHelper.FinishAllRelatedHostileActionsOfFactionToFaction(realm, parent);
                Helpers.FactionHelper.FinishAllRelatedHostileActionsOfFactionToFaction(parent, realm);
            }
        }

        // ---------------------------------------------------------------- limits

        /// <summary>No realm lingers with no land, and small ones fold into larger ones, sooner the more realms there are. Native's end runs when a clan leaves a landless realm (FactionDiscontinuationCampaignBehavior.OnClanChangedKingdom).</summary>
        internal static void Consolidate(StoryData d, double now)
        {
            foreach (Kingdom k in Kingdom.All.Where(x => !x.IsEliminated).ToList())
            {
                if (k == Clan.PlayerClan.Kingdom || k.Fiefs.Count > 0) continue;
                d.Stamps.TryGetValue("landless:" + k.StringId, out double since);
                if (since <= 0) { d.Stamps["landless:" + k.StringId] = now; continue; }
                if (now - since < 3 * 24 || k.Clans.Any(x => !Free(x))) continue;
                Clan first = k.Clans.FirstOrDefault(x => x != k.RulingClan) ?? k.RulingClan;
                if (first == null) continue;
                OutOfArmies(first);
                ChangeKingdomAction.ApplyByLeaveKingdom(first, false);
                Log.Info($"claims: {k.Name} has no land left, and {first.Name} has left it");
                return;   // (one a day; native ended it or the next day does)
            }
            if (ClaimLayer.AtFloor()) return;
            bool crowded = ClaimLayer.AtCeiling(d);
            foreach (Kingdom k in Kingdom.All.Where(x => !x.IsEliminated && x.StringId.StartsWith("cwe_realm_") && x != Clan.PlayerClan.Kingdom && x.Fiefs.Count <= 2).ToList())
            {
                if (ClaimLayer.Active(d).Any(c => c.NewRealm == k.StringId && c.Stage == ClaimStages.Pressed)) continue;
                d.Settled.TryGetValue(k.StringId, out double settled);
                if (settled <= 0 || now - settled < 30 * 24) continue;
                if (k.FactionsAtWarWith.OfType<Kingdom>().Any(x => !x.IsEliminated) || MBRandom.RandomFloat > (crowded ? 0.25f : 0.05f)) continue;
                if (k.Clans.Any(x => !Free(x))) continue;
                Kingdom into = Kingdom.All.Where(x => !x.IsEliminated && x != k && x != Clan.PlayerClan.Kingdom && x.Leader != null && !x.IsAtWarWith(k))
                    .OrderByDescending(x => Campaign.Current.Models.DiplomacyModel.GetScoreOfClanToJoinKingdom(k.RulingClan, x)).FirstOrDefault();
                if (into == null) continue;
                string was = k.Name?.ToString();
                Clan ruling = k.RulingClan;
                var e = new WorldEvent(WorldEventKind.RealmAbsorbed, 2) { Source = "claims", Kingdom2 = k.StringId, Kingdom2Name = was }.WithKingdom(into).WithClan(ruling).WithHero(ruling?.Leader).At(NativeWorldEvents.RealmCentre(k));
                foreach (Clan x in k.Clans.ToList().OrderBy(x => x == k.RulingClan ? 1 : 0))
                {
                    if (!ClaimLayer.Eligible(x)) continue;
                    OutOfArmies(x);
                    ChangeKingdomAction.ApplyByJoinToKingdom(x, into, CampaignTime.DaysFromNow(30f), false);
                }
                WorldStoryBehavior.Instance?.Emit(e);
                return;
            }
        }
    }

    /// <summary>
    /// Rulers can fall from what's going on, and not only from age: wounds from a lost battle, a plot, a sudden illness. The rate is a target in play hours, shared across the map and leaning to realms under
    /// pressure, because a young king is safe from the calendar for the whole of a play. Never the player, and never the player's ruler by plot: nothing here may take the game out from under them.
    /// </summary>
    internal static class RulerFalls
    {
        public static void Daily(StoryData d, Dictionary<string, float> stress, double now)
        {
            CompleteAilments(d, now);
            if (ClaimTargets.PlayHours(now - d.StartHours) < ClaimTargets.EarliestCrisisHours) return;
            float perDay = ClaimTargets.RulerFallsPer100Hours / 100f / Math.Max(0.1f, ClaimTargets.DaysPerPlayHour);
            if (MBRandom.RandomFloat > perDay) return;
            List<Kingdom> realms = Kingdom.All.Where(k => !k.IsEliminated && k.Leader != null && k.Leader != Hero.MainHero && k.Leader.IsAlive && k.Clans.Count >= 2).ToList();
            if (realms.Count == 0) return;
            float total = realms.Sum(k => 0.2f + (stress.TryGetValue(k.StringId, out float s) ? s : 0f));
            float roll = MBRandom.RandomFloat * total;
            Kingdom pick = realms[realms.Count - 1];
            foreach (Kingdom k in realms)
            {
                roll -= 0.2f + (stress.TryGetValue(k.StringId, out float s) ? s : 0f);
                if (roll <= 0f) { pick = k; break; }
            }
            Fall(d, pick, now);
        }

        internal static void Fall(StoryData d, Kingdom k, double now)
        {
            Hero ruler = k.Leader;
            if (ruler == null || ruler == Hero.MainHero) return;
            if (!ruler.CanDie(KillCharacterAction.KillCharacterActionDetail.Murdered)) return;
            Claim plotter = ClaimLayer.Active(d).Where(c => c.Realm == k.StringId && c.Stage != ClaimStages.Latent).OrderByDescending(c => c.Ripeness).FirstOrDefault();
            Hero who = plotter != null ? Hero.Find(plotter.Hero) : null;
            ChronicleEntry lostFight = Chronicle.Last(d, WorldEventKind.TownTaken, x => x.Kingdom2 == k.StringId && now - x.Hours < 14 * 24);
            if (who != null && who.IsAlive && !who.IsNotSpawned && who.GetTraitLevel(TaleWorlds.CampaignSystem.CharacterDevelopment.DefaultTraits.Honor) <= 0 && MBRandom.RandomFloat < 0.5f && k != Clan.PlayerClan.Kingdom)
            {
                WorldStoryBehavior.Instance?.Emit(new WorldEvent(WorldEventKind.RulerPlot, 2) { Source = "claims" }.WithHero(ruler).WithOther(who).WithKingdom(k));
                KillCharacterAction.ApplyByMurder(ruler, null, true);
                return;
            }
            if (lostFight != null && MBRandom.RandomFloat < 0.6f)
            {
                WorldStoryBehavior.Instance?.Emit(new WorldEvent(WorldEventKind.RulerFailing, 2) { Source = "claims", Detail = "wounds" }.WithHero(ruler).WithKingdom(k).WithSettlement(TaleWorlds.CampaignSystem.Settlements.Settlement.Find(lostFight.Settlement ?? "")));
                KillCharacterAction.ApplyByWounds(ruler, true);
                return;
            }
            // An illness, told before it kills: the realm has days to wonder.
            d.Ailing[k.StringId] = now + MBRandom.RandomFloatRanged(2f, 6f) * 24;
            WorldStoryBehavior.Instance?.Emit(new WorldEvent(WorldEventKind.RulerFailing, 2) { Source = "claims", Detail = "illness" }.WithHero(ruler).WithKingdom(k));
        }

        private static void CompleteAilments(StoryData d, double now)
        {
            foreach (string id in d.Ailing.Where(a => a.Value <= now).Select(a => a.Key).ToList())
            {
                d.Ailing.Remove(id);
                Kingdom k = ClaimLayer.RealmOf(id);
                Hero ruler = k?.Leader;
                if (k == null || k.IsEliminated || ruler == null || ruler == Hero.MainHero || !ruler.IsAlive) continue;
                if (MBRandom.RandomFloat < 0.25f)
                {
                    WorldStoryBehavior.Instance?.Emit(new WorldEvent(WorldEventKind.RulerFailing, 1) { Source = "claims", Detail = "recovered" }.WithHero(ruler).WithKingdom(k));
                    continue;
                }
                KillCharacterAction.ApplyByOldAge(ruler, true);
            }
        }
    }
}
