using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Interiors;
using CalradiaWorldEngine.Gameplay.Settlements;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.People
{
    /// <summary>
    /// "livingnew town_EN1 1 people:&lt;features&gt;" (comma-separated, or "all"): people, tavern, lord, prison, trade, smith,
    /// recruit, quest; "town" = the combined visit (tavern keeper, a merchant, a notable's recruits, the lord). Driven from
    /// the application tick (GameplayHost) so it goes on while native screens are over the world. Each feature records
    /// PASS / FAIL; the run ends with "AUTOTEST DONE". A new campaign, never saved.
    /// </summary>
    public partial class AutoTestPeople
    {
        public static AutoTestPeople Current { get; private set; }

        public static bool Requested => AutoTest.Enabled && AutoTest.Arguments.Any(a => a.StartsWith("people:"));

        private static readonly string[] All = { "people", "tavern", "lord", "prison", "trade", "smith", "recruit", "quest", "companion", "mercenary", "ransom", "workshop", "caravan" };

        private readonly Mission _world;
        private readonly List<string> _features;
        private readonly List<string> _results = new List<string>();
        private readonly Dictionary<string, bool> _verdicts = new Dictionary<string, bool>();
        private IEnumerator<float> _script;
        private float _t, _waitUntil;
        private string _feature;
        private bool _failed;
        private Settlement _town;

        public static void Create(Mission world)
        {
            if (!Requested || Current != null) return;
            Current = new AutoTestPeople(world);
            // The test's hero walks (native doors refuse riders; fading a horse leaves the rider mounted): no horse in the
            // equipment before the player spawns (OpenWorldPlayer.AfterStart). A new, never-saved campaign.
            foreach (Equipment eq in new[] { Hero.MainHero?.BattleEquipment, Hero.MainHero?.CivilianEquipment })
            {
                if (eq == null) continue;
                eq[EquipmentIndex.Horse] = EquipmentElement.Invalid;
                eq[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
            }
        }

        private AutoTestPeople(Mission world)
        {
            _world = world;
            string arg = AutoTest.Arguments.First(a => a.StartsWith("people:")).Substring(7);
            _features = arg == "all" || arg.Length == 0 ? All.ToList()
                : arg == "town" ? new List<string> { "people", "tavern", "trade", "recruit", "lord" }
                : arg.Split(',').Select(f => f.Trim()).Where(f => f.Length > 0).ToList();
            _script = Run().GetEnumerator();
            Record($"people test: {string.Join(", ", _features)} on {world.SceneName}");
        }

        // Frame times by the wall clock (the engine's dt is clamped to 67 ms), collected while _collectMs is set.
        private readonly List<float> _frameMs = new List<float>();
        private readonly System.Diagnostics.Stopwatch _wall = System.Diagnostics.Stopwatch.StartNew();
        private long _lastTickAt = -1;
        private bool _collectMs;

        /// <summary>Starts or ends frame collection; ends with a one-line summary (frames, avg, p50, p95, worst).</summary>
        private string FrameStats(bool start)
        {
            if (start) { _frameMs.Clear(); _collectMs = true; return ""; }
            _collectMs = false;
            List<float> f = _frameMs.OrderBy(x => x).ToList();
            return f.Count == 0 ? "no frames" : $"{f.Count} frames, avg {f.Average():F1} ms, p50 {f[f.Count / 2]:F1}, p95 {f[Math.Min(f.Count - 1, f.Count * 95 / 100)]:F1}, worst {f[f.Count - 1]:F0}";
        }

        public void Tick(float dt)
        {
            long nowTicks = _wall.ElapsedMilliseconds;
            if (_collectMs && _lastTickAt >= 0) _frameMs.Add(nowTicks - _lastTickAt);
            _lastTickAt = nowTicks;
            if (_script == null) return;
            _t += dt;
            if (_t < _waitUntil) return;
            HangSampler.Arm();
            HangSampler.Beat("people test");
            bool more;
            try
            {
                more = _script.MoveNext();
            }
            catch (Exception e)
            {
                Fail($"{_feature}: exception {e.GetType().Name}: {e.Message} at {e.StackTrace?.Replace("\r", "").Replace("\n", " | ")}");
                _verdicts[_feature ?? "?"] = false;
                int next = _features.IndexOf(_feature) + 1;
                _features.RemoveRange(0, Math.Max(0, Math.Min(next, _features.Count)));
                _script = Run().GetEnumerator();
                _waitUntil = _t + 2f;
                return;
            }
            if (!more) { _script = null; return; }
            _waitUntil = _t + _script.Current;
        }

        private IEnumerable<float> Run()
        {
            while (_world.MainAgent == null || OpenWorldCampaignContext.Current == null || _world.CurrentTime < 30f) yield return 1f;
            MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(60f));
            _town = _town ?? Settlement.Find(AutoTest.Arguments.Length > 0 ? AutoTest.Arguments[0] : "town_EN1");
            foreach (string f in _features.ToList())
            {
                foreach (float w in Quiet()) yield return w;
                _feature = f;
                _failed = false;
                Record($"--- {f} (t={_t:F0}s, campaign {CampaignTime.Now})");
                IEnumerable<float> steps;
                switch (f)
                {
                    case "people": steps = PeopleStep(); break;
                    case "tavern": steps = InteriorTalk("tavern", p => p.Character.Character.Occupation == Occupation.Tavernkeeper, "tavern keeper", true); break;
                    case "lord": steps = InteriorTalk("lordshall", p => p.Character.Character.IsHero && !p.Character.Character.HeroObject.IsNotable && !p.Character.Character.HeroObject.IsPrisoner, "lord", false); break;
                    case "prison": steps = InteriorTalk("prison", p => p.Character.Character.IsHero && p.Character.Character.HeroObject.IsPrisoner, "prisoner", false); break;
                    case "trade": steps = Trade(); break;
                    case "smith": steps = Smith(); break;
                    case "recruit": steps = Recruit(); break;
                    case "quest": steps = Quest(); break;
                    // Vanilla completeness (the audit): the tavern's deals, by native's own lines.
                    case "companion": steps = TavernDeal("wanderer", p => p.Character.Character.IsHero && p.Character.Character.HeroObject.IsWanderer && p.Character.Character.HeroObject.Clan == null,
                        o => o.Id == "main_option_faction_hire" || o.Id == "player_companion_hire_response_1", 2,
                        x => x.Character.Character.HeroObject.Clan == Clan.PlayerClan, "joins the clan"); break;
                    case "mercenary": steps = TavernDeal("mercenary", p => !p.Character.Character.IsHero && (p.Character.Character.Occupation == Occupation.Mercenary || p.Character.Character.Occupation == Occupation.CaravanGuard),
                        o => o.Id == "mercenary_recruit_accept" || o.Id == "mercenary_recruit_accept_some", 1, null, "hired"); break;
                    case "workshop": steps = BuyWorkshop(); break;
                    case "caravan": steps = FormCaravan(); break;
                    case "ransom": steps = TavernDeal("ransom broker", p => p.Character.Character.Occupation == Occupation.RansomBroker,
                        o => o.Id == "ransom_broker_talk_player_1", 1, null, "the ransom screen"); break;
                    case "playtest2": steps = Playtest2(); break;   // the round 2 people and interiors findings (not in "all")
                    case "behaviours": steps = Behaviours(); break; // native daily behaviours outdoors, across cultures (not in "all")
                    case "indoors": steps = Indoors(); break;       // the whole-map indoor spot-check (not in "all")
                    case "outdoors": steps = Outdoors(); break;     // the whole-map spot-check outdoors: a town of each culture, a castle, a village (not in "all")
                    case "voices": steps = VoicesStep(); break;     // our synthetic voices with lip sync in the town's people (AutoTestPeopleVoices; set:voice_lines=1; not in "all")
                    case "ambient": steps = AmbientStep(); break;   // R-94 ambient talk, unforced: a walk through the town (AutoTestPeopleAmbient; set:voice_lines=1 set:ambient_talk=1; not in "all")
                    default: Fail($"unknown feature {f}"); steps = Enumerable.Empty<float>(); break;
                }
                foreach (float w in steps) yield return w;
                _verdicts[f] = !_failed;
                Record($"{(_failed ? "FAIL" : "PASS")} {f}");
                yield return 2f;
            }
            Record($"summary: {string.Join(", ", _verdicts.Select(kv => $"{kv.Key} {(kv.Value ? "PASS" : "FAIL")}"))}; people spawned {SettlementPeople.Instance?.Spawned}, " +
                   $"removed {SettlementPeople.Instance?.Removed}, no spot {SettlementPeople.Instance?.NoSpot}");
            Record(_verdicts.Count > 0 && _verdicts.Values.All(v => v) ? "PEOPLE PASS" : "PEOPLE FAIL");
            foreach (float w in DeleteTestSaves(Record)) yield return w;
            Record("AUTOTEST DONE");
            Patches.GameplayPatches.AllowEndOpenWorld = true;   // leaving the game ends the world
            Utilities.QuitGame();
        }

        // ---- steps ---------------------------------------------------------------------------------------------------

        /// <summary>Into the town: the visit starts, its locations fill and the centre's cast stands at its spots.</summary>
        private IEnumerable<float> PeopleStep()
        {
            foreach (float w in IntoTown()) yield return w;
            if (_failed) yield break;
            SettlementPeople people = SettlementPeople.Instance;
            for (int i = 0; i < 90 && (people.Spawned == 0 || people.People.Count(p => p.Location == "center" && p.Agent != null) < 3); i++) yield return 1f;
            yield return 3f;
            Record($"  locations: {people.LastReport}");
            // The spot table against the world: the whole-map bake keeps the spawn prefabs' root tags (not their usable
            // scripts), so the tagged entities of the streamed town should sit where the table puts its spots.
            Vec2 c = _world.GetMissionBehavior<NativeSettlementLoader>()?.Centre(_town.StringId) ?? Vec2.Invalid;
            var table = people.CentreSpots(_town.StringId).ToList();
            foreach (string tag in new[] { "sp_notable_merchant", "sp_merchant", "sp_guard", "sp_weaponsmith", "sp_shop_seller", "npc_common" })
            {
                var world = c.IsValid ? _world.Scene.FindEntitiesWithTag(tag).Where(e => (e.GlobalPosition.AsVec2 - c).Length < 500f).Select(e => e.GlobalPosition).ToList() : new List<Vec3>();
                var mine = table.Where(t => t.Tags.Contains(tag)).Select(t => t.Position).ToList();
                int matched = mine.Count(p => world.Any(w => (w - p).Length < 1.0f));
                Record($"  spots '{tag}': table {mine.Count}, tagged world entities {world.Count}, table spots on a world entity {matched}");
            }
            var centre = people.People.Where(p => p.Location == "center").ToList();
            Record($"  centre: {centre.Count(p => p.Agent != null)} agents of {centre.Count} characters -- {Census(centre)}");
            Check(centre.Count(p => p.Agent != null) >= 3, "the centre's cast stands in the town");
            Check(centre.Any(p => p.Agent != null && p.Character.Character.IsHero && p.Character.Character.HeroObject.IsNotable), "a notable is among them");
            Agent near = centre.Where(p => p.Agent != null).Select(p => p.Agent).OrderBy(a => (a.Position - _world.MainAgent.Position).LengthSquared).FirstOrDefault();
            if (near != null)
            {
                var face = PathFaceRecord.NullFaceRecord;
                _world.Scene.GetNavMeshFaceIndex(ref face, near.Position + new Vec3(0f, 0f, 0.3f), true);
                Check(face.IsValid(), $"{near.Name} stands on the navmesh at ({near.Position.x:F0},{near.Position.y:F0},{near.Position.z:F1})");
            }
        }

        /// <summary>Into an interior through its door; someone of the cast there; talk to them if wanted.</summary>
        private IEnumerable<float> InteriorTalk(string location, Func<SettlementPeople.Person, bool> who, string what, bool required)
        {
            foreach (float w in IntoTown()) yield return w;
            if (_failed) yield break;
            for (int i = 0; i < 180 && !Interiors.Interiors.IsReady(_town.StringId, location); i++) yield return 1f;
            if (!Interiors.Interiors.IsReady(_town.StringId, location)) { Fail($"  {location} not loaded"); yield break; }
            foreach (float w in ToDoor(location)) yield return w;
            if (!UseDoor(location)) { Fail($"  the {location} door did not take the player in"); yield break; }
            for (int i = 0; i < 20 && !Interiors.Interiors.IsInside; i++) yield return 0.5f;
            for (int i = 0; i < 10 && CampaignMission.Current?.Location?.StringId != location; i++) yield return 0.2f;   // set on the next mission tick
            Check(Interiors.Interiors.IsInside && CampaignMission.Current?.Location?.StringId == location, $"inside the {location}, campaign location {CampaignMission.Current?.Location?.StringId}");
            SettlementPeople people = SettlementPeople.Instance;
            for (int i = 0; i < 20 && people.People.Count(p => p.Location == location && p.Agent != null) == 0; i++) yield return 1f;
            yield return 2f;
            var here = people.People.Where(p => p.Location == location).ToList();
            Record($"  {location}: {here.Count(p => p.Agent != null)} agents of {here.Count} characters -- {Census(here)}");
            SettlementPeople.Person target = here.FirstOrDefault(p => p.Agent != null && who(p));
            if (target == null)
            {
                if (required) Fail($"  no {what} in the {location}");
                else Record($"  no {what} in the {location} now (nothing to talk to)");
            }
            else
            {
                foreach (float w in TalkTo(target.Agent, what, null)) yield return w;
            }
            foreach (float w in Leave()) yield return w;
        }

        /// <summary>A deal in the tavern by native's own lines (the audit's probes): a wanderer hired, the tavern's
        /// mercenaries hired, prisoners sold to the ransom broker (its party screen over the world).</summary>
        private IEnumerable<float> TavernDeal(string what, Func<SettlementPeople.Person, bool> who, Func<ConversationSentenceOption, bool> prefer, int maxPrefer,
                                              Func<SettlementPeople.Person, bool> done, string doneWhat)
        {
            if (Hero.MainHero.Gold < 20000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 20000 - Hero.MainHero.Gold, true);
            if (what == "ransom broker")
            {
                CharacterObject looter = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<CharacterObject>("looter");
                if (looter != null && MobileParty.MainParty.PrisonRoster.TotalManCount < 3) MobileParty.MainParty.PrisonRoster.AddToCounts(looter, 3);
            }
            if (what == "wanderer" && _town != null && !Hero.AllAliveHeroes.Any(h => h.IsWanderer && h.Clan == null && h.CurrentSettlement == _town))
            {
                // Native's wanderers drift between towns' taverns; none in this one today (run 20261021_114800). One is
                // brought here for the test, as native moves them (EnterSettlementAction for the character only).
                Hero drifter = Hero.AllAliveHeroes.FirstOrDefault(h => h.IsWanderer && h.Clan == null && !h.IsPrisoner && h.PartyBelongedTo == null && h.CurrentSettlement != null);
                if (drifter != null)
                {
                    TaleWorlds.CampaignSystem.Actions.EnterSettlementAction.ApplyForCharacterOnly(drifter, _town);
                    Record($"  {drifter.Name} brought to {_town.Name} for the test (in {drifter.CurrentSettlement?.Name})");
                }
            }
            foreach (float w in IntoTown()) yield return w;
            if (_failed) yield break;
            for (int i = 0; i < 180 && !Interiors.Interiors.IsReady(_town.StringId, "tavern"); i++) yield return 1f;
            if (!Interiors.Interiors.IsReady(_town.StringId, "tavern")) { Fail("  tavern not loaded"); yield break; }
            foreach (float w in ToDoor("tavern")) yield return w;
            if (!UseDoor("tavern")) { Fail("  the tavern door did not take the player in"); yield break; }
            for (int i = 0; i < 20 && !Interiors.Interiors.IsInside; i++) yield return 0.5f;
            SettlementPeople people = SettlementPeople.Instance;
            for (int i = 0; i < 20 && people.People.Count(p => p.Location == "tavern" && p.Agent != null) == 0; i++) yield return 1f;
            yield return 2f;
            var here = people.People.Where(p => p.Location == "tavern").ToList();
            SettlementPeople.Person target = here.FirstOrDefault(p => p.Agent != null && who(p));
            Record($"  tavern: {Census(here)}");
            if (target == null) { Fail($"  no {what} in {_town.Name}'s tavern"); foreach (float w in Leave()) yield return w; yield break; }
            int men = MobileParty.MainParty.MemberRoster.TotalManCount, gold = Hero.MainHero.Gold;
            GameStateManager gsm = Game.Current.GameStateManager;
            bool screen = false;
            foreach (float w in TalkTo(target.Agent, what, prefer, maxPrefer))
            {
                // The deal's screen is up: the talk under it is not driven on (run 20261021_141742 went on 50 steps
                // beneath the ransom broker's screen, which then would not close).
                if (gsm.ActiveState is PartyState) { screen = true; break; }
                yield return w;
            }
            for (int i = 0; i < 10 && !screen; i++) { if (gsm.ActiveState is PartyState) screen = true; else yield return 0.5f; }
            if (what == "ransom broker")
            {
                Check(screen, $"the ransom broker's screen over the world ({gsm.ActiveState?.GetType().Name})");
                if (gsm.ActiveState is PartyState) { yield return 1f; PartyScreenHelper.CloseScreen(true, true); }   // (closed as Cancel: nothing sold)
                for (int i = 0; i < 6 && Campaign.Current.ConversationManager.IsConversationInProgress; i++)
                {
                    var cm = Campaign.Current.ConversationManager;
                    if ((cm.CurOptions?.Count ?? 0) == 0) cm.ContinueConversation(); else cm.DoOption(cm.CurOptions.Count - 1);
                    yield return 0.7f;
                }
                if (Campaign.Current.ConversationManager.IsConversationInProgress) Campaign.Current.ConversationManager.EndConversation();
                for (int i = 0; i < 10 && !WorldRunning(); i++) yield return 0.5f;
            }
            else if (done != null) Check(done(target), $"the {what} {doneWhat}: {target.Character.Character.Name} (gold {gold} -> {Hero.MainHero.Gold})");
            else Check(MobileParty.MainParty.MemberRoster.TotalManCount > men, $"the {what}s {doneWhat}: the party {men} -> {MobileParty.MainParty.MemberRoster.TotalManCount} men (gold {gold} -> {Hero.MainHero.Gold})");
            Check(WorldRunning(), "back in the world");
            foreach (float w in Leave()) yield return w;
        }

        /// <summary>A workshop bought from the notable who owns it, by native's own lines (the audit's probe).</summary>
        private IEnumerable<float> BuyWorkshop()
        {
            if (Hero.MainHero.Gold < 40000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 40000 - Hero.MainHero.Gold, true);
            foreach (float w in IntoTown()) yield return w;
            if (_failed) yield break;
            SettlementPeople.Person owner = null;
            for (int i = 0; i < 60 && owner == null; i++)
            {
                // Native sells only a workshop of a shown type, by a notable in the town (workshop_notable_owner_begin's
                // conditions; run 20261021_114800 picked an owner of a hidden one).
                owner = SettlementPeople.Instance.People.FirstOrDefault(p => p.Agent != null && p.Character.Character.IsHero && p.Character.Character.HeroObject.IsNotable &&
                    p.Character.Character.HeroObject.CurrentSettlement == _town &&
                    p.Character.Character.HeroObject.OwnedWorkshops.Any(x => x.Settlement == _town && !x.WorkshopType.IsHidden));
                if (owner == null) yield return 1f;
            }
            if (owner == null) { Fail($"  no workshop owner standing in {_town.Name} ({Census(SettlementPeople.Instance.People.ToList())})"); yield break; }
            int mine = Hero.MainHero.OwnedWorkshops.Count, gold = Hero.MainHero.Gold;
            foreach (float w in TalkTo(owner.Agent, "workshop owner", o => o.Id == "workshop_notable_owner_begin_1" || o.Id == "workshop_notable_owner_begin_2" ||
                o.Id == "workshop_notable_player_buy_positive" || (o.Id != null && o.Id.StartsWith("workshop_player_select")), 3)) yield return w;
            Check(Hero.MainHero.OwnedWorkshops.Count > mine, $"a workshop bought from {owner.Character.Character.Name}: {Hero.MainHero.OwnedWorkshops.Count - mine} more (gold {gold} -> {Hero.MainHero.Gold})");
            Check(WorldRunning(), "back in the world");
        }

        /// <summary>A caravan formed through a merchant notable, a companion leading it, by native's own lines (the audit's probe).</summary>
        private IEnumerable<float> FormCaravan()
        {
            if (Hero.MainHero.Gold < 40000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 40000 - Hero.MainHero.Gold, true);
            // A free companion to lead it (native asks for one).
            if (!MobileParty.MainParty.MemberRoster.GetTroopRoster().Any(e => e.Character.IsHero && e.Character.HeroObject != Hero.MainHero && e.Character.HeroObject.Clan == Clan.PlayerClan))
            {
                CharacterObject template = CharacterObject.All.FirstOrDefault(c => c.Occupation == Occupation.Wanderer && c.IsHero);
                if (template != null)
                {
                    Hero lead = HeroCreator.CreateSpecialHero(template, _town, null, null, 30);
                    AddCompanionAction.Apply(Clan.PlayerClan, lead);
                    AddHeroToPartyAction.Apply(lead, MobileParty.MainParty, false);
                    Record($"  {lead.Name} joins as a companion to lead the caravan");
                }
            }
            foreach (float w in IntoTown()) yield return w;
            if (_failed) yield break;
            SettlementPeople.Person merchant = null;
            for (int i = 0; i < 60 && merchant == null; i++)
            {
                merchant = SettlementPeople.Instance.People.FirstOrDefault(p => p.Agent != null && p.Character.Character.IsHero && p.Character.Character.HeroObject.IsNotable &&
                    (p.Character.Character.HeroObject.IsMerchant || p.Character.Character.HeroObject.IsArtisan));
                if (merchant == null) yield return 1f;
            }
            if (merchant == null) { Fail($"  no merchant or artisan notable standing in {_town.Name}"); yield break; }
            int caravans = Hero.MainHero.OwnedCaravans.Count, gold = Hero.MainHero.Gold;
            foreach (float w in TalkTo(merchant.Agent, "merchant", o => o.Id == "caravan_create_conversation_1" || o.Id == "caravan_create_conversation_5" || o.Id == "caravan_create_conversation_12", 3)) yield return w;
            Check(Hero.MainHero.OwnedCaravans.Count > caravans, $"a caravan formed through {merchant.Character.Character.Name}: {Hero.MainHero.OwnedCaravans.Count - caravans} more (gold {gold} -> {Hero.MainHero.Gold})");
            Check(WorldRunning(), "back in the world");
        }

        private IEnumerable<float> Trade()
        {
            foreach (float w in IntoTown()) yield return w;
            if (_failed) yield break;
            SettlementPeople.Person merchant = null;
            for (int i = 0; i < 60 && merchant == null; i++)
            {
                merchant = SettlementPeople.Instance.People.FirstOrDefault(p => p.Agent != null && p.Location == "center" &&
                    (p.Character.Character.Occupation == Occupation.GoodsTrader || p.Character.Character.Occupation == Occupation.Weaponsmith ||
                     p.Character.Character.Occupation == Occupation.Armorer || p.Character.Character.Occupation == Occupation.HorseTrader));
                if (merchant == null) yield return 1f;
            }
            if (merchant == null) { Fail($"  no merchant in {_town.Name}'s centre (it is {(Campaign.Current.IsDay ? "day" : "night")})"); yield break; }
            GameStateManager gsm = Game.Current.GameStateManager;
            foreach (float w in TalkTo(merchant.Agent, $"{merchant.Character.Character.Occupation}", o => o.Id == "weaponsmith_talk_player_1" || Has(o, "for sale", "see what you have"))) yield return w;
            for (int i = 0; i < 20 && !(gsm.ActiveState is InventoryState); i++) yield return 0.5f;
            Check(gsm.ActiveState is InventoryState, $"the trade screen is open over the world ({gsm.ActiveState?.GetType().Name})");
            if (gsm.ActiveState is InventoryState)
            {
                yield return 2f;
                InventoryScreenHelper.CloseScreen(true);
                for (int i = 0; i < 10 && !WorldRunning(); i++) yield return 0.5f;
            }
            Check(WorldRunning(), "back in the world");
        }

        private IEnumerable<float> Smith()
        {
            foreach (float w in IntoTown()) yield return w;
            if (_failed) yield break;
            SettlementPeople.Person smith = null;
            for (int i = 0; i < 60 && smith == null; i++)
            {
                smith = SettlementPeople.Instance.People.FirstOrDefault(p => p.Agent != null && p.Character.Character.Occupation == Occupation.Blacksmith);
                if (smith == null) yield return 1f;
            }
            if (smith == null) { Fail($"  no blacksmith in {_town.Name} ({Census(SettlementPeople.Instance.People.ToList())})"); yield break; }
            GameStateManager gsm = Game.Current.GameStateManager;
            foreach (float w in TalkTo(smith.Agent, "blacksmith", o => o.Id == "blacksmith_craft_items" || Has(o, "your forge"))) yield return w;
            for (int i = 0; i < 20 && !(gsm.ActiveState is CraftingState); i++) yield return 0.5f;
            Check(gsm.ActiveState is CraftingState, $"the smithing screen is open over the world ({gsm.ActiveState?.GetType().Name})");
            if (gsm.ActiveState is CraftingState)
            {
                yield return 2f;
                // As GauntletCraftingScreen.OnClose: the campaign mission's EndMission (the world must stay), then pop.
                CampaignMission.Current?.EndMission();
                gsm.PopState();
                for (int i = 0; i < 10 && !WorldRunning(); i++) yield return 0.5f;
            }
            Check(WorldRunning(), "back in the world (the smithing screen's EndMission did not end it)");
        }

        private IEnumerable<float> Recruit()
        {
            foreach (float w in IntoTown()) yield return w;
            if (_failed) yield break;
            SettlementPeople.Person notable = null;
            for (int i = 0; i < 60 && notable == null; i++)
            {
                notable = SettlementPeople.Instance.People.FirstOrDefault(p => p.Agent != null && p.Character.Character.IsHero && p.Character.Character.HeroObject.IsNotable &&
                    p.Character.Character.HeroObject.VolunteerTypes != null && p.Character.Character.HeroObject.VolunteerTypes.Any(v => v != null));
                if (notable == null) yield return 1f;
            }
            if (notable == null) { Fail($"  no notable with volunteers standing in {_town.Name}"); yield break; }
            int men = MobileParty.MainParty.MemberRoster.TotalManCount;
            if (Hero.MainHero.Gold < 2000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 2000 - Hero.MainHero.Gold, true);
            foreach (float w in TalkTo(notable.Agent, "notable", o => Has(o, "follow me", "willing"))) yield return w;
            for (int i = 0; i < 10 && Recruitment.Current == null; i++) yield return 0.5f;
            Check(Recruitment.Current != null, "the recruitment popup is open over the world");
            if (Recruitment.Current == null) yield break;
            yield return 1f;
            var vm = Recruitment.Current.ViewModel;
            var troop = vm.VolunteerList.SelectMany(v => v.Troops).FirstOrDefault(t => t.CanBeRecruited && !t.IsTroopEmpty);
            Record($"  volunteers: {string.Join("; ", vm.VolunteerList.Select(v => $"{v.Owner?.NameText}: {string.Join(", ", v.Troops.Where(t => !t.IsTroopEmpty).Select(t => $"{t.Character?.Name}{(t.CanBeRecruited ? "" : " (no)")}"))}"))}");
            if (troop == null) { Fail("  no volunteer the player can recruit"); Recruitment.Current.ViewModel.ExecuteForceQuit(); yield break; }
            troop.ExecuteRecruit();
            yield return 0.5f;
            vm.ExecuteDone();
            for (int i = 0; i < 10 && Recruitment.Current != null; i++) yield return 0.5f;
            Check(Recruitment.Current == null, "the popup closed after Done");
            Check(MobileParty.MainParty.MemberRoster.TotalManCount > men, $"the party has {MobileParty.MainParty.MemberRoster.TotalManCount} men (was {men}): {troop.Character?.Name} joined");
            Check(WorldRunning(), "back in the world");
        }

        private IEnumerable<float> Quest()
        {
            foreach (float w in IntoTown()) yield return w;
            if (_failed) yield break;
            int quests = Campaign.Current.QuestManager.Quests.Count;
            var tried = new HashSet<Hero>();
            // A party a task can be given to: several issues want men (Army of Poachers: 15 healthy at least -- with a new
            // character's few the giver only explains why not, and the talk goes back to the main options).
            int men = MobileParty.MainParty.MemberRoster.TotalHealthyCount;
            if (men < 20)
            {
                MobileParty.MainParty.MemberRoster.AddToCounts(Hero.MainHero.Culture.BasicTroop, 20 - men);
                Record($"  (the party brought to 20 men for the tasks on offer; was {men})");
            }
            // Up to six issue givers: some issues' offers lead nowhere in a plain talk (a gang leader's "Special Weapon
            // Order" never went past its offer line).
            for (int attempt = 0; attempt < 6 && Campaign.Current.QuestManager.Quests.Count == quests; attempt++)
            {
                SettlementPeople.Person giver = null;
                for (int i = 0; i < 30 && giver == null; i++)
                {
                    giver = SettlementPeople.Instance.People.FirstOrDefault(p => p.Agent != null && p.Character.Character.IsHero && !tried.Contains(p.Character.Character.HeroObject) &&
                        p.Character.Character.HeroObject.Issue != null && p.Character.Character.HeroObject.Issue.IsOngoingWithoutQuest);
                    if (giver == null) yield return 1f;
                }
                if (giver == null) break;
                Hero h = giver.Character.Character.HeroObject;
                tried.Add(h);
                Record($"  {h.Name} ({h.Occupation}) offers {h.Issue.Title}");
                // Asked once: a giver whose issue is not on offer to this player says why (issue_not_offered: rank, renown,
                // relation) and goes back to the main options.
                bool asked = false;
                bool Prefer(ConversationSentenceOption o)
                {
                    if (o.Id == "hero_give_issue") { if (asked) return false; asked = true; return true; }
                    return o.Id != null && o.Id.StartsWith("issue_") && !o.Id.Contains("reject") && !o.Id.Contains("go_back") && !o.Id.Contains("_back");
                }
                foreach (float w in TalkTo(giver.Agent, "quest giver", Prefer, 12)) yield return w;
                yield return 2f;
            }
            if (tried.Count == 0) { Fail($"  nobody standing in {_town.Name} has a task to give"); yield break; }
            Check(Campaign.Current.QuestManager.Quests.Count > quests,
                  $"a quest was taken ({Campaign.Current.QuestManager.Quests.Count} quests, was {quests}): {string.Join(", ", Campaign.Current.QuestManager.Quests.Select(q => q.Title.ToString()))}");
        }

        // ---- helpers -------------------------------------------------------------------------------------------------

        /// <summary>The autosaves this run made (entering a settlement autosaves; in tests into cwe_test_auto* saves):
        /// deleted once no save is in progress. Never the player's own saves.</summary>
        internal static IEnumerable<float> DeleteTestSaves(Action<string> record)
        {
            for (int i = 0; i < 60 && Save.SaveService.IsSaving; i++) yield return 0.5f;
            foreach (string auto in Save.SaveService.TestAutoSaves.ToList())
            {
                if (!auto.StartsWith("cwe_test_")) continue;
                bool gone = MBSaveLoad.DeleteSaveGame(auto) || !MBSaveLoad.IsSaveGameFileExists(auto);
                record($"  test autosave {auto} deleted {gone}");
            }
        }

        private IEnumerable<float> IntoTown()
        {
            SettlementPresence presence = SettlementPresence.Instance;
            if (presence?.Inside == _town) yield break;
            if (Interiors.Interiors.IsInside) Interiors.Interiors.Exit();
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            for (int i = 0; i < 240 && loader != null && loader.Streamed && !loader.StreamComplete(_town.StringId); i++) yield return 1f;
            (Vec3 door, Vec2 outward)? f = Interiors.Interiors.DoorFrame(_town.StringId, "tavern");
            if (f == null) { Fail($"  {_town.Name} has no tavern door to stand at"); yield break; }
            Teleport(f.Value.door, f.Value.outward);
            for (int i = 0; i < 40 && presence?.Inside != _town; i++) yield return 0.5f;
            Check(presence?.Inside == _town, $"the visit to {_town.Name} started (Settlement.CurrentSettlement {Settlement.CurrentSettlement?.Name}, location {CampaignMission.Current?.Location?.StringId})");
            foreach (float w in Dismount()) yield return w;
        }

        private IEnumerable<float> ToDoor(string location)
        {
            (Vec3 door, Vec2 outward)? f = Interiors.Interiors.DoorFrame(_town.StringId, location);
            if (f != null) Teleport(f.Value.door, f.Value.outward);
            foreach (float w in Dismount()) yield return w;
            yield return 1.5f;
        }

        private bool UseDoor(string location)
        {
            (Vec3 door, Vec2 outward)? f = Interiors.Interiors.DoorFrame(_town.StringId, location);
            InteractionHub hub = InteractionHub.Instance;
            UsableMissionObject u = f == null ? null : UsePointNear(f.Value.door);
            if (hub != null && u != null && hub.TryInteract(u))
            {
                Record($"  through the {location} door (\"{hub.Prompt(u) ?? "inside already"}\")");
                return true;
            }
            Record($"  the {location} door's interaction was not there; Interiors.Enter instead");
            EnterResult r = Interiors.Interiors.Enter(_town.StringId, location);
            return r == EnterResult.Entered || r == EnterResult.Loading;
        }

        private IEnumerable<float> Leave()
        {
            if (Interiors.Interiors.IsInside)
            {
                Interiors.Interiors.Exit();
                yield return 1f;
                Check(!Interiors.Interiors.IsInside && CampaignMission.Current?.Location?.StringId == "center", $"back outside, campaign location {CampaignMission.Current?.Location?.StringId}");
            }
        }

        /// <summary>Stands in front of the agent and talks through the interaction framework; drives the dialogue: options
        /// matching prefer are taken (up to maxPrefer times), else the way out.</summary>
        private IEnumerable<float> TalkTo(Agent a, string what, Func<ConversationSentenceOption, bool> prefer, int maxPrefer = 1)
        {
            // A talk someone else started (VC4: an alley's thug walks up) is ended first: in it, nobody else can be
            // spoken to, and the test's driver answered the thug instead (integration run 2026-10-19).
            ConversationManager cm0 = Campaign.Current.ConversationManager;
            if (cm0.IsConversationInProgress)
            {
                Record($"  (a talk on before speaking to the {what}: {cm0.OneToOneConversationCharacter?.Name} -- ended)");
                try { cm0.EndConversation(); } catch (Exception e) { Record($"  (ending it threw {e.GetType().Name}: {e.Message})"); }
                yield return 1f;
            }
            Vec2 fwd = a.LookDirection.AsVec2.LengthSquared > 0.01f ? a.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            Vec2 xy = a.Position.AsVec2 + fwd * 1.4f;
            _world.MainAgent.TeleportToPosition(new Vec3(xy.x, xy.y, a.Position.z + 0.1f));
            _world.MainAgent.LookDirection = new Vec3(-fwd.x, -fwd.y, 0f);
            yield return 1f;
            InteractionHub hub = InteractionHub.Instance;
            string prompt = hub?.Prompt(a);
            bool started = hub != null && hub.TryInteract(a);
            ConversationManager cm = Campaign.Current.ConversationManager;
            Check(started && cm.IsConversationInProgress, $"talking to the {what} {a.Name} (prompt \"{prompt}\")");
            if (!cm.IsConversationInProgress) yield break;
            int preferred = 0;
            var taken = new HashSet<string>();
            var seenSets = new HashSet<string>();
            string[] leave = { "player_is_leaving_neutral_or_friendly", "player_is_leaving_enemy_polite" };
            string lastPicked = null;
            for (int step = 0; step < 50 && cm.IsConversationInProgress; step++)
            {
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                string signature = string.Join("|", options.Select(o => o.Id));
                if (lastPicked != null && signature == lastPicked)
                {
                    // The reply to the last choice is on screen: the UI's "continue" brings the next choices.
                    lastPicked = null;
                    Record($"    says: {cm.CurrentSentenceText}");
                    cm.ContinueConversation();
                    yield return 0.7f;
                    continue;
                }
                if (options.Count > 0)
                {
                    int pick = prefer != null && preferred < maxPrefer ? options.FindIndex(o => o.IsClickable && prefer(o)) : -1;
                    if (pick >= 0) preferred++;
                    string[] avoid = { "barter", "surrender", "attack", "fight", "marri", "insult", "threat" };
                    bool Leaving(ConversationSentenceOption o) => o.Id != null && (leave.Contains(o.Id) || o.Id.Contains("leave") || o.Id.Contains("nevermind") ||
                        o.Id.Contains("never_mind") || o.Id.Contains("goodbye") || o.Id.Contains("_exit") || o.Id.Contains("passing_by") || o.Id.EndsWith("_3"));
                    // Still looking for the wanted line: a greeting may come first -- take a neutral option a few times.
                    if (pick < 0 && prefer != null && preferred == 0 && step < 6)
                        pick = options.FindIndex(o => o.IsClickable && !Leaving(o) && o.Id != null && !avoid.Any(x => o.Id.Contains(x)));
                    if (pick < 0) pick = options.FindIndex(o => leave.Contains(o.Id));
                    if (pick < 0) pick = options.FindIndex(o => o.Id != null && (o.Id.Contains("leave") || o.Id.Contains("nevermind") || o.Id.Contains("never_mind") || o.Id.Contains("goodbye") || o.Id.Contains("_exit")));
                    // An option list seen before: lines not taken yet first -- an info loop (the ransom broker's questions) is left by its last line, not
                    // asked again forever (run 20261021_114800).
                    if (pick < 0 && !seenSets.Add(signature)) pick = options.FindIndex(o => o.IsClickable && o.Id != null && !taken.Contains(o.Id) && !avoid.Any(x => o.Id.Contains(x)));
                    if (pick < 0) pick = options.FindIndex(o => o.IsClickable && o.Id != null && !avoid.Any(x => o.Id.Contains(x)));
                    if (pick < 0) pick = options.Count - 1;
                    if (options[pick].Id != null) taken.Add(options[pick].Id);
                    Record($"    options: {string.Join(" | ", options.Select(o => $"{o.Id}: {o.Text}"))} -> {options[pick].Id}");
                    cm.DoOption(pick);
                    lastPicked = signature;
                }
                else
                {
                    cm.ContinueConversation();
                }
                yield return 0.7f;
            }
            if (cm.IsConversationInProgress)
            {
                Fail($"  [{what}] conversation still going after 50 steps; ended by hand");
                cm.EndConversation();
                yield return 1f;
            }
            if (prefer != null) Check(preferred > 0, $"the {what} offered what was asked for");
        }

        private static bool Has(ConversationSentenceOption o, params string[] words)
        {
            string s = ((o.Id ?? "") + " " + (o.Text?.ToString() ?? "")).ToLowerInvariant();
            return words.Any(w => s.Contains(w));
        }

        private static string Census(List<SettlementPeople.Person> people) =>
            string.Join(", ", people.GroupBy(p => p.Character.Character.IsHero ? (p.Character.Character.HeroObject.IsNotable ? "notable" : p.Character.Character.HeroObject.IsPrisoner ? "prisoner hero" : p.Character.Character.HeroObject.IsWanderer ? "wanderer" : "lord/hero") : p.Character.Character.Occupation.ToString())
                .OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count(p => p.Agent != null)}/{g.Count()}"));

        private void Teleport(Vec3 door, Vec2 outward)
        {
            Vec2 xy = door.AsVec2 + outward * 2f;
            var wp = new WorldPosition(_world.Scene, new Vec3(xy.x, xy.y, door.z + 0.5f));
            _world.MainAgent.TeleportToPosition(new Vec3(xy.x, xy.y, wp.GetGroundZ() + 0.05f));
            _world.MainAgent.LookDirection = new Vec3(-outward.x, -outward.y, 0f);
        }

        /// <summary>The usable point (a passage's PassageUsePoint) nearest to a door within 3 m: by the "Pilot" tag, else
        /// through the town's streamed entities and the current interior's.</summary>
        private UsableMissionObject UsePointNear(Vec3 at)
        {
            UsableMissionObject best = null;
            float bd = 3f;
            void Consider(GameEntity e)
            {
                float d = (e.GlobalPosition - at).Length;
                if (d >= bd) return;
                UsableMissionObject u = e.GetFirstScriptOfType<UsableMissionObject>();
                if (u == null) return;
                bd = d;
                best = u;
            }
            foreach (GameEntity e in _world.Scene.FindEntitiesWithTag("Pilot")) Consider(e);
            if (best != null) return best;
            var roots = new List<GameEntity>(_world.GetMissionBehavior<NativeSettlementLoader>()?.StreamedEntities(_town.StringId) ?? new List<GameEntity>());
            if (Interiors.Interiors.Current != null) roots.AddRange(Interiors.Interiors.Current.Entities);
            foreach (GameEntity r in roots)
            {
                if ((r.GlobalPosition - at).Length > 60f) continue;
                var tree = new List<GameEntity>();
                r.GetChildrenRecursive(ref tree);
                tree.Add(r);
                foreach (GameEntity e in tree) Consider(e);
            }
            if (best == null) Record($"  (no usable point within 3 m of ({at.x:F1},{at.y:F1},{at.z:F1}))");
            return best;
        }

        /// <summary>Doors and talks are on foot (native doors refuse riders): the horse is faded out, and this waits until
        /// the player is off it.</summary>
        private IEnumerable<float> Dismount()
        {
            Agent me = _world.MainAgent;
            if (me == null || !me.HasMount) yield break;
            Record("  the player rode in: off the horse (doors and talks are on foot)");
            foreach (float w in CalradiaWorldEngine.Gameplay.Tests.MountTrace.Dismount(me, Record)) yield return w;   // (the real dismount: never a faded horse)
        }

        private IEnumerable<float> Quiet()
        {
            for (int i = 0; i < 20 && (Campaign.Current.ConversationManager.IsConversationInProgress || !WorldRunning() || Recruitment.Current != null); i++) yield return 1f;
            if (Campaign.Current.ConversationManager.IsConversationInProgress) Campaign.Current.ConversationManager.EndConversation();
            Recruitment.Current?.Close();
        }

        private bool WorldRunning() =>
            Mission.Current == _world && !_world.MissionEnded && Game.Current.GameStateManager.ActiveState is MissionState ms && ms.CurrentMission == _world;

        private void Check(bool ok, string what)
        {
            if (ok) Record("  ok   " + what.TrimStart());
            else Fail("  FAIL " + what.TrimStart());
        }

        private void Fail(string what)
        {
            _failed = true;
            Record(what);
        }

        private void Record(string line)
        {
            _results.Add(line);
            Log.Info("autotest: " + line);
            try
            {
                File.WriteAllLines(Path.Combine(ModulePaths.Own, "autotest_result.txt"), _results);
            }
            catch (IOException)
            {
            }
        }
    }
}
