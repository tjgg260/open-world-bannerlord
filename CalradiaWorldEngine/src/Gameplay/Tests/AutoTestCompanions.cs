using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Companions;
using CalradiaWorldEngine.Gameplay.Properties;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.CampaignSystem.Settlements.Workshops;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using InteriorsApi = CalradiaWorldEngine.Gameplay.Interiors.Interiors;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>Two companions in the player's party (wanderers recruited for the test if need be), walking near him
        /// 300 m out of any settlement (banter is quiet inside one).</summary>
        private IEnumerable<float> WithCompanions(int want)
        {
            int have = MobileParty.MainParty.MemberRoster.GetTroopRoster().Count(e => e.Character.IsHero && e.Character.HeroObject != Hero.MainHero);
            foreach (Hero w in Hero.AllAliveHeroes.Where(h => h.IsWanderer && h.CompanionOf == null && h.PartyBelongedTo == null && !h.IsPrisoner && h.Clan == null)
                         .OrderBy(h => h.GetTraitLevel(TaleWorlds.CampaignSystem.CharacterDevelopment.DefaultTraits.Mercy)).Take(Math.Max(0, want - have)).ToList())
            {
                AddCompanionAction.Apply(Clan.PlayerClan, w);
                AddHeroToPartyAction.Apply(w, MobileParty.MainParty, false);
                Record($"  {w.Name} joins the party for the test (mercy {w.GetTraitLevel(TaleWorlds.CampaignSystem.CharacterDevelopment.DefaultTraits.Mercy)})");
            }
            GoHome();
            yield return 2f;
            Vec2 here = _world.MainAgent.Position.AsVec2;
            Settlement near = Settlement.All.OrderBy(s => (s.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).FirstOrDefault();
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 c = near != null && loader != null ? loader.Centre(near.StringId) : Vec2.Invalid;
            Vec2 away = c.IsValid && (here - c).LengthSquared > 1f ? (here - c).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(here + away * 300f));
            Banter b = Banter.Instance;
            for (int i = 0; i < 60 && (b == null || b.NearCompanions().Count < Math.Min(want, 2)); i++) yield return 1f;
            Record($"  companions near: {b?.NearCompanions().Count ?? 0} ({string.Join(", ", b?.NearCompanions().Select(a => a.Name) ?? Enumerable.Empty<string>())}); in a settlement: {Settlement.CurrentSettlement?.Name?.ToString() ?? "no"}");
        }

        /// <summary>
        /// play:banter (WISHLIST_SOCIETY_WAR 5): every trigger has lines anyone can say; a companion near the player says
        /// one (a subtitle with his name); cooldowns stop the same man talking again and the column running on; two
        /// companions trade an exchange; a won fight is remarked on by itself a little after.
        /// </summary>
        private IEnumerable<float> BanterTest()
        {
            Banter b = Banter.Instance;
            if (b == null) { Fail("banter MISSING"); yield break; }
            foreach (BanterTrigger t in Enum.GetValues(typeof(BanterTrigger)))
            {
                int any = BanterLines.Lines.TryGetValue(t, out BanterLine[] l) ? l.Count(x => x.Trait == null) : 0;
                if (any < 2) Fail($"trigger {t}: {any} lines anyone can say (need 2)");
            }
            Check(BanterLines.Exchanges.All(x => x.Lines.Length >= 3), $"{BanterLines.Exchanges.Length} exchanges of three lines or more");
            foreach (float w in WithCompanions(2)) yield return w;
            List<Agent> near = b.NearCompanions();
            Check(near.Count >= 1, $"a companion walks near the player ({near.Count})");
            if (near.Count == 0) yield break;
            b.ResetForTest();
            int lines = b.Lines;
            Check(b.Say(BanterTrigger.Dusk, false), "a companion remarks on dusk");
            yield return 1f;
            Check(b.Lines == lines + 1 && b.LastSpeaker != null && b.LastLine.StartsWith(b.LastSpeaker.FirstName.ToString()), $"shown: {b.LastLine}");
            Check(!b.LastLine.Contains("{"), "no placeholder left in the line");
            Hero first = b.LastSpeaker;
            bool second = b.Say(BanterTrigger.Rain, false, first);
            Check(!second || b.LastSpeaker != first || near.Count > 1, "the same man does not talk again at once");
            int tries = 0;
            while (b.Say(BanterTrigger.Silence, false) && tries < 6) tries++;
            Check(tries <= near.Count, $"cooldowns: {tries} more remarks before everyone near had spoken ({near.Count} near)");
            yield return 2f;
            if (near.Count >= 2)
            {
                b.ResetForTest();
                int ex = b.ExchangesPlayed, before = b.Lines;
                var speakers = new HashSet<Hero>();
                Check(b.Exchange(BanterTrigger.Victory, true), "two companions trade lines about a victory");
                for (int i = 0; i < 16 && b.Queued > 0; i++)
                {
                    yield return 1f;
                    if (b.LastSpeaker != null) speakers.Add(b.LastSpeaker);
                }
                yield return 1f;
                Check(b.ExchangesPlayed == ex + 1 && b.Lines - before >= 3 && speakers.Count >= 2,
                      $"the exchange: {b.Lines - before} lines by {string.Join(" and ", speakers.Select(h => h.Name))}");
            }
            else Record("  one companion only: no exchange");
            // A deed: remarked on by itself 15 s after (when nothing else is up).
            b.ResetForTest();
            int beforeDeed = b.Lines;
            Deeds.Add(new Deed { Kind = DeedKind.Victory, When = CampaignTime.Now, Who = "the test looters", Casualties = 2 });
            // (Another remark may come first -- group C 2026-10-19: a ransom line from an earlier step's prisoners -- so wait for
            // the victory's own.)
            for (int i = 0; i < 40 && !(b.Lines > beforeDeed && b.LastTrigger == BanterTrigger.Victory); i++) yield return 1f;
            if (Settlement.CurrentSettlement == null) Check(b.Lines > beforeDeed && b.LastTrigger == BanterTrigger.Victory, $"the victory remarked on by itself: {b.LastLine}");
            else Record($"  in {Settlement.CurrentSettlement.Name}: banter is quiet there (deed not checked)");
            GoHome();
            yield return 2f;
        }

        /// <summary>
        /// play:campfire: the camp menu has "Sit by the fire"; sitting with two companions starts one conversation both
        /// speak in, their stories come from the native wanderer backstories, the latest deed has an opinion by trait,
        /// good night raises the relation with each (once a day), and it ends cleanly.
        /// </summary>
        private IEnumerable<float> CampfireTest()
        {
            Check(Campaign.Current.GameMenuManager.GetGameMenu(Pacing.CampRest.CampMenu)?.MenuOptions.Any(o => o.IdString == "cwe_camp_fire") == true,
                  "the camp menu offers \"Sit by the fire with your companions\"");
            foreach (float w in WithCompanions(2)) yield return w;
            List<Agent> near = Campfire.Companions();
            if (near.Count == 0) { Fail("no companion near to sit with"); yield break; }
            Hero a = ((CharacterObject)near[0].Character).HeroObject, b = near.Count > 1 ? ((CharacterObject)near[1].Character).HeroObject : null;
            (string s1, string s2) = Campfire.Backstory(a);
            Check(!string.IsNullOrWhiteSpace(s1) && !string.IsNullOrWhiteSpace(s2) && !s1.Contains("{"), $"{a.Name}'s story ({a.Template?.StringId}): \"{Short(s1)}\"");
            var raid = new Deed { Kind = DeedKind.Raid, When = CampaignTime.Now, Who = "the test village" };
            Deeds.Add(raid);
            string opinion = Campfire.Opinion(a, raid);
            Check(!string.IsNullOrWhiteSpace(opinion) && !opinion.Contains("{"), $"{a.Name} on the raid (mercy {a.GetTraitLevel(TaleWorlds.CampaignSystem.CharacterDevelopment.DefaultTraits.Mercy)}): \"{opinion}\"");
            Campfire.ResetForTest();
            int relA = (int)a.GetRelationWithPlayer();
            Check(Campfire.Begin(near[0], near.Count > 1 ? near[1] : null), "sitting down by the fire");
            yield return 3f;
            var cm = Campaign.Current.ConversationManager;
            Check(cm.IsConversationInProgress && Campfire.Active, $"the fireside talk is on (agents {cm.ConversationAgents?.Count ?? 0})");
            if (b != null) Check(cm.ConversationAgents != null && cm.ConversationAgents.Count >= 2, $"both speak: {string.Join(", ", cm.ConversationAgents?.Select(x => x.Character?.Name?.ToString()) ?? Enumerable.Empty<string>())}");
            Campfire.Finish();
            int relAfter = (int)a.GetRelationWithPlayer();
            Check(relAfter == relA + 1 && Campfire.RelationGains >= 1, $"good night: relation with {a.Name} {relA} -> {relAfter}");
            Campfire.Finish();
            Check((int)a.GetRelationWithPlayer() == relAfter, "only once a day");
            if (cm.IsConversationInProgress) cm.EndConversation();
            for (int i = 0; i < 10 && (Campfire.Active || cm.IsConversationInProgress); i++) yield return 0.5f;
            Check(!Campfire.Active && !cm.IsConversationInProgress, "the talk ends and the fire is out");
            GoHome();
            yield return 2f;
        }

        private static string Short(string s) => s.Length > 70 ? s.Substring(0, 70) + "..." : s;

        /// <summary>
        /// play:properties (WISHLIST_SOCIETY_WAR 9): a house bought in the nearest town (price, reservation, gold), its
        /// chest round-trips through the save rows, a workshop bought there; then in the town the workshop's foreman
        /// stands in the town by day (native's owner talk), the house's servant in the house, and talking to him is the
        /// household's talk.
        /// </summary>
        private IEnumerable<float> PropertiesTest()
        {
            PropertiesBehavior p = PropertiesBehavior.Instance;
            if (p == null) { Fail("properties behaviour MISSING"); yield break; }
            Check(GameplayHost.Patched.Any(x => x.Contains("GetLocationForHero")), "the court postfix is applied");
            Check(Interaction.InteractionHub.Registered.Any(h => h.Id == "house"), "the house door handler is registered");
            Settlement town = RoutineTownForProperties();
            if (town == null) { Fail("no town at peace"); yield break; }
            string house = p.HouseOf(town) ?? p.ForSale(town);
            int price = PropertiesBehavior.Price(town);
            Check(house != null && price > 0, $"{town.Name}: {house ?? "no house"} for sale at {price} denars (prosperity {town.Town.Prosperity:F0})");
            if (house == null) yield break;
            if (Hero.MainHero.Gold < price + 30000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, price + 30000 - Hero.MainHero.Gold, true);
            if (p.HouseOf(town) == null)
            {
                int gold = Hero.MainHero.Gold;
                Check(p.Buy(town, house), "bought");
                Check(Hero.MainHero.Gold == gold - price, $"paid {gold - Hero.MainHero.Gold}");
            }
            Check(p.HouseOf(town) == house && town.LocationComplex.GetLocationWithId(house).IsReserved, $"{house} is yours and reserved (quests choose another)");
            Check(p.ForSale(town) == null, "one house per town");
            // The chest survives a save (its rows).
            ItemObject grain = MBObjectManager.Instance.GetObject<ItemObject>("grain");
            ItemRosterCheck(p, town, grain);
            // A workshop of the town (before the visit: the foreman is added when the town fills).
            Workshop ws = town.Town.Workshops.FirstOrDefault(x => x.Owner == Hero.MainHero) ??
                          town.Town.Workshops.FirstOrDefault(x => x.WorkshopType != null && x.Owner != null && x.Owner != Hero.MainHero && x.Owner.IsNotable);
            if (ws != null && ws.Owner != Hero.MainHero) ChangeOwnerOfWorkshopAction.ApplyByPlayerBuying(ws);
            Check(ws != null && ws.Owner == Hero.MainHero, $"a workshop of {town.Name} is yours ({ws?.Name} {ws?.Tag})");
            // Into the town.
            foreach (float w in IntoTownForProperties(town)) yield return w;
            Location centre = town.LocationComplex.GetLocationWithId("center");
            if (ws != null && CampaignTime.Now.IsDayTime)
            {
                Check(centre.GetCharacterList().Any(lc => lc.SpecialTargetTag == ws.Tag), $"the workshop's foreman is in the town ({p.LastSpawn})");
                People.SettlementPeople.Person foreman = null;
                for (int i = 0; i < 20 && foreman == null; i++)
                {
                    foreman = People.SettlementPeople.Instance?.People.FirstOrDefault(x => x.Character.SpecialTargetTag == ws.Tag && x.Agent != null && x.Agent.IsActive());
                    if (foreman == null) yield return 1f;
                }
                Check(foreman != null, "he stands in the world");
                if (foreman != null)
                {
                    bool talk = Conversation.OpenWorldConversations.Instance?.StartTalk(foreman.Agent) == true;
                    yield return 2f;
                    Check(talk && Campaign.Current.ConversationManager.IsConversationInProgress, "talking to your foreman (native's owner talk)");
                    if (Campaign.Current.ConversationManager.IsConversationInProgress) Campaign.Current.ConversationManager.EndConversation();
                    yield return 2f;
                }
            }
            else Record($"  night ({CampaignTime.Now}): workshops' people are home; foreman not checked");
            // The house: in, and the servant.
            CalradiaWorldEngine.Gameplay.Interiors.EnterResult entered = CalradiaWorldEngine.Gameplay.Interiors.EnterResult.Unavailable;
            foreach (float w in EnterOnFoot(town.StringId, house, r => entered = r)) yield return w;
            Record($"  entering the house: {entered}");
            for (int i = 0; i < 120 && !(InteriorsApi.IsInside && InteriorsApi.Current?.LocationId == house); i++) yield return 0.5f;
            Check(InteriorsApi.IsInside && InteriorsApi.Current?.LocationId == house, $"inside your house ({InteriorsApi.Current?.LocationId ?? "outside"})");
            Agent servant = null;
            for (int i = 0; i < 30 && servant == null; i++)
            {
                servant = Household.Present.Where(x => x.Role == HouseholdRole.Servant).Select(x => x.Agent).FirstOrDefault();
                if (servant == null) yield return 1f;
            }
            Check(servant != null, $"your servant keeps the house ({p.HouseholdAdded} household added; {People.SettlementPeople.Instance?.LastReport})");
            if (servant != null)
            {
                int talks = Household.Talks;
                Check(Interaction.InteractionHub.Instance?.HandlerFor(servant, out _)?.Id == "people", "the servant is talked to like the town's people");
                bool talk = Conversation.OpenWorldConversations.Instance?.StartTalk(servant) == true;
                yield return 2f;
                Check(talk && Household.Talks == talks + 1, "the servant greets you (the household's talk)");
                if (Campaign.Current.ConversationManager.IsConversationInProgress) Campaign.Current.ConversationManager.EndConversation();
                yield return 2f;
            }
            InteriorsApi.Exit();
            yield return 2f;
            GoHome();
            yield return 3f;
        }

        /// <summary>Into an interior on foot, then the door. Fading the horse out does not unseat the player (he rode on and
        /// the door refused him, integration run and standalone run, 2026-10-18): native's dismount toggle first, and if he
        /// is still riding, native's kill cheat on his own horse, which unseats him as a horse's death does (the siege
        /// test's OnFoot).</summary>
        private IEnumerable<float> EnterOnFoot(string settlementId, string location, System.Action<CalradiaWorldEngine.Gameplay.Interiors.EnterResult> done)
        {
            CalradiaWorldEngine.Gameplay.Interiors.EnterResult r = CalradiaWorldEngine.Gameplay.Interiors.EnterResult.Unavailable;
            for (int tries = 0; tries < 4; tries++)
            {
                Agent me = _world.MainAgent;
                if (me != null && me.HasMount)
                {
                    MountTrace.RequestDismount();   // native's dismount toggle, inside the controller's frame
                    for (int i = 0; i < 4 && _world.MainAgent != null && _world.MainAgent.HasMount; i++) yield return 0.5f;
                }
                me = _world.MainAgent;
                if (me != null && me.HasMount && me.MountAgent != null)
                {
                    _world.KillAgentCheat(me.MountAgent);
                    for (int i = 0; i < 10 && _world.MainAgent != null && _world.MainAgent.HasMount; i++) yield return 0.5f;
                    yield return 2f;   // the fall from the saddle plays out
                }
                r = InteriorsApi.Enter(settlementId, location);
                if (r != CalradiaWorldEngine.Gameplay.Interiors.EnterResult.Mounted) break;
                Record($"  {location}: still mounted, trying again");
            }
            done(r);
        }

        private void ItemRosterCheck(PropertiesBehavior p, Settlement town, ItemObject item)
        {
            if (item == null) { Record("  no grain item: chest not checked"); return; }
            p.StashOf(town).AddToCounts(item, 3);
            int before = p.StashOf(town).GetItemNumber(item);
            List<string> rows = p.StashRows();
            p.LoadStash(rows);
            Check(p.StashOf(town).GetItemNumber(item) == before && before >= 3, $"the house chest through the save rows: {before} grain ({rows.Count} rows)");
        }

        private Settlement RoutineTownForProperties()
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            return Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                .OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
        }

        private IEnumerable<float> IntoTownForProperties(Settlement town)
        {
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            if (presence == null || !centre.IsValid) yield break;
            if (presence.Inside == town)
            {
                // Out and in again: the town fills afresh (the new properties' people with it).
                _world.MainAgent.TeleportToPosition(Ground(centre + new Vec2(700f, 0f)));
                for (int i = 0; i < 30 && presence.Inside != null; i++) yield return 0.5f;
            }
            _world.MainAgent.TeleportToPosition(Ground(centre));
            for (int i = 0; i < 40 && presence.Inside != town; i++) yield return 0.5f;
            for (int i = 0; i < 20 && People.SettlementPeople.VisitedId != town.StringId; i++) yield return 0.5f;
            // The cast follows the town's streaming: after a far teleport tens of seconds later (group C 2026-10-19: Varcheg's
            // and Seonon's casts came 38 and 50 s after the visit began, and the checks found no one).
            for (int i = 0; i < 180 && People.SettlementPeople.Instance?.CastIn != true; i++) yield return 0.5f;
            yield return 4f;
            Check(Settlement.CurrentSettlement == town, $"visiting {town.Name}");
        }

        /// <summary>
        /// play:court (changes the test campaign: the nearest town becomes the player's): your hall shows your household
        /// -- steward, captain of the guard, chaplain -- and the steward's talk is the household's; the realm's ruler
        /// would sit off your throne (Court.Place).
        /// </summary>
        private IEnumerable<float> CourtTest()
        {
            Settlement town = RoutineTownForProperties();
            if (town == null) { Fail("no town at peace"); yield break; }
            if (town.OwnerClan != Clan.PlayerClan) ChangeOwnerOfSettlementAction.ApplyByDefault(Hero.MainHero, town);
            Check(town.OwnerClan == Clan.PlayerClan, $"{town.Name} is the player's fief for the test");
            foreach (float w in IntoTownForProperties(town)) yield return w;
            CalradiaWorldEngine.Gameplay.Interiors.EnterResult entered = CalradiaWorldEngine.Gameplay.Interiors.EnterResult.Unavailable;
            foreach (float w in EnterOnFoot(town.StringId, "lordshall", r => entered = r)) yield return w;
            Record($"  entering the hall: {entered}");
            for (int i = 0; i < 120 && !(InteriorsApi.IsInside && InteriorsApi.Current?.LocationId == "lordshall"); i++) yield return 0.5f;
            Check(InteriorsApi.Current?.LocationId == "lordshall", "in your hall");
            List<HouseholdRole> roles = null;
            for (int i = 0; i < 30; i++)
            {
                roles = Household.Present.Select(x => x.Role).Distinct().ToList();
                if (roles.Contains(HouseholdRole.Steward) && roles.Contains(HouseholdRole.Captain)) break;
                yield return 1f;
            }
            Check(roles != null && roles.Contains(HouseholdRole.Steward) && roles.Contains(HouseholdRole.Captain) && roles.Contains(HouseholdRole.Chaplain),
                  $"your household: {string.Join(", ", roles ?? new List<HouseholdRole>())}");
            Agent steward = Household.Present.Where(x => x.Role == HouseholdRole.Steward).Select(x => x.Agent).FirstOrDefault();
            if (steward != null)
            {
                int talks = Household.Talks;
                bool talk = Conversation.OpenWorldConversations.Instance?.StartTalk(steward) == true;
                yield return 2f;
                Check(talk && Household.Talks == talks + 1, "the steward greets you");
                if (Campaign.Current.ConversationManager.IsConversationInProgress) Campaign.Current.ConversationManager.EndConversation();
                yield return 2f;
            }
            Hero ruler = town.MapFaction is Kingdom k && k.Leader != null && k.Leader.Clan != Clan.PlayerClan ? k.Leader : null;
            if (ruler != null)
            {
                var place = Court.Place(ruler, town, TaleWorlds.CampaignSystem.ComponentInterfaces.HeroAgentLocationModel.HeroLocationDetail.SettlementKingQueen, town.LocationComplex.GetLocationWithId("lordshall"));
                Check(place?.Item2 == TaleWorlds.CampaignSystem.ComponentInterfaces.HeroAgentLocationModel.HeroLocationDetail.NobleBelongingToNoParty, $"{ruler.Name} would sit off your throne ({place?.Item2})");
            }
            Record($"  court moves so far: {Court.Moved} ({Court.LastMove})");
            InteriorsApi.Exit();
            yield return 2f;
            GoHome();
            yield return 3f;
        }
    }
}
