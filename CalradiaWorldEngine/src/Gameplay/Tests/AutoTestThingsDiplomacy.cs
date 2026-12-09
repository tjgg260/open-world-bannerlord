using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using DipEnvoys = CalradiaWorldEngine.Gameplay.Compat.Diplomacy.DiplomacyCompat;
using DipNews = CalradiaWorldEngine.Gameplay.Compat.DiplomacyCompat;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// play:things_diplomacy (R-163 run words; compat_diplomacy, compat_diplomacy_envoys, crier_treaties, diplomacy_news, shown_council_news;
    /// tools/design/COMPAT_DIPLOMACY.md, MOD_SUBMODS_STATUS.md row 3). Launch on MiniHy with Diplomacy 1.5.7, its War Sails patch and their
    /// dependencies (SubModule.xml: Harmony, ButterLib, UIExtenderEx, MBOptionScreen = MCM; Native, SandBoxCore, Sandbox, StoryMode, NavalDLC,
    /// which -Naval loads; the runner always loads Harmony):
    /// <code>run_autotest.ps1 -Naval -Module CalradiaWorldEngineMiniHy -ExtraModules "Bannerlord.Harmony*Bannerlord.ButterLib*Bannerlord.UIExtenderEx*Bannerlord.MBOptionScreen*Bannerlord.Diplomacy*Bannerlord.DiplomacyNavalDLCPatch" -GameArgs "livingnew town_V1 1 play:things_diplomacy realpace"</code>
    /// (Before the first run: run_autotest.ps1 puts every extra named Bannerlord.* before Native, as a library. Diplomacy and its patch are not
    /// libraries and must load after Native, StoryMode and NavalDLC; the runner's split must leave them with the other extras.)
    /// Its off arm, the same load with our Diplomacy parts held at 0 (Diplomacy itself still loaded and plain):
    /// <code>run_autotest.ps1 -Naval -Module CalradiaWorldEngineMiniHy -ExtraModules "(the same)" -GameArgs "livingnew town_V1 1 set:compat_diplomacy=0 set:diplomacy_news=0 play:things_diplomacy_off realpace"</code>
    /// The off arm must fail at the bridge; with Diplomacy's own messenger, an envoy (if any is sent) fails too.
    /// <para>Nothing is forced. The player stands in Sargot at the player's pace (realpace: a campaign day is about 47 real minutes) for up to
    /// four campaign hours, and the word records what the realms did by themselves: wars and peaces (each pair's war state before and
    /// after), Diplomacy's non-aggression pacts (our postfix's count), alliances, council matters (shown_council_news), a clan's faction
    /// (diplomacy_news), and any envoy Diplomacy sent through our couriers. A thing that did not happen in the run is a skip with its
    /// reason (ModWordRules), never a pass. Diplomacy sends a messenger only from the player's own encyclopedia or kingdom screen, so in an
    /// unattended run the envoy check is a skip; it is never sent by the word.</para>
    /// <para>Checks: the bridge (DiplomacyCompat.Loaded, EnvoysOn, PactsOn; diplomacy_news patched); an envoy rides as a party and arrives
    /// (ModWordRules.Envoy); each war, peace and pact made in the run is cried in both realms' towns (ModWordRules.News); news of Sargot's
    /// realm is read by Sargot's crier when a reading hour passes (ModWordRules.ReadAtHome); no menu or pop-up over the world.</para>
    /// </summary>
    public partial class AutoTestPlay
    {
        private IEnumerable<float> ThingsDiplomacy()
        {
            var seen = new OverWorld();
            foreach (float w in Watched(ThingsDiplomacySteps(), seen)) yield return w;
            Record($"over the world in the word: {seen.What}");
            Judge(ModWordRules.Quiet(seen.MenuLooks, seen.Popups, seen.What), "nothing over the world while the realms deal");
        }

        private IEnumerable<float> ThingsDiplomacySteps()
        {
            foreach (string k in new[] { "compat_diplomacy", "diplomacy_news" })
                if (HeldOff.Contains(k)) Pin(k, TurnOn(k));   // (the off arm; launched with set: too, as the patches are made at campaign start)
            bool loaded = DipEnvoys.Loaded;
            bool newsPatched = GameplayHost.Patched.Any(s => s.Contains("RegisterRebelFaction"));
            Record($"Diplomacy loaded {(loaded ? "yes" : "NO")}, compat_diplomacy {BattleSettings.CompatDiplomacy}, envoys switch {BattleSettings.CompatDiplomacyEnvoys} patched {DipEnvoys.EnvoysOn}, " +
                   $"crier_treaties {BattleSettings.CrierTreaties} pacts patched {DipEnvoys.PactsOn}, diplomacy_news {BattleSettings.DiplomacyNews} patched {newsPatched}, " +
                   $"shown_council_news {BattleSettings.ShownCouncilNews}, messengers {BattleSettings.Messengers}");
            Check(loaded && BattleSettings.CompatDiplomacy && DipEnvoys.EnvoysOn && DipEnvoys.PactsOn,
                  "the Diplomacy bridge is up (loaded, compat_diplomacy on, its SendMessenger and pact members patched)");
            Check(loaded && (!DipNews.Loaded || (BattleSettings.DiplomacyNews && newsPatched)), "its civil-war factions are told as news (diplomacy_news patched)");
            if (!loaded) { Record("  (Diplomacy is not loaded: launch with -ExtraModules naming Bannerlord.Diplomacy and its dependencies)"); yield break; }

            SettlementPresence presence = SettlementPresence.Instance;
            Settlement home = Settlement.Find("town_V1");
            Check(presence != null && home != null, $"settlement presence {(presence != null ? "up" : "MISSING")}, Sargot {(home != null ? "found" : "MISSING")}");
            if (presence == null || home == null) yield break;
            Kingdom homeRealm = home.MapFaction as Kingdom;

            // What stands at the start.
            Dictionary<string, bool> wars0 = WarStates();
            var pending0 = new HashSet<Proclamation>(ProclamationsBehavior.Pending);
            int envoys0 = DipEnvoys.Envoys, fallbacks0 = DipEnvoys.Fallbacks, pacts0 = DipEnvoys.Pacts;
            int factions0 = DipNews.Factions, factionFails0 = DipNews.Failed, council0 = ShownInWorldBehavior.CouncilCries, standing0 = ShownInWorldBehavior.StandingCries;
            int readings0 = Crier.Instance?.Readings ?? 0;
            var heard = new List<string>();
            Action<string, string> onHeard = (town, text) => heard.Add($"{town}: {text}");
            Crier.Heard += onHeard;
            var envoyParty = new HashSet<int>();
            var envoyArrived = new HashSet<int>();
            int readingHoursInside = 0;
            try
            {
                // 1. In Sargot, at the player's pace.
                GoHome();
                yield return 3f;
                presence.GateOf(home, out Vec2 centre, out Vec2 _);
                _world.MainAgent.TeleportToPosition(Ground(centre));
                for (int i = 0; i < 40 && presence.Inside != home; i++) yield return 0.5f;
                Check(presence.Inside == home, $"inside Sargot ({presence.LastRefusal})");
                CampaignTime start = CampaignTime.Now;
                double last = start.ToHours;
                var wall = Stopwatch.StartNew();
                var minute = Stopwatch.StartNew();
                while (wall.Elapsed.TotalSeconds < 600 && (CampaignTime.Now - start).ToHours < 4.0)
                {
                    yield return 5f;
                    double now = CampaignTime.Now.ToHours;
                    if (presence.Inside == home) readingHoursInside += ModWordRules.ReadingHoursCrossed(last, now);
                    last = now;
                    LookAtEnvoys(envoyParty, envoyArrived);
                    if (minute.Elapsed.TotalSeconds >= 60)
                    {
                        minute.Restart();
                        Record($"  t+{wall.Elapsed.TotalSeconds:F0} s, campaign +{(CampaignTime.Now - start).ToHours:F1} h: envoys {DipEnvoys.Envoys - envoys0} (fallbacks {DipEnvoys.Fallbacks - fallbacks0}), pacts {DipEnvoys.Pacts - pacts0}, " +
                               $"new proclamations {ProclamationsBehavior.Pending.Count(p => !pending0.Contains(p))}, crier readings {(Crier.Instance?.Readings ?? 0) - readings0}, heard {heard.Count}, inside {(presence.Inside == home ? "Sargot" : presence.Inside?.Name.ToString() ?? "no town")}");
                    }
                }
                Record($"stood {(CampaignTime.Now - start).ToHours:F1} campaign hours in {wall.Elapsed.TotalSeconds:F0} s; reading hours passed in Sargot {readingHoursInside}");
            }
            finally
            {
                Crier.Heard -= onHeard;
            }

            // 2. Envoys: only those Diplomacy itself sent (from the player's screens). Never sent by the word.
            int sent = DipEnvoys.Envoys - envoys0, fallbacks = DipEnvoys.Fallbacks - fallbacks0;
            Record($"envoys: {sent} sent through our couriers, {fallbacks} by Diplomacy's own messenger, {envoyParty.Count} seen riding as a party, {envoyArrived.Count} at the lord; {Couriers.LastReport}");
            Judge(ModWordRules.Envoy(sent, fallbacks, envoyParty.Count, envoyArrived.Count), "an envoy rides as a party in the world and arrives");

            // 3. What the realms made, and whether both realms' towns cried it.
            List<(string A, string B, bool War)> changes = ModWordRules.Changes(wars0, WarStates());
            List<Proclamation> fresh = ProclamationsBehavior.Pending.Where(p => !pending0.Contains(p)).ToList();
            List<(string Realm, string Text)> news = fresh.Select(p => (p.Kingdom?.Name?.ToString() ?? "", p.Text)).ToList();
            foreach ((string realm, string text) in news) Record($"  news for {realm}: \"{text}\"");
            int made = 0, cried = 0;
            foreach ((string a, string b, bool war) in changes)
            {
                string an = RealmName(a), bn = RealmName(b);
                bool both = ModWordRules.CriedInBoth(news, an, bn);
                made++;
                if (both) cried++;
                Record($"  {(war ? "war" : "peace")} between {an} and {bn}: {(both ? "cried in both" : "NOT cried in both")}");
            }
            int pacts = DipEnvoys.Pacts - pacts0;
            int pactCries = news.Count(n => n.Text != null && n.Text.Contains("sworn not to make war"));
            made += pacts;
            cried += Math.Min(pacts, pactCries / 2);
            Record($"  Diplomacy's non-aggression pacts: {pacts} made, {pactCries} cries; alliances cried {news.Count(n => n.Text != null && n.Text.Contains("alliance"))}; " +
                   $"council matters cried {ShownInWorldBehavior.CouncilCries - council0}, standing cries {ShownInWorldBehavior.StandingCries - standing0} (shown_council_news)");
            Judge(ModWordRules.News(made, cried), "wars, peaces and pacts made in the run are cried in both realms");

            int factions = DipNews.Factions - factions0, factionFails = DipNews.Failed - factionFails0;
            if (factions + factionFails > 0) Check(factionFails == 0, $"a clan's faction raised in the run told as news ({factions} told, {factionFails} failed)");
            else Record("  skip a clan's faction told as news: no faction was raised in the run");

            // 4. Spoken: Sargot's crier reads its realm's news at a reading hour while the player is in town.
            int forHome = fresh.Count(p => p.Kingdom == homeRealm);
            int readAtHome = fresh.Count(p => p.Kingdom == homeRealm && p.ReadIn.Contains(home.StringId));
            Record($"crier: {(Crier.Instance?.Readings ?? 0) - readings0} readings in the run, {heard.Count} heard by the player{(heard.Count > 0 ? ": " + string.Join(" / ", heard.Take(4)) : "")}");
            Judge(ModWordRules.ReadAtHome(forHome, readAtHome, readingHoursInside), $"news of {homeRealm?.Name.ToString() ?? "Sargot's realm"} is read by Sargot's crier");
        }

        /// <summary>Every pair of living realms, at war or not.</summary>
        private static Dictionary<string, bool> WarStates()
        {
            var d = new Dictionary<string, bool>();
            List<Kingdom> ks = Kingdom.All.Where(k => k != null && !k.IsEliminated).ToList();
            for (int i = 0; i < ks.Count; i++)
                for (int j = i + 1; j < ks.Count; j++)
                    d[ModWordRules.PairKey(ks[i].StringId, ks[j].StringId)] = ks[i].IsAtWarWith(ks[j]);
            return d;
        }

        private static string RealmName(string id) => Kingdom.All.FirstOrDefault(k => k.StringId == id)?.Name?.ToString() ?? id;

        /// <summary>The player's envoys now: which ride as a party the world has, and which have reached their lord.</summary>
        private static void LookAtEnvoys(HashSet<int> withParty, HashSet<int> arrived)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null) return;
            foreach (Couriers.Errand e in k.Errands)
            {
                if (e.Kind != Couriers.EnvoyKind) continue;
                MobileParty p = e.Party != null ? MobileParty.All.FirstOrDefault(x => x.StringId == e.Party) : null;
                if (p != null && p.IsActive) withParty.Add(e.Id);
                if (e.Arrived > 0) arrived.Add(e.Id);
            }
        }
    }
}
