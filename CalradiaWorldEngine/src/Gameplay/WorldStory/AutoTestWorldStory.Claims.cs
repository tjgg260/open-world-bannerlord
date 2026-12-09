using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    public sealed partial class AutoTestWorldStory
    {
        /// <summary>
        /// story:claims: each thing a claim can do, forced in a new campaign and then checked against the campaign itself: a coup, a secession with a new realm, a peace that recognises it and a fold into a larger realm;
        /// a hidden heir's rising, its realm and its fall; a ruler falling and the throne contested; the rival's steps; the limits; the quests that hang on claims. Whether it happens at the right pace is story:soak's.
        /// </summary>
        private IEnumerable<float> Claims()
        {
            BattleSettings.Override("world_story_claims", "1");
            BattleSettings.Override("world_story_earliest_crisis_hours", "0");
            WorldStoryBehavior story = WorldStoryBehavior.Instance;
            StoryData d = story.Data;
            story.TestDaily();
            double now() => CampaignTime.Now.ToHours;
            int start = ClaimLayer.AliveRealms();
            Check(d.StartHours > 0 && d.Claims.Count > 0, $"claims seeded from who exists: {d.Claims.Count}: {string.Join("; ", d.Claims.Take(8).Select(c => $"{c.HeroName} ({c.Kind}) on {c.RealmName}"))}");
            Check(story.Politics.Name == "claims", $"the claim layer runs the politics (politics: {story.Politics.Name})");

            List<Kingdom> Free() => Kingdom.All.Where(k => !k.IsEliminated && k != Hero.MainHero.MapFaction && k.Leader != null && k.Fiefs.Count >= 3 && k.Clans.Count(ClaimLayer.Eligible) >= 3).OrderByDescending(k => k.Clans.Count).ToList();

            // Steps in the open: whispered, declared; each told.
            Kingdom a = Free().First();
            Clan aClan = a.Clans.Where(c => c != a.RulingClan && ClaimLayer.Eligible(c)).OrderByDescending(c => c.Fiefs.Count).First();
            d.Claims.RemoveAll(c => c.Hero == aClan.Leader.StringId || c.Realm == a.StringId);
            Claim one = ClaimLayer.Add(d, ClaimKinds.Conquest, aClan.Leader, a, 0.5f, now());
            Check(one != null, $"a claim: {one?.HeroName} on {one?.RealmName}");
            yield return 0.5f;
            if (one != null)
            {
                one.Ripeness = ClaimLayer.WhisperAt + 1f;
                story.TestDaily();
                Check(one.Stage != ClaimStages.Latent && d.Entries.Any(x => x.Kind == WorldEventKind.ClaimWhispered && x.Hero == one.Hero), "whispered: " + d.Entries.LastOrDefault(x => x.Kind == WorldEventKind.ClaimWhispered)?.Text);
                one.Stage = ClaimStages.Whispered;
                one.Ripeness = ClaimLayer.DeclareAt + 1f;
                ClaimActions.Advance(d, now());
                story.Drain();
                Check(one.Stage == ClaimStages.Declared && d.Entries.Any(x => x.Kind == WorldEventKind.ClaimDeclared && x.Hero == one.Hero), "declared: " + d.Entries.LastOrDefault(x => x.Kind == WorldEventKind.ClaimDeclared)?.Text);
                Check(story.Politics.Contests().Any(x => x.Id == one.ContestId), "it stands among the contests");
                Check(WorldReach.Mood(d, a.Settlements.First(s => s.IsTown)) != null, "people speak of it: " + WorldReach.Mood(d, a.Settlements.First(s => s.IsTown)));

                // A secession: land and a friend, a new realm, at war with the old only.
                Clan friend = a.Clans.FirstOrDefault(c => c != a.RulingClan && c != aClan && ClaimLayer.Eligible(c) && c.Fiefs.Count > 0) ?? a.Clans.FirstOrDefault(c => c != a.RulingClan && c != aClan && ClaimLayer.Eligible(c));
                int rose = d.Counts.TryGetValue(nameof(WorldEventKind.KingdomRose), out int r0) ? r0 : 0;
                bool sec = ClaimActions.Secession(d, one, a, aClan.Leader, friend != null ? new List<Clan> { friend } : new List<Clan>(), now());
                story.Drain();
                Kingdom realm = ClaimLayer.RealmOf(one.NewRealm);
                Check(sec && realm != null && !realm.IsEliminated, $"secession: {realm?.Name}, ruled by {realm?.Leader?.Name}");
                if (realm != null)
                {
                    Check(realm.Fiefs.Count >= 1 && realm.Clans.Contains(aClan) && realm.Leader == aClan.Leader, $"it holds land ({realm.Fiefs.Count} fiefs, {realm.Clans.Count} houses) under {realm.Leader?.Name}");
                    Check(realm.IsAtWarWith(a), "at war with the realm it claims");
                    Check(!realm.FactionsAtWarWith.OfType<Kingdom>().Any(x => x != a && !x.IsEliminated), $"at war with nobody else: {string.Join(", ", realm.FactionsAtWarWith.OfType<Kingdom>().Select(x => x.Name))}");
                    int rose2 = d.Counts.TryGetValue(nameof(WorldEventKind.KingdomRose), out int r1) ? r1 : 0;
                    Check(rose2 == rose + 1, $"KingdomRose told exactly once ({rose2 - rose})");
                    story.TestDaily();
                    int rose3 = d.Counts.TryGetValue(nameof(WorldEventKind.KingdomRose), out int r2) ? r2 : 0;
                    Check(rose3 == rose2, "and not again by the daily check of realms");

                    // Neither finishes it: a peace, the split stands; then in time it folds into a larger realm, and native ends it when its land has gone.
                    one.PressedAt = now() - BattleSettings.WorldStoryWarMaxDays * 24 - 24;
                    ClaimActions.DailyWars(d, now());
                    ClaimActions.DailyWars(d, now());
                    story.Drain();
                    Check(!realm.IsAtWarWith(a) && one.Stage == ClaimStages.Ended && d.Entries.Any(x => x.Kind == WorldEventKind.ClaimSettled), "the war ran long: peace: " + d.Entries.LastOrDefault(x => x.Kind == WorldEventKind.ClaimSettled)?.Text);
                    yield return 0.5f;
                    d.Settled[realm.StringId] = now() - 60 * 24;
                    if (realm.Fiefs.Count <= 2)
                    {
                        for (int i = 0; i < 400 && !realm.IsEliminated; i++) ClaimActions.Consolidate(d, now());
                        story.Drain();
                        Check(realm.IsEliminated, $"it folded: {d.Entries.LastOrDefault(x => x.Kind == WorldEventKind.RealmAbsorbed)?.Text}; realm eliminated {realm.IsEliminated}");
                    }
                    else Record($"  ({realm.Name} holds {realm.Fiefs.Count} fiefs, too many to fold: not checked)");
                }
            }
            yield return 1f;

            // A coup: nearly everyone leans over; the throne changes hands, and the old house gets a claim.
            Kingdom b = Free().FirstOrDefault(k => k != a);
            if (b != null)
            {
                Clan bClan = b.Clans.Where(c => c != b.RulingClan && ClaimLayer.Eligible(c)).OrderByDescending(c => c.CurrentTotalStrength).First();
                Clan oldRuling = b.RulingClan;
                d.Claims.RemoveAll(c => c.Realm == b.StringId);
                Claim coup = ClaimLayer.Add(d, ClaimKinds.ElectedRival, bClan.Leader, b, 0.8f, now());
                coup.Stage = ClaimStages.Declared;
                coup.Ripeness = 99f;
                BattleSettings.Override("world_story_side_threshold", "-1000");
                bool done = ClaimActions.Press(d, coup, now());
                BattleSettings.Override("world_story_side_threshold", null);
                story.Drain();
                Check(done && b.RulingClan == bClan && coup.Stage == ClaimStages.Ended, $"a coup: {b.Name} ruled by {b.Leader?.Name}: {d.Entries.LastOrDefault(x => x.Kind == WorldEventKind.RulerDeposed)?.Text}");
                Check(d.Claims.Any(c => c.Kind == ClaimKinds.Deposed && c.Realm == b.StringId && c.Stage != ClaimStages.Ended && Hero.Find(c.Hero)?.Clan == oldRuling), $"the old house {oldRuling?.Name} has a claim now");
            }
            yield return 1f;

            // A hidden heir: a real hero not in the world; a restive town; a rising; a realm; its fall.
            Kingdom c3 = Free().FirstOrDefault(k => k != a && k != b && k.Settlements.Any(s => s.IsTown && !s.IsUnderSiege && s.Town.GarrisonParty != null && s != MobileParty.MainParty.CurrentSettlement));
            if (c3 != null)
            {
                d.Claims.RemoveAll(c => c.Realm == c3.StringId);
                ClaimActions.AddHiddenHeir(d, c3, now());
                Claim heir = d.Claims.LastOrDefault(c => c.Realm == c3.StringId);
                Hero h = heir != null ? Hero.Find(heir.Hero) : null;
                Check(h != null && h.IsNotSpawned && h.IsAlive, $"a hidden heir: {h?.Name} ({heir?.Kind}), a real hero, not yet in the world");
                if (heir != null && h != null)
                {
                    story.Emit(new WorldEvent(WorldEventKind.ClaimWhispered, 1) { Source = "claims", Detail = heir.Kind, Party = heir.Id.ToString(), Hero = heir.Hero, HeroName = heir.HeroName, Kingdom = heir.Realm, KingdomName = heir.RealmName }.At(NativeWorldEvents.RealmCentre(c3)));
                    story.Drain();
                    heir.Stage = ClaimStages.Whispered;
                    Opening bo = d.Openings.FirstOrDefault(o => o.Template == ArisingTemplates.Birth && o.Contest == heir.ContestId);
                    Check(bo != null, "a job can arise: a witness to the birth");
                    ArisingQuest q = bo != null ? Take(bo, "birth") : null;
                    d.Openings.RemoveAll(o => o == bo);
                    if (q != null)
                    {
                        float was = heir.Strength;
                        q.WitnessTold();
                        q.BirthTrue();
                        Check(!q.IsOngoing && heir.Strength > was, $"sworn true: the claim stands higher ({was:F2} to {heir.Strength:F2})");
                    }
                    Settlement town = c3.Settlements.Where(s => s.IsTown && !s.IsUnderSiege && s.Town.GarrisonParty != null && s != MobileParty.MainParty.CurrentSettlement).OrderBy(s => s.Town.Loyalty).First();
                    town.Town.Loyalty = 0f;
                    heir.Stage = ClaimStages.Declared;
                    bool rose = ClaimActions.Press(d, heir, now());
                    story.Drain();
                    Check(rose && town.OwnerClan?.IsRebelClan == true && town.OwnerClan.Leader == h && h.IsActive, $"a rising: {town.Name}, {town.OwnerClan?.Name}, led by {town.OwnerClan?.Leader?.Name}, with a party: {h.PartyBelongedTo != null}");
                    Check(d.Entries.Any(x => x.Kind == WorldEventKind.ClaimPressed && x.Hero == heir.Hero), "told: " + d.Entries.LastOrDefault(x => x.Kind == WorldEventKind.ClaimPressed)?.Text);
                    yield return 1f;
                    heir.PressedAt = now() - 10 * 24;
                    ClaimActions.DailyRisings(d, now());
                    story.Drain();
                    Kingdom free = ClaimLayer.RealmOf(heir.NewRealm);
                    Check(free != null && free.Leader == h && free.IsAtWarWith(c3), $"it held: a realm: {free?.Name}");
                    yield return 1f;
                    if (free != null)
                    {
                        Clan rebels = town.OwnerClan;
                        DestroyClanAction.ApplyByFailedRebellion(rebels);
                        yield return 1f;
                        ClaimActions.Consolidate(d, now());
                        for (int i = 0; i < 5 && !free.IsEliminated; i++)
                        {
                            d.Stamps["landless:" + free.StringId] = now() - 96;
                            ClaimActions.Consolidate(d, now());
                        }
                        ClaimActions.DailyWars(d, now());
                        ClaimActions.DailyRisings(d, now());
                        story.Drain();
                        Check(free.IsEliminated, $"its clan destroyed: no realm left with no land ({free.Name} eliminated {free.IsEliminated}, fiefs {free.Fiefs.Count})");
                        Check(heir.Stage == ClaimStages.Ended, $"the claim is over: {heir.Outcome}");
                    }
                }
            }
            yield return 1f;

            // A ruler falls by illness, told first; the throne is contested and the losers have claims.
            Kingdom e = Free().FirstOrDefault(k => k != a && k != b && k != c3);
            if (e != null && e.Clans.Count(ClaimLayer.Eligible) >= 3)
            {
                Hero ruler = e.Leader;
                d.Ailing[e.StringId] = now() - 1;
                int tries = 0;
                while (ruler.IsAlive && tries++ < 30)
                {
                    d.Ailing[e.StringId] = now() - 1;
                    RulerFalls.Daily(d, new Dictionary<string, float>(), now());
                    yield return 0.25f;
                }
                story.Drain();
                Check(!ruler.IsAlive, $"a ruler fell: {ruler.Name}, {d.Entries.LastOrDefault(x => x.Kind == WorldEventKind.RulerDied)?.Text}");
                Check(d.Entries.Any(x => x.Kind == WorldEventKind.SuccessionOpened && x.Kingdom == e.StringId) || e.Leader != ruler, $"the throne is open or passed: {e.Leader?.Name}");
                Check(d.Crises.Count > 0, $"crises so far {d.Crises.Count}, first at play hour {ClaimTargets.PlayHours(d.FirstCrisis - d.StartHours):F1}");
            }
            yield return 1f;

            // The rival rises.
            if (d.Rival == null) { d.Stamps.Remove("rival"); TheRival.Daily(d, now()); }
            Check(d.Rival != null, $"the rival: {d.Rival?.HeroName} of {d.Rival?.ClanName}");
            for (int i = 0; i < 5 && d.Rival != null; i++)
            {
                d.Rival.NextStep = 0;
                TheRival.Daily(d, now());
            }
            story.Drain();
            Check(d.Rival == null || d.Rival.Stage >= 3, $"his rise is told, stage {d.Rival?.Stage}: {string.Join(" / ", d.Entries.Where(x => x.Kind == WorldEventKind.RivalRose).Select(x => x.Text))}");
            yield return 0.5f;

            // The limits: at the ceiling no new realm comes of a press.
            BattleSettings.Override("world_story_realms_extra", "-100");
            Kingdom f = Free().FirstOrDefault();
            if (f != null)
            {
                Clan fClan = f.Clans.Where(c => c != f.RulingClan && ClaimLayer.Eligible(c)).OrderByDescending(c => c.Fiefs.Count).First();
                d.Claims.RemoveAll(c => c.Realm == f.StringId);
                Claim blocked = ClaimLayer.Add(d, ClaimKinds.Conquest, fClan.Leader, f, 0.5f, now());
                if (blocked != null)
                {
                    blocked.Stage = ClaimStages.Declared;
                    blocked.Ripeness = 99f;
                    BattleSettings.Override("world_story_side_threshold", "18");
                    int before = ClaimLayer.AliveRealms();
                    ClaimActions.Press(d, blocked, now());
                    BattleSettings.Override("world_story_side_threshold", null);
                    Check(ClaimLayer.AliveRealms() <= before && blocked.NewRealm == null, $"at the ceiling no new realm ({ClaimLayer.AliveRealms()} realms, was {before})");
                }
            }
            BattleSettings.Override("world_story_realms_extra", null);
            BattleSettings.Override("world_story_earliest_crisis_hours", null);
            story.Drain();
            Check(story.Failures == 0, $"the story caught nothing of its own ({story.Failures})");
            Check(!Kingdom.All.Any(k => !k.IsEliminated && k.Leader == null), "no realm without a ruler");
            Check(!Kingdom.All.Any(k => !k.IsEliminated && k.StringId.StartsWith("cwe_realm_") && k.Fiefs.Count == 0 && k != Hero.MainHero.MapFaction), "no realm of ours with no land");
            Record($"  realms {start} to {ClaimLayer.AliveRealms()}, claims {d.Claims.Count}, active {ClaimLayer.Active(d).Count()}");
            string json = Newtonsoft.Json.JsonConvert.SerializeObject(d);
            StoryData back = Newtonsoft.Json.JsonConvert.DeserializeObject<StoryData>(json);
            Check(back != null && back.Claims.Count == d.Claims.Count, $"claims round-trip as JSON ({json.Length} characters)");
            foreach (ChronicleEntry x in d.Entries) Record($"  {Chronicle.Date(x.Hours)}: {x.Text}");
        }

        /// <summary>The soak's report against the targets. A miss here is a fail only with the claim layer on: it's what the layer is for.</summary>
        private void ClaimTargetsReport(WorldStoryBehavior story, double ran)
        {
            StoryData d = story.Data;
            double hours = ran / ClaimTargets.DaysPerPlayHour;
            Record($"  ----- the targets, at {ClaimTargets.DaysPerPlayHour} campaign days an hour of play: {hours:F0} hours of play -----");
            string When(double h) => h > 0 ? $"play hour {ClaimTargets.PlayHours(h - d.StartHours):F1}" : "never";
            ChronicleEntry whisper = d.Entries.FirstOrDefault(x => x.Kind == WorldEventKind.ClaimWhispered);
            ChronicleEntry declared = d.Entries.FirstOrDefault(x => x.Kind == WorldEventKind.ClaimDeclared);
            ChronicleEntry pressed = d.Entries.FirstOrDefault(x => x.Kind == WorldEventKind.ClaimPressed);
            ChronicleEntry realm = d.Entries.FirstOrDefault(x => x.Kind == WorldEventKind.KingdomRose);
            ChronicleEntry vote = d.Entries.FirstOrDefault(x => x.Kind == WorldEventKind.SuccessionOpened);
            Record($"  first whispered {When(whisper?.Hours ?? 0)}, declared {When(declared?.Hours ?? 0)}, pressed {When(pressed?.Hours ?? 0)}, contested throne {When(vote?.Hours ?? 0)}, new realm {When(realm?.Hours ?? 0)}");
            Record($"  crises {d.Crises.Count}, first {When(d.FirstCrisis)} (target {ClaimTargets.EarliestCrisisHours} to {ClaimTargets.FirstCrisisHours}); {d.Crises.Count / Math.Max(1.0, hours) * 10:F1} per 10 hours of play (target about {10f / ClaimTargets.CrisisGapHours:F1})");
            Record($"  gaps between crises in play hours: {string.Join(", ", d.Crises.Zip(d.Crises.Skip(1), (x, y) => ClaimTargets.PlayHours(y - x).ToString("F0")))}");
            Record($"  claims {d.Claims.Count}: {string.Join(", ", d.Claims.GroupBy(c => c.Kind).Select(g => $"{g.Key} {g.Count()}"))}; outcomes: {string.Join("; ", d.Claims.Where(c => c.Outcome != null).GroupBy(c => c.Outcome).Select(g => $"{g.Key} {g.Count()}"))}");
            int fallen = Count(story, nameof(WorldEventKind.RulerDied));
            Record($"  rulers dead {fallen} ({fallen / Math.Max(1.0, hours) * 100:F1} per 100 hours of play; the falls alone target {ClaimTargets.RulerFallsPer100Hours}); deposed {Count(story, nameof(WorldEventKind.RulerDeposed))}; realms {d.RealmsMin} to {d.RealmsMax}, began {d.RealmsAtStart}; most pretenders at once {d.PretendersMax}");
            Record($"  tension now: {string.Join(", ", d.Tension.OrderByDescending(x => x.Value).Select(x => $"{ClaimLayer.RealmOf(x.Key)?.Name} {x.Value:F0}"))}");
            Record($"  the rival: {(d.Rival != null ? $"{d.Rival.HeroName} of {d.Rival.ClanName}, stage {d.Rival.Stage}" : "none now")}");
            Check(d.FirstCrisis > 0 && ClaimTargets.PlayHours(d.FirstCrisis - d.StartHours) <= ClaimTargets.FirstCrisisHours * 1.25f, $"target: a crisis within the first {ClaimTargets.FirstCrisisHours} hours of play, 25 % grace");
            double rate = d.Crises.Count / Math.Max(1.0, hours) * ClaimTargets.CrisisGapHours;
            Check(hours < ClaimTargets.CrisisGapHours * 3 || (rate > 0.4 && rate < 2.5), $"target: about one crisis per {ClaimTargets.CrisisGapHours} hours of play, within 0.4 to 2.5 times that ({rate:F2})");
            Check(pressed != null || hours < 30, "target: a claim pressed within the run");
            Check(d.PretendersMax <= BattleSettings.WorldStoryPretendersMax, $"limit: pretenders at once {d.PretendersMax}");
            Check(d.RealmsMax <= d.RealmsAtStart + BattleSettings.WorldStoryRealmsExtra, $"limit: realms at most {d.RealmsMax}");
            Check(d.RealmsMin >= Math.Min(d.RealmsAtStart, BattleSettings.WorldStoryRealmsFloor) - 1, $"limit: realms at least {d.RealmsMin} (a native conquest can take one below the floor)");
            Check(!Kingdom.All.Any(k => !k.IsEliminated && k.Fiefs.Count == 0 && k != Hero.MainHero.MapFaction), $"limit: no realm with no land: {string.Join(", ", Kingdom.All.Where(k => !k.IsEliminated && k.Fiefs.Count == 0).Select(k => k.Name))}");
        }
    }
}
