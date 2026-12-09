using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.CampaignSystem.Settlements.Workshops;
using TaleWorlds.Core;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Properties
{
    /// <summary>
    /// Your properties as real places (tools/design/WISHLIST_SOCIETY_WAR.md 9). Decisions taken:
    /// - houses (decision 1): bought, one per town, any number of towns; rent: see below. A free house_1..3 of the town (not
    ///   reserved by a quest), its door's "Buy this house" (<see cref="HouseDoorHandler"/>) at 1,500 + prosperity x 0.6
    ///   denars. The house is reserved for you (native's reservation, so quests choose another), and holds a chest (a
    ///   private stash) and a servant ("open my chest", "I'll sleep here": the town's wait, the natural autosave);
    ///   your spouse and partyless clan members stay there in a town that is not your fief (<see cref="Court"/>);
    /// - your hall (decision 3, proposed): you or your spouse on the throne, your household (a steward: the treasury and
    ///   the town's state; a captain of the guard: the garrison; a chaplain), petitioners on court day (<see cref="Court"/>);
    /// - children (decision 2): as agents only with property_children=1 (off: new to Bannerlord, untested);
    /// - your workshops: a foreman stands in the town by day (culture's shop worker on the workshop's tag), so native's
    ///   own owner talk works ("Hey boss": production, warehouse, selling). He stands at a free town spot until the world
    ///   bake keeps the workshop areas (GAMEPLAY_PLAN Phase 4 fix).
    /// Saved as plain string lists (no new save types: saves still load without the mod).
    /// Round two: rent (house_rent: 30 days for 6 % of the price at the door, paid on at the servant, bought out there too, lapsing with a warning),
    /// the household's daily round (<see cref="HouseholdRound"/>), the children's own lines (<see cref="ChildTalk"/>). Letters at home: <see cref="LetterTable"/>.
    /// </summary>
    public class PropertiesBehavior : CampaignBehaviorBase
    {
        public static PropertiesBehavior Instance => Campaign.Current?.GetCampaignBehavior<PropertiesBehavior>();

        /// <summary>"townId|house_N".</summary>
        private List<string> _houses = new List<string>();
        /// <summary>"townId|house_N|paidUntilDay": houses rented (house_rent), the day number the rent is paid up to.</summary>
        private List<string> _rents = new List<string>();
        private readonly Dictionary<string, ItemRoster> _stash = new Dictionary<string, ItemRoster>();

        public int Foremen { get; private set; }
        public int HouseholdAdded { get; private set; }
        public string LastSpawn { get; private set; }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.LocationCharactersAreReadyToSpawnEvent.AddNonSerializedListener(this, OnLocationReady);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnRentDay);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("cwe_houses", ref _houses);
            dataStore.SyncData("cwe_house_rents", ref _rents);
            if (dataStore.IsLoading && _rents == null) _rents = new List<string>();
            List<string> rows = dataStore.IsSaving ? StashRows() : new List<string>();
            dataStore.SyncData("cwe_house_stash", ref rows);
            if (dataStore.IsLoading)
            {
                if (_houses == null) _houses = new List<string>();
                LoadStash(rows);
            }
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            Household.AddDialogs(starter);
            LetterTable.AddDialogs(starter);
            ChildTalk.AddDialogs(starter);
            foreach (string row in _houses.ToList())
            {
                string[] p = row.Split('|');
                Settlement s = p.Length == 2 ? Settlement.Find(p[0]) : null;
                if (s == null) { _houses.Remove(row); continue; }
                Reserve(s, p[1]);
            }
            foreach (string row in _rents.ToList())
            {
                string[] p = row.Split('|');
                Settlement s = p.Length == 3 ? Settlement.Find(p[0]) : null;
                if (s == null) { _rents.Remove(row); continue; }
                Reserve(s, p[1]);
            }
        }

        // ---------------------------------------------------------------- houses

        public static string[] HouseIds = { "house_1", "house_2", "house_3" };

        /// <summary>The house of the town that is yours: bought, else rented.</summary>
        public string HouseOf(Settlement s) =>
            s == null ? null : _houses.Select(r => r.Split('|')).FirstOrDefault(p => p.Length == 2 && p[0] == s.StringId)?[1] ?? RentedHouse(s);

        private string RentedHouse(Settlement s) =>
            s == null ? null : _rents.Select(r => r.Split('|')).FirstOrDefault(p => p.Length == 3 && p[0] == s.StringId)?[1];

        public IEnumerable<(Settlement Town, string House)> Houses =>
            _houses.Select(r => r.Split('|')).Where(p => p.Length == 2).Concat(_rents.Select(r => r.Split('|')).Where(p => p.Length == 3))
                .Select(p => (Settlement.Find(p[0]), p[1])).Where(x => x.Item1 != null);

        // ---------------------------------------------------------------- rent (house_rent)

        public const int RentDays = HouseRules.RentDays, RentMaxDaysAhead = HouseRules.RentMaxDaysAhead;   // the rules: HouseRules.cs (offline tests)
        public int Rented { get; private set; }
        public int Lapsed { get; private set; }

        private static int Today => (int)Math.Floor(CampaignTime.Now.ToDays);

        /// <summary>The rent for 30 days: 6 % of the house's price, in tens of denars.</summary>
        public static int RentPrice(Settlement s) => HouseRules.RentFor(Price(s));

        /// <summary>Whether the town's house is rented, not bought.</summary>
        public bool IsRented(Settlement s) => s != null && RentedHouse(s) != null && !_houses.Any(r => r.StartsWith(s.StringId + "|"));

        /// <summary>The day number the rent is paid up to (-1: not rented).</summary>
        public int RentPaidUntil(Settlement s)
        {
            string[] p = s == null ? null : _rents.Select(r => r.Split('|')).FirstOrDefault(x => x.Length == 3 && x[0] == s.StringId);
            return p != null && int.TryParse(p[2], out int d) ? d : -1;
        }

        /// <summary>Rents a house of the town for 30 days (the given one, or the first free). False: none free, an enemy town, rent not at hand.</summary>
        public bool Rent(Settlement s, string houseId = null)
        {
            if (!BattleSettings.HouseRent) return false;
            string id = ForSale(s, houseId);
            if (id == null) return false;
            if (s.MapFaction != null && s.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction)) return false;
            int rent = RentPrice(s);
            if (Hero.MainHero.Gold < rent) return false;
            GiveGoldAction.ApplyForCharacterToSettlement(Hero.MainHero, s, rent);
            _rents.Add($"{s.StringId}|{id}|{Today + RentDays}");
            Reserve(s, id);
            Rented++;
            ServantAtOnce(s, id);
            Log.Info($"properties: rented {s.Name}'s {id} for {rent} denars, paid to day {Today + RentDays}");
            InformationManager.DisplayMessage(new InformationMessage($"You rented a house in {s.Name} for {RentDays} days ({rent} denars). A servant keeps it, and your chest is there; pay the servant to go on."));
            return true;
        }

        /// <summary>Pays another 30 days on the rented house (at most 90 days ahead). False: not rented, too far ahead, not enough gold.</summary>
        public bool PayRent(Settlement s)
        {
            string row = s == null ? null : _rents.FirstOrDefault(r => r.StartsWith(s.StringId + "|"));
            if (row == null) return false;
            string[] p = row.Split('|');
            int until = RentPaidUntil(s);
            if (!HouseRules.CanPayAhead(until, Today)) return false;
            int rent = RentPrice(s);
            if (Hero.MainHero.Gold < rent) return false;
            GiveGoldAction.ApplyForCharacterToSettlement(Hero.MainHero, s, rent);
            _rents[_rents.IndexOf(row)] = $"{p[0]}|{p[1]}|{HouseRules.PaidUntilAfterPaying(until, Today)}";
            Log.Info($"properties: rent paid on {s.Name}'s {p[1]} ({rent} denars), now to day {HouseRules.PaidUntilAfterPaying(until, Today)}");
            return true;
        }

        /// <summary>What buying the rented house outright costs: its price less the rent still paid for.</summary>
        public int BuyOutCost(Settlement s)
        {
            return HouseRules.BuyOutCost(Price(s), RentPrice(s), RentPaidUntil(s), Today);
        }

        /// <summary>The tenant buys the house he rents: the lease becomes ownership (the chest and the servant stay).</summary>
        public bool BuyOut(Settlement s)
        {
            string row = s == null ? null : _rents.FirstOrDefault(r => r.StartsWith(s.StringId + "|"));
            if (row == null) return false;
            int cost = BuyOutCost(s);
            if (Hero.MainHero.Gold < cost) return false;
            string house = row.Split('|')[1];
            if (cost > 0) GiveGoldAction.ApplyForCharacterToSettlement(Hero.MainHero, s, cost);
            _rents.Remove(row);
            _houses.Add($"{s.StringId}|{house}");
            Log.Info($"properties: bought out the rented {s.Name} {house} for {cost} denars");
            InformationManager.DisplayMessage(new InformationMessage($"The house in {s.Name} is yours now ({cost} denars)."));
            return true;
        }

        /// <summary>Each day: a warning three days before the rent runs out; when it has, the landlord takes the house back (the chest stays, for you
        /// to come to again by renting or buying a house of the town).</summary>
        private void OnRentDay()
        {
            if (!BattleSettings.HouseRent) return;
            foreach (string row in _rents.ToList())
            {
                string[] p = row.Split('|');
                Settlement s = p.Length == 3 ? Settlement.Find(p[0]) : null;
                if (s == null || !int.TryParse(p[2], out int until)) { _rents.Remove(row); continue; }
                HouseRules.RentDay day = HouseRules.OnRentDay(until, Today);
                if (day == HouseRules.RentDay.Warn) InformationManager.DisplayMessage(new InformationMessage($"The rent of your house in {s.Name} runs out in three days."));
                if (day == HouseRules.RentDay.Lapse)
                {
                    _rents.Remove(row);
                    s.LocationComplex?.GetLocationWithId(p[1])?.RemoveReservation();
                    Lapsed++;
                    Log.Info($"properties: the rent of {s.Name}'s {p[1]} ran out; the house is the landlord's again");
                    InformationManager.DisplayMessage(new InformationMessage($"The rent of your house in {s.Name} has run out: the landlord has taken it back. Your chest waits there for a new lease."));
                }
            }
        }

        public static int Price(Settlement s) =>
            s?.Town == null ? 0 : HouseRules.PriceFor(s.Town.Prosperity);

        /// <summary>A house of the town the player may buy: a house location native has, not reserved by a quest.</summary>
        public string ForSale(Settlement s, string houseId = null)
        {
            if (!BattleSettings.Properties || s == null || !s.IsTown || HouseOf(s) != null || s.LocationComplex == null) return null;
            foreach (string id in houseId != null ? new[] { houseId } : HouseIds)
            {
                Location loc = s.LocationComplex.GetLocationWithId(id);
                if (loc != null && !loc.IsReserved) return id;
            }
            return null;
        }

        /// <summary>Buys a house of the town (the given one, or the first for sale). False: none, an enemy town, not enough gold.</summary>
        public bool Buy(Settlement s, string houseId = null)
        {
            string id = ForSale(s, houseId);
            if (id == null) return false;
            if (s.MapFaction != null && s.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction)) return false;
            int price = Price(s);
            if (Hero.MainHero.Gold < price) return false;
            GiveGoldAction.ApplyForCharacterToSettlement(Hero.MainHero, s, price);
            _houses.Add($"{s.StringId}|{id}");
            Reserve(s, id);
            ServantAtOnce(s, id);
            Log.Info($"properties: bought {s.Name}'s {id} for {price} denars");
            InformationManager.DisplayMessage(new InformationMessage($"You bought a house in {s.Name} for {price} denars. Your servant keeps it, and a chest for your things."));
            return true;
        }

        /// <summary>house_servant_at_once: the servant joins the house's people as it is taken (the people side spawns her when the
        /// player next stands in it); otherwise she waits for the location's next filling (OnLocationReady).</summary>
        private void ServantAtOnce(Settlement s, string id)
        {
            if (!BattleSettings.HouseServantAtOnce || s?.LocationComplex == null) return;
            try { AddHousehold(s, id, HouseholdRole.Servant); }
            catch (Exception e) { Log.Info($"properties: the servant of {s.Name}'s {id} could not be added at once: {e.GetType().Name}: {e.Message}"); }
        }

        private static void Reserve(Settlement s, string id)
        {
            Location loc = s.LocationComplex?.GetLocationWithId(id);
            if (loc == null || loc.IsReserved) return;
            loc.ReserveLocation(new TextObject("{=!}Your house"), new TextObject("{=!}Your house"));
        }

        /// <summary>The house chest of a town (created empty).</summary>
        public ItemRoster StashOf(Settlement s)
        {
            if (s == null) return null;
            if (!_stash.TryGetValue(s.StringId, out ItemRoster r)) _stash[s.StringId] = r = new ItemRoster();
            return r;
        }

        /// <summary>"town|item|modifier|count" for each stack in every house chest.</summary>
        internal List<string> StashRows()
        {
            var rows = new List<string>();
            foreach (var kv in _stash)
            {
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    ItemRosterElement e = kv.Value.GetElementCopyAtIndex(i);
                    if (e.EquipmentElement.Item == null || e.Amount <= 0) continue;
                    rows.Add($"{kv.Key}|{e.EquipmentElement.Item.StringId}|{e.EquipmentElement.ItemModifier?.StringId ?? ""}|{e.Amount}");
                }
            }
            return rows;
        }

        internal void LoadStash(List<string> rows)
        {
            _stash.Clear();
            foreach (string row in rows ?? new List<string>())
            {
                string[] p = row.Split('|');
                if (p.Length != 4 || !int.TryParse(p[3], out int n)) continue;
                ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>(p[1]);
                if (item == null) continue;
                ItemModifier mod = p[2].Length > 0 ? MBObjectManager.Instance.GetObject<ItemModifier>(p[2]) : null;
                if (!_stash.TryGetValue(p[0], out ItemRoster r)) _stash[p[0]] = r = new ItemRoster();
                r.AddToCounts(new EquipmentElement(item, mod), n);
            }
        }

        // ---------------------------------------------------------------- who stands in your places

        /// <summary>A location of the visit is being filled (SettlementPeople fires it per location): your house's
        /// servant, your hall's household, your workshops' foremen.</summary>
        private void OnLocationReady(Dictionary<string, int> free)
        {
            if (!BattleSettings.Properties) return;
            Settlement s = Settlement.CurrentSettlement;
            string here = CampaignMission.Current?.Location?.StringId;
            if (s?.LocationComplex == null || here == null) return;
            try
            {
                if (here == HouseOf(s)) AddHousehold(s, here, HouseholdRole.Servant);
                if (here == "lordshall" && BattleSettings.Court && s.IsFortification && s.OwnerClan == Clan.PlayerClan)
                {
                    AddHousehold(s, here, HouseholdRole.Steward);
                    AddHousehold(s, here, HouseholdRole.Captain);
                    AddHousehold(s, here, HouseholdRole.Chaplain);
                    if (BattleSettings.HallScribe) AddHousehold(s, here, HouseholdRole.Scribe);
                }
                if (here == "center" && s.IsTown && CampaignTime.Now.IsDayTime) AddForemen(s, free);
            }
            catch (Exception e)
            {
                Log.Info($"properties: filling {s.Name} {here} failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private void AddHousehold(Settlement s, string locationId, HouseholdRole role)
        {
            Location loc = s.LocationComplex.GetLocationWithId(locationId);
            if (loc == null || loc.GetCharacterList().Any(lc => Household.Tagged(lc) == role)) return;
            CultureObject c = s.Culture;
            CharacterObject who = role == HouseholdRole.Steward ? c.MerchantNotary : role == HouseholdRole.Captain ? c.Guard
                : role == HouseholdRole.Chaplain ? c.PreacherNotary : role == HouseholdRole.Scribe ? (c.ArtisanNotary ?? c.MerchantNotary) : c.Townswoman;
            if (who == null) return;
            Monster monster = FaceGen.GetMonsterWithSuffix(who.Race, "_settlement");
            Campaign.Current.Models.AgeModel.GetAgeLimitForLocation(who, out int minAge, out int maxAge);
            var lc = new LocationCharacter(new AgentData(new SimpleAgentOrigin(who)).Monster(monster).Age(MBRandom.RandomInt(Math.Max(minAge, 25), Math.Max(maxAge, 30))),
                SandBoxManager.Instance.AgentBehaviorManager.AddFixedCharacterBehaviors, Household.Tag(role), true,
                LocationCharacter.CharacterRelations.Neutral, null, true, afterAgentCreated: a => Household.Register(a, role, s));
            loc.AddCharacter(lc);
            HouseholdAdded++;
            LastSpawn = $"{role} in {s.Name} {locationId}";
            Log.Info($"properties: {LastSpawn}");
        }

        private void AddForemen(Settlement s, Dictionary<string, int> free)
        {
            Location centre = s.LocationComplex.GetLocationWithId("center");
            CharacterObject worker = s.Culture?.ShopWorker;
            if (centre == null || worker == null) return;
            foreach (Workshop w in s.Town.Workshops)
            {
                if (w?.Owner != Hero.MainHero || w.WorkshopType == null) continue;
                // Native adds its workers where the town has usable points for the workshop's tag; none in the world yet.
                if (free != null && free.TryGetValue(w.Tag, out int n) && n > 0) continue;
                if (centre.GetCharacterList().Any(lc => lc.SpecialTargetTag == w.Tag)) continue;
                Monster monster = FaceGen.GetMonsterWithSuffix(worker.Race, "_settlement");
                Campaign.Current.Models.AgeModel.GetAgeLimitForLocation(worker, out int minAge, out int maxAge);
                centre.AddCharacter(new LocationCharacter(new AgentData(new SimpleAgentOrigin(worker)).Monster(monster).Age(MBRandom.RandomInt(minAge, maxAge)),
                    SandBoxManager.Instance.AgentBehaviorManager.AddWandererBehaviors, w.Tag, true, LocationCharacter.CharacterRelations.Neutral, null, true));
                Foremen++;
                LastSpawn = $"foreman of {w.Name} ({w.Tag}) in {s.Name}";
                Log.Info($"properties: {LastSpawn}");
            }
        }
    }
}
