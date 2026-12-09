using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>
    /// "Where are we?" (MAP_UI_DESIGN.md 9.4): someone in the party reckons the position from what they know. The answer
    /// is an estimate e = p + N(0, sigma^2) of the player's true world position p, with
    /// sigma = max(150 m, sigma_skill(Scouting) * f_region(culture, home) * f_time(hours here) * f_fix(km since a fix, road,
    /// a settlement or landmark in sight) * f_light * f_weather); low skill sometimes confuses the place with a lookalike
    /// (2-4 sigma towards it). The words name the best reference near the ESTIMATE (towns, known castles and villages,
    /// the sheet's landmarks, a road), with distance words, a direction whose precision follows sigma, and a hedge. The
    /// estimate also leaves a pencil circle (1.2 sigma) on the traveller sheet. XP once an hour per asker; the same asker
    /// repeats themselves until the party has moved sigma/2 or two hours have passed.
    /// Asked by talking to a companion (a line in the hero hub), with the scout key (H; twice: the men), or from the map.
    /// </summary>
    public static class WhereAreWe
    {
        public sealed class Answer
        {
            public CharacterObject Character;
            public Hero Hero;
            public string Text;
            public Vec2 Truth, Estimate;
            public float Sigma;
            public bool Wrong, Repeated, Exact;
        }

        private sealed class Memory
        {
            public Answer Last;
            public float Hour, XpHour = -99f;
        }

        private static readonly Dictionary<string, Memory> Remembered = new Dictionary<string, Memory>();
        private static Random Rng = new Random();
        public static Answer LastAnswer { get; private set; }
        /// <summary>Tests: answers without the repeat cooldown or randomness of wrong answers (sigma alone).</summary>
        public static bool TestMode;

        /// <summary>Tests: a fixed random sequence (the error statistics are then reproducible).</summary>
        public static void SeedForTests(int seed) => Rng = new Random(seed);

        private static readonly Dictionary<string, string[]> Neighbours = new Dictionary<string, string[]>
        {
            ["empire"] = new[] { "vlandia", "battania", "sturgia", "aserai", "khuzait" },
            ["vlandia"] = new[] { "empire", "battania", "nord" },
            ["battania"] = new[] { "empire", "vlandia", "sturgia", "nord" },
            ["sturgia"] = new[] { "empire", "battania", "khuzait", "nord" },
            ["nord"] = new[] { "sturgia", "vlandia", "battania" },
            ["aserai"] = new[] { "empire", "khuzait" },
            ["khuzait"] = new[] { "empire", "sturgia", "aserai" },
        };

        // ---- who answers ----

        /// <summary>The party's scout, else the companion with the best Scouting, else null (then the men).</summary>
        public static Hero Scout()
        {
            MobileParty mp = MobileParty.MainParty;
            Hero s = mp?.EffectiveScout;
            if (s != null && s != Hero.MainHero) return s;
            return PartyHeroes().OrderByDescending(h => h.GetSkillValue(DefaultSkills.Scouting)).FirstOrDefault();
        }

        public static IEnumerable<Hero> PartyHeroes()
        {
            MobileParty mp = MobileParty.MainParty;
            if (mp?.MemberRoster == null) yield break;
            foreach (TroopRosterElement e in mp.MemberRoster.GetTroopRoster())
                if (e.Character?.HeroObject != null && e.Character.HeroObject != Hero.MainHero) yield return e.Character.HeroObject;
        }

        /// <summary>The best-placed regular troop of the roster (Scouting, then whether this is their country).</summary>
        public static CharacterObject BestTroop(Vec2 at)
        {
            MobileParty mp = MobileParty.MainParty;
            if (mp?.MemberRoster == null) return null;
            Place region = WorldPlaces.RegionOf(at);
            string culture = region?.Settlement?.Culture?.StringId;
            return mp.MemberRoster.GetTroopRoster().Where(e => e.Character != null && !e.Character.IsHero && e.Number > e.WoundedNumber)
                .Select(e => e.Character)
                .OrderByDescending(c => Skill(c, null) + (c.Culture?.StringId == culture ? 60 : 0)).FirstOrDefault();
        }

        private static int Skill(CharacterObject c, Hero h)
        {
            int s = h != null ? h.GetSkillValue(DefaultSkills.Scouting) : c.GetSkillValue(DefaultSkills.Scouting);
            if (h == null && c.Tier >= 4) s = Math.Max(s, 30);
            return s;
        }

        // ---- the model ----

        /// <summary>sigma in metres for an asker at a true position, with its factors (for tests and the log).</summary>
        public static float Sigma(CharacterObject c, Hero h, Vec2 p, out string factors)
        {
            int S = Skill(c, h);
            float sSkill = 2400f * (float)Math.Exp(-S / 140.0);
            Place region = WorldPlaces.RegionOf(p);
            string rc = region?.Settlement?.Culture?.StringId, ac = (h?.Culture ?? c.Culture)?.StringId;
            Settlement home = h?.HomeSettlement ?? h?.BornSettlement;
            float fRegion;
            if (home != null && WorldPlaces.ById.TryGetValue(home.StringId, out Place hp) && (hp.Centre - p).Length < 3900f) fRegion = 0.3f;
            else if (rc != null && rc == ac) fRegion = 0.55f;
            else if (rc != null && ac != null && Neighbours.TryGetValue(ac, out string[] nb) && nb.Contains(rc)) fRegion = 0.9f;
            else fRegion = 1.25f;
            TravelFamiliarityBehavior fam = TravelFamiliarityBehavior.Instance;
            float hours = fam?.RegionHours(h == Hero.MainHero ? "main" : h?.StringId ?? "main", region?.Id) ?? 0f;
            float fTime = Math.Max(0.45f, 1f / (1f + hours / 24f));
            (float road, float off, float since) = fam?.SinceFix ?? (0f, 0f, -1f);
            float fFix = since < 0f ? 2f : 1f + off / 5f + road / 40f;
            float sight = 1f;
            if (WorldPlaces.OnRoad(p)) sight = Math.Min(sight, 0.35f);
            Place near = WorldPlaces.Nearest(p, q => q.Kind != "hideout");
            if (near != null && (near.Centre - p).Length < 2000f) sight = Math.Min(sight, 0.25f);
            if (WorldMapState.Sheet?.Landmarks.Any(l => l.Kind != "sea" && l.Kind != "vague" && (l.Position - p).Length < 3000f) == true) sight = Math.Min(sight, 0.6f);
            fFix *= sight;
            CampaignTime now = CampaignTime.Now;
            float hour = now.CurrentHourInDay;
            MapWeatherModel.WeatherEvent w = WeatherAt(p);
            bool clear = w == MapWeatherModel.WeatherEvent.Clear;
            float fLight = 1f;
            if (now.IsNightTime) fLight = clear && (S >= 100 || ac == "khuzait" || ac == "aserai" || ac == "nord") ? 1.4f : 1.8f;
            else if (Math.Abs(hour - 6f) < 1f || Math.Abs(hour - 20f) < 1f) fLight = 1.3f;
            float fWeather = w switch
            {
                MapWeatherModel.WeatherEvent.LightRain => 1.2f,
                MapWeatherModel.WeatherEvent.HeavyRain => 1.5f,
                MapWeatherModel.WeatherEvent.Snowy => 1.4f,
                MapWeatherModel.WeatherEvent.Blizzard => 2.2f,
                MapWeatherModel.WeatherEvent.Storm => 2.0f,
                _ => 1f,
            };
            float sigma = Math.Max(150f, sSkill * fRegion * fTime * fFix * fLight * fWeather);
            factors = $"S {S}, skill {sSkill:F0} m, region {fRegion:F2} ({rc} vs {ac}), time {fTime:F2} ({hours:F0} h), fix {fFix:F2} " +
                      $"({road:F1} km road, {off:F1} km off, since {since:F1} h), light {fLight:F1}, weather {fWeather:F1} ({w})";
            return sigma;
        }

        private static MapWeatherModel.WeatherEvent WeatherAt(Vec2 p)
        {
            try
            {
                return Campaign.Current.Models.MapWeatherModel.GetWeatherEventInPosition(LivingWorld.SceneToMap(p));
            }
            catch
            {
                return MapWeatherModel.WeatherEvent.Clear;
            }
        }

        private static float Gauss()
        {
            double u1 = 1.0 - Rng.NextDouble(), u2 = Rng.NextDouble();
            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }

        /// <summary>Asks a hero (or a troop type) where the party is. settlementId: the player is in that settlement or one
        /// of its interiors (an exact answer, no circle).</summary>
        public static Answer Ask(CharacterObject c, Hero h, Vec2 p, string settlementId)
        {
            if (c == null) return null;
            string key = h?.StringId ?? c.StringId;
            float now = (float)CampaignTime.Now.ToHours;
            if (!Remembered.TryGetValue(key, out Memory mem)) Remembered[key] = mem = new Memory();
            var a = new Answer { Character = c, Hero = h, Truth = p };
            if (settlementId != null && WorldPlaces.ById.TryGetValue(settlementId, out Place inPlace))
            {
                a.Exact = true;
                a.Estimate = inPlace.Centre;
                a.Sigma = 0f;
                a.Text = Interiors.Interiors.IsInside
                    ? $"In the {InteriorName(Interiors.Interiors.Current?.LocationId)} at {inPlace.Settlement.Name}, captain."
                    : $"In {inPlace.Settlement.Name}, captain.";
                return Finish(a, mem, now, null);
            }
            float sigma = Sigma(c, h, p, out string factors);
            if (!TestMode && mem.Last != null && !mem.Last.Exact && now - mem.Hour < 2f && (p - mem.Last.Truth).Length < mem.Last.Sigma * 0.5f)
            {
                var again = new Answer { Character = c, Hero = h, Truth = p, Estimate = mem.Last.Estimate, Sigma = mem.Last.Sigma, Repeated = true, Text = "As I said: " + Lower(mem.Last.Text) };
                LastAnswer = again;
                return again;
            }
            int S = Skill(c, h);
            Place region = WorldPlaces.RegionOf(p);
            float fRegion = region?.Settlement?.Culture == (h?.Culture ?? c.Culture) ? 0.55f : 1f;
            float pWrong = TestMode ? 0f : Math.Max(0f, Math.Min(0.22f, 0.22f - S / 500f)) * Math.Min(1f, fRegion);
            Vec2 e = p + new Vec2(Gauss(), Gauss()) * sigma;
            if (Rng.NextDouble() < pWrong)
            {
                // A lookalike: another settlement of the same kind and culture within three days.
                Place here = WorldPlaces.Nearest(p, q => q.Kind == "town" || q.Kind == "castle" || q.Kind == "village");
                Place look = here == null ? null : WorldPlaces.All.Where(q => q != here && q.Kind == here.Kind && q.Settlement.Culture == here.Settlement.Culture &&
                                                                             (q.Centre - p).Length < 3 * 3900f).OrderBy(q => Rng.Next()).FirstOrDefault();
                if (look != null)
                {
                    Vec2 dir = (look.Centre - p).Normalized();
                    e = p + dir * sigma * (2f + 2f * (float)Rng.NextDouble());
                    a.Wrong = true;
                }
            }
            a.Estimate = e;
            a.Sigma = sigma;
            a.Text = Words(c, h, e, sigma);
            if (!TestMode) Log.Info($"where are we: {(h?.Name ?? c.Name)} -- sigma {sigma:F0} m ({factors}), error {(e - p).Length:F0} m{(a.Wrong ? " (WRONG: a lookalike)" : "")}: \"{a.Text}\"");
            return Finish(a, mem, now, factors);
        }

        private static Answer Finish(Answer a, Memory mem, float now, string factors)
        {
            mem.Last = a;
            mem.Hour = now;
            LastAnswer = a;
            if (a.Hero != null && a.Hero != Hero.MainHero && now - mem.XpHour >= 1f)
            {
                mem.XpHour = now;
                a.Hero.AddSkillXp(DefaultSkills.Scouting, (a.Exact ? 5f : 25f) + (!a.Exact && (a.Estimate - a.Truth).Length < a.Sigma ? 25f : 0f));
            }
            if (!a.Exact) TravelFamiliarityBehavior.Instance?.AddCircle(a.Estimate, 1.2f * a.Sigma, (a.Hero?.Name ?? a.Character.Name).ToString());
            return a;
        }

        private static string InteriorName(string location) =>
            location == "lordshall" ? "lord's hall" : location == "prison" ? "dungeon" : location?.StartsWith("house_") == true ? "house" : location ?? "hall";

        private static string Lower(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);

        // ---- words ----

        private static readonly string[] Eight = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
        private static readonly string[] Four = { "north", "east", "south", "west" };

        /// <summary>The estimate in the asker's words: the best reference near it, distance words, direction, hedge.</summary>
        public static string Words(CharacterObject c, Hero h, Vec2 e, float sigma)
        {
            string ac = (h?.Culture ?? c.Culture)?.StringId;
            TravelFamiliarityBehavior fam = TravelFamiliarityBehavior.Instance;
            // Candidates: every town; castles and villages of the asker's own culture or visited; the sheet's landmarks.
            var refs = new List<(string Name, Vec2 At, float Salience)>();
            foreach (Place q in WorldPlaces.All)
            {
                if (q.Kind == "hideout") continue;
                bool known = q.Kind == "town" || q.Settlement.Culture?.StringId == ac || (fam?.Visits(q.Id) ?? 0) > 0;
                if (!known) continue;
                refs.Add((q.Settlement.Name.ToString(), q.Centre, q.Kind == "town" ? 3f : q.Kind == "castle" ? 2f : 1f));
            }
            if (WorldMapState.Sheet != null)
                foreach (MapLandmark l in WorldMapState.Sheet.Landmarks.Where(l => l.Kind != "sea" && l.Kind != "vague"))
                    refs.Add((l.Name, l.Position, 1.5f));
            const float maxM = 1.5f * 3900f;
            var best = refs.Where(r => (r.At - e).Length < maxM).OrderByDescending(r => r.Salience / Math.Max(300f, (r.At - e).Length)).FirstOrDefault();
            if (best.Name == null) best = refs.OrderBy(r => (r.At - e).Length).FirstOrDefault();
            if (best.Name == null) return "I couldn't say, captain.";
            Vec2 off = e - best.At;
            float d = off.Length;
            string dist = d < 600f ? "within sight of" : d < 1500f ? "an hour or two" : d < 2500f ? "half a day" : "a day";
            string where;
            if (d < 600f) where = $"within sight of {best.Name}";
            else
            {
                double bearing = (Math.Atan2(off.x, off.y) * 180.0 / Math.PI + 360.0) % 360.0;
                string dir = sigma < d / 2f ? Eight[(int)Math.Round(bearing / 45.0) % 8] : sigma < d ? Four[(int)Math.Round(bearing / 90.0) % 4] : null;
                where = dir == null ? $"near {best.Name}" : $"{dist} {dir} of {best.Name}";
            }
            if (WorldPlaces.OnRoad(e) && d >= 600f) where += ", on the road";
            string voice = ac == "khuzait" && !CampaignTime.Now.IsNightTime ? "By the sun's height, " :
                           (ac == "aserai" || ac == "khuzait") && CampaignTime.Now.IsNightTime ? "By the stars, " : ac == "nord" ? "From the lie of the land, " : "";
            // The hedge carries the doubt; "where" never says "somewhere" itself (no "somewhere around somewhere near").
            string text = sigma < 400f ? $"I'd swear we're {where}." : sigma < 1200f ? $"I reckon we're {where}." : $"Somewhere {where}, but don't hold me to it.";
            return voice.Length > 0 ? voice + Lower(text) : text;
        }

        /// <summary>Shows an answer as quick information with the asker's portrait.</summary>
        public static void Say(Answer a)
        {
            if (a == null) return;
            MBInformationManager.AddQuickInformation(new TextObject("{=!}" + a.Text), 1500, a.Character);
        }

        // ---- the conversation line (companions, in the hero hub) ----

        public static void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddPlayerLine("cwe_where_are_we", "hero_main_options", "cwe_where_answer", "{=!}Where do you reckon we are?", CanAskInTalk, null, 105);
            starter.AddDialogLine("cwe_where_answer_line", "cwe_where_answer", "hero_main_options", "{=!}{CWE_WHERE_ANSWER}", AnswerInTalk, null);
        }

        private static bool CanAskInTalk()
        {
            Hero h = Hero.OneToOneConversationHero;
            return Context.OpenWorldCampaignContext.Current != null && h != null && h.PartyBelongedTo == MobileParty.MainParty && h != Hero.MainHero;
        }

        private static bool AnswerInTalk()
        {
            Hero h = Hero.OneToOneConversationHero;
            if (h == null) return false;
            Answer a = Ask(h.CharacterObject, h, WorldMapView.PlayerWorldPosition(), WorldMapView.PlayerSettlementId());
            MBTextManager.SetTextVariable("CWE_WHERE_ANSWER", a?.Text ?? "I couldn't say.");
            return true;
        }
    }
}
