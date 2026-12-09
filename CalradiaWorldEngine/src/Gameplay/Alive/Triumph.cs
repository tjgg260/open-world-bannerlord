using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Baggage;
using CalradiaWorldEngine.Gameplay.People;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Victories that deserve a triumph (battle_settings triumph; CITIES_1200.md 1.3 and 4.6). A kingdom's army wins a field battle of some size
    /// against another realm's, or takes a town: the victory is noted with its general, the prisoners it holds and who rode in it. When the
    /// general (or the army, or the player in it) next enters the kingdom's capital, a triumph is set for the next morning
    /// (the capital: its initial home settlement, Hvalvik for the Nords; triumph_at lists the capitals that hold one). The player, if
    /// the ruler or the general, may also ask for one at his hall's scribe. A triumph not seen within a day is held unseen
    /// (its small effects given). <see cref="Triumph"/> is the scene.
    /// </summary>
    public class TriumphBehavior : CampaignBehaviorBase
    {
        public static TriumphBehavior Instance { get; private set; }
        public static int Noted { get; private set; }
        public static int Scheduled { get; private set; }
        public static string Last { get; private set; } = "";

        public sealed class Pending
        {
            public string Kingdom, Capital, General, Victory;
            public bool PlayerIn;
            public int Men;
            public double Due = -1;          // the day number it is held on; -1: not set yet
            public double Noted;
            public List<(string Id, int Number)> Captives = new List<(string, int)>();

            public string Pack() => string.Join("|", Kingdom, Capital, General ?? "", Victory?.Replace("|", "/") ?? "", PlayerIn ? "1" : "0", Men, Due.ToString("F0"), Noted.ToString("F0"),
                string.Join(",", Captives.Select(c => c.Id + ":" + c.Number)));

            public static Pending Unpack(string s)
            {
                string[] f = s.Split('|');
                if (f.Length < 9) return null;
                var p = new Pending { Kingdom = f[0], Capital = f[1], General = f[2].Length > 0 ? f[2] : null, Victory = f[3], PlayerIn = f[4] == "1" };
                int.TryParse(f[5], out p.Men);
                double.TryParse(f[6], out p.Due);
                double.TryParse(f[7], out p.Noted);
                foreach (string c in f[8].Split(',')) { string[] kv = c.Split(':'); if (kv.Length == 2 && int.TryParse(kv[1], out int n)) p.Captives.Add((kv[0], n)); }
                return p;
            }
        }

        private List<Pending> _pending = new List<Pending>();
        private List<string> _saved = new List<string>();

        public IReadOnlyList<Pending> All => _pending;

        public override void RegisterEvents()
        {
            Instance = this;
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
            CampaignEvents.SettlementEntered.AddNonSerializedListener(this, OnSettlementEntered);
            CampaignEvents.OnSettlementOwnerChangedEvent.AddNonSerializedListener(this, OnOwnerChanged);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDay);
        }

        public override void SyncData(IDataStore dataStore)
        {
            if (dataStore.IsSaving) _saved = _pending.Select(p => p.Pack()).ToList();
            dataStore.SyncData("cwe_triumphs", ref _saved);
            if (dataStore.IsLoading) _pending = (_saved ?? new List<string>()).Select(Pending.Unpack).Where(p => p != null).ToList();
        }

        /// <summary>The capital a kingdom's triumph is held in: its initial home settlement (or seat of the ruling clan) if it is a town it holds.</summary>
        public static Settlement CapitalOf(Kingdom k)
        {
            if (k == null) return null;
            Settlement s = Settlement.All.FirstOrDefault(x => x.IsTown && x.MapFaction == k && People.Districts.IsCapital(x));
            if (s != null) return s;
            s = k.Leader?.HomeSettlement;
            return s != null && s.IsTown && s.MapFaction == k ? s : null;
        }

        /// <summary>Whether a capital holds triumphs (triumph_at: ids, comma separated, or * for every one).</summary>
        public static bool Holds(Settlement capital)
        {
            if (capital == null || !BattleSettings.Triumph) return false;
            string at = BattleSettings.TriumphAt ?? "";
            return at.Trim() == "*" || at.Split(',').Select(x => x.Trim()).Contains(capital.StringId);
        }

        private void OnMapEventEnded(MapEvent e)
        {
            try
            {
                if (!BattleSettings.Triumph || e == null || e.WinningSide == BattleSideEnum.None) return;
                MapEventSide win = e.GetMapEventSide(e.WinningSide);
                MapEventSide lose = e.GetMapEventSide(e.WinningSide == BattleSideEnum.Attacker ? BattleSideEnum.Defender : BattleSideEnum.Attacker);
                MobileParty leader = win.LeaderParty?.MobileParty;
                Kingdom k = leader?.MapFaction as Kingdom;
                if (k == null || !(lose.LeaderParty?.MapFaction is Kingdom enemy) || enemy == k) return;
                int mine = win.Parties.Sum(p => p.Party.NumberOfAllMembers), theirs = lose.Parties.Sum(p => p.Party.NumberOfAllMembers);
                if (mine < 80 || theirs < 50) return;
                Note(k, leader.LeaderHero, win.Parties.Any(p => p.Party == MobileParty.MainParty?.Party), mine, $"the victory over {enemy.Name}", leader.PrisonRoster);
            }
            catch (Exception ex) { Log.Info($"triumph: a battle's end {ex.GetType().Name}: {ex.Message}"); }
        }

        private void OnOwnerChanged(Settlement s, bool openToClaim, Hero newOwner, Hero oldOwner, Hero capturer, ChangeOwnerOfSettlementAction.ChangeOwnerOfSettlementDetail detail)
        {
            try
            {
                if (!BattleSettings.Triumph || s == null || !s.IsTown || detail != ChangeOwnerOfSettlementAction.ChangeOwnerOfSettlementDetail.BySiege) return;
                Kingdom k = (capturer ?? newOwner)?.Clan?.Kingdom;
                if (k == null) return;
                Note(k, capturer ?? newOwner, (capturer ?? newOwner) == Hero.MainHero, 300, $"the taking of {s.Name}", (capturer ?? newOwner).PartyBelongedTo?.PrisonRoster);
            }
            catch (Exception ex) { Log.Info($"triumph: a town taken {ex.GetType().Name}: {ex.Message}"); }
        }

        private void Note(Kingdom k, Hero general, bool playerIn, int men, string what, TroopRoster prisoners)
        {
            Settlement capital = CapitalOf(k);
            if (!Holds(capital)) return;
            var p = new Pending { Kingdom = k.StringId, Capital = capital.StringId, General = general?.StringId, Victory = what, PlayerIn = playerIn, Men = men, Noted = Math.Floor(CampaignTime.Now.ToDays) };
            if (prisoners != null)
            {
                var list = new List<(CharacterObject C, int N)>();
                for (int i = 0; i < prisoners.Count; i++) { TroopRosterElement el = prisoners.GetElementCopyAtIndex(i); if (el.Character != null && el.Number > 0) list.Add((el.Character, el.Number)); }
                foreach (var c in list.OrderByDescending(x => x.C.IsHero).ThenByDescending(x => x.C.Tier).Take(8)) p.Captives.Add((c.C.StringId, Math.Min(c.N, 4)));
            }
            Pending old = _pending.FirstOrDefault(x => x.Kingdom == p.Kingdom);
            if (old != null)
            {
                if (old.Due >= 0 || old.Men > p.Men) return;   // (one already set for the morning, or a greater victory waiting)
                _pending.Remove(old);
            }
            _pending.Add(p);
            Noted++;
            Last = $"{what} ({men} men, {p.Captives.Sum(c => c.Number)} captives): a triumph in {capital.Name} when {(general != null ? general.Name.ToString() : "the army")} returns";
            Log.Info("triumph: " + Last);
        }

        private void OnSettlementEntered(MobileParty party, Settlement settlement, Hero hero)
        {
            try
            {
                if (party == null || settlement == null || !settlement.IsTown) return;
                foreach (Pending p in _pending)
                {
                    if (p.Due >= 0 || p.Capital != settlement.StringId) continue;
                    MobileParty lead = party.Army?.LeaderParty ?? party;
                    bool general = p.General != null && (party.LeaderHero?.StringId == p.General || lead.LeaderHero?.StringId == p.General);
                    bool player = party == MobileParty.MainParty && p.PlayerIn;
                    if (!general && !player) continue;
                    Schedule(p);
                }
            }
            catch (Exception ex) { Log.Info($"triumph: an entry {ex.GetType().Name}: {ex.Message}"); }
        }

        private void Schedule(Pending p)
        {
            p.Due = Math.Floor(CampaignTime.Now.ToDays) + 1;
            Scheduled++;
            Log.Info($"triumph: set for day {p.Due} in {Settlement.Find(p.Capital)?.Name} ({p.Victory})");
            if (Settlement.Find(p.Capital)?.MapFaction == Hero.MainHero.MapFaction)
                InformationManager.DisplayMessage(new InformationMessage($"A triumph is proclaimed in {Settlement.Find(p.Capital)?.Name} for tomorrow morning: {p.Victory}.", new Color(0.9f, 0.85f, 0.6f)));
        }

        /// <summary>The player, ruling the realm or leading its army, asks his hall's scribe for a triumph for the victory noted: held next morning in the capital.</summary>
        public static bool CanAsk(Settlement hall) => Instance != null && hall != null && BattleSettings.Triumph && Instance._pending.Any(p => p.Due < 0 && Mine(p));

        public static bool Ask(Settlement hall)
        {
            Pending p = Instance?._pending.FirstOrDefault(x => x.Due < 0 && Mine(x));
            if (p == null) return false;
            Instance.Schedule(p);
            return true;
        }

        private static bool Mine(Pending p) =>
            p.PlayerIn || p.General == Hero.MainHero.StringId || Hero.MainHero.Clan?.Kingdom?.StringId == p.Kingdom && Hero.MainHero.Clan.Kingdom.Leader == Hero.MainHero;

        /// <summary>A triumph due, at a settlement the player is in: the capital, or the stand-in town while the capital has no plan.</summary>
        public Pending Ready(Settlement s, double today)
        {
            if (s == null) return null;
            // (While the capital has no plan the stand-in holds it instead: the capital's own streets wait for their avenue.)
            return _pending.FirstOrDefault(p => p.Due >= 0 && p.Due <= today && Triumph.VenueOf(p.Capital) == s.StringId);
        }

        public void Done(Pending p, bool seen)
        {
            _pending.Remove(p);
            Settlement capital = Settlement.Find(p.Capital);
            try
            {
                if (capital?.Town != null) capital.Town.Loyalty = Math.Min(100f, capital.Town.Loyalty + (seen ? 4f : 2f));
                Hero general = p.General == null ? null : Hero.FindFirst(h => h.StringId == p.General);
                if (general != null) GainRenownAction.Apply(general, seen ? 8f : 4f, false);
            }
            catch (Exception ex) { Log.Info($"triumph: its effects {ex.GetType().Name}: {ex.Message}"); }
        }

        private void OnDay()
        {
            double today = Math.Floor(CampaignTime.Now.ToDays);
            foreach (Pending p in _pending.ToList())
            {
                if (p.Due >= 0 && p.Due < today) Done(p, false);   // (held unseen)
                else if (p.Due < 0 && today - p.Noted > 16) _pending.Remove(p);
            }
        }
    }

    /// <summary>
    /// The triumph (battle_settings triumph; CITIES_1200.md 1.3 and 4.6): on the morning set, the kingdom's capital -- or the stand-in town
    /// (triumph_standin: Epicrotea's main street stages the Empire's while Diathma has no Mese) -- is decked along the avenue and the army's
    /// column enters by the gate in the order of Choniates' 1167: a cart with the standard and the holy image, the clergy, the campaign's real
    /// captives under guard, the spoils on carts, the notables, the ruler on horseback with his bannermen, the general and his retinue, the
    /// troops in ranks of four. It goes at walking pace to the keep along the avenue (<see cref="TriumphRoute"/>: the plan's way, else any
    /// street of the town's spots), where the bells ring and a thanksgiving is sung; the games are the next day. The people of the town line the
    /// avenue in two rows in a window ahead of the column's head and acclaim it with native's cheer actions as it passes; those behind it go
    /// home. At most triumph_crowd_max live agents in all, marchers and spectators together. The player watches, or -- ruler, general or one of the
    /// army -- takes his place in the column (it waits for him if he lags).
    /// </summary>
    public class Triumph : MissionLogic
    {
        public static Triumph Instance => Mission.Current?.GetMissionBehavior<Triumph>();
        public static bool Enabled => BattleSettings.Triumph;
        /// <summary>Tests: a synthetic triumph at the town the player is in, at once.</summary>
        public static bool TestNow;

        public const float ColumnSpeed = 1.0f, SpectatorAhead = 200f, SpectatorBehind = 35f, SlotGap = 5f;

        private sealed class Marcher
        {
            public Agent Agent;
            public float S, Lat;
            public string Role;
            public CartRig Cart;
            public GameEntity Prop;
            public bool Mounted;
            public float Next;
            public float Behind;     // since when the man has been far from his place (0: not)
        }

        private sealed class Spectator
        {
            public Agent Agent;
            public Vec3 At;
            public float S, Cheer, Pose;
            public bool Arrived, Leaving;
        }

        private TriumphBehavior.Pending _p;
        private Settlement _town;
        private List<Spot> _spots;
        private TriumphRoute _route;
        private readonly List<Marcher> _marchers = new List<Marcher>();
        private readonly Dictionary<long, Spectator> _spectators = new Dictionary<long, Spectator>();
        private readonly HashSet<long> _deadSlots = new HashSet<long>();
        private readonly List<GameEntity> _dress = new List<GameEntity>();
        private readonly List<float> _dressAt = new List<float>();
        private readonly List<Agent> _leavers = new List<Agent>();
        private string _state = "none";   // forming, marching, thanks, ending
        private float _t, _timer, _since, _head, _columnLength, _generalS, _lastBell, _marchTick;
        private bool _announced, _marching, _marchedToEnd, _seen;
        private float _lagSince;
        private int _day = -1;

        public string State => _state;
        public int Marchers => _marchers.Count(m => m.Agent != null && m.Agent.IsActive());
        public int Spectators => _spectators.Values.Count(s => s.Agent != null && s.Agent.IsActive());
        public int Live => Marchers + Spectators;
        public bool Active => _state != "none";
        public bool PlayerMarches => _marching;
        public float Head => _head;
        public float RouteLength => _route?.Length ?? 0f;
        public int Held { get; private set; }
        public int Cheers { get; private set; }
        public string Report { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>The town a capital's triumph is staged in: the capital itself, or while it has no plan (and triumph_standin is on) the Empire's stand-in.</summary>
        public static string StandInFor(string capitalId)
        {
            if (!BattleSettings.TriumphStandin || capitalId != "town_EN2") return null;
            Mission m = Mission.Current;
            return m != null && !TriumphRoute.HasPlan(m, capitalId) ? "town_EN1" : null;
        }

        /// <summary>Where a capital's triumph is held: the stand-in town while the capital has no plan rows (triumph_standin), else the capital.</summary>
        public static string VenueOf(string capitalId) => StandInFor(capitalId) ?? capitalId;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            float period = _state == "marching" || _state == "forming" ? 0.25f : 1f;
            if ((_timer -= dt) > 0f) return;
            _timer = period;
            try { Update(period); }
            catch (Exception e) { Log.Info($"alive: triumph {e.GetType().Name}: {e.Message} at {e.StackTrace?.Replace("\r", "").Replace("\n", " | ")}"); _timer = 5f; if (_state != "none") End(false); }
        }

        protected override void OnEndMission()
        {
            Clear();
            base.OnEndMission();
        }

        private void Update(float dt)
        {
            Agent me = Mission.MainAgent;
            Settlement s = TownLife.Inside;
            if (_leavers.Count > 0) Fade();
            if (_state != "none")
            {
                if (s != _town || me == null || Context.OpenWorldCampaignContext.InPlayerFight || _t - _since > 1500f) { End(_seen && _state != "forming"); return; }
                Run(me, dt);
                return;
            }
            if (!Enabled || me == null || s == null || !s.IsTown || s.IsUnderSiege || Context.OpenWorldCampaignContext.InPlayerFight) return;
            double today = Math.Floor(CampaignTime.Now.ToDays);
            float h = WorkCalendar.Hour;
            TriumphBehavior.Pending p = TestNow ? Synthetic(s) : TriumphBehavior.Instance?.Ready(s, today);
            if (p == null) { _announced = false; return; }
            if (!TestNow)
            {
                if (p.Due > today || h < 6f) return;
                if (h < 9.5f)
                {
                    if (!_announced) { _announced = true; InformationManager.DisplayMessage(new InformationMessage($"Heralds cry a triumph in {s.Name} this morning: {p.Victory}.", new Color(0.9f, 0.85f, 0.6f))); }
                    return;
                }
                if (h >= 16f) { TriumphBehavior.Instance.Done(p, false); return; }
            }
            Begin(s, p, me);
        }

        private TriumphBehavior.Pending Synthetic(Settlement s)
        {
            var p = new TriumphBehavior.Pending
            {
                Kingdom = (s.MapFaction as Kingdom)?.StringId ?? "", Capital = s.StringId, Victory = "a test victory", Men = 200, PlayerIn = true, Due = 0,
            };
            CharacterObject[] captives = { s.Culture?.BasicTroop, s.Culture?.EliteBasicTroop, CharacterObject.Find("looter"), CharacterObject.Find("mountain_bandits_bandit") };
            foreach (CharacterObject c in captives.Where(x => x != null)) p.Captives.Add((c.StringId, 3));
            TestNow = false;
            return p;
        }

        // ---------------------------------------------------------------- forming the column

        private void Begin(Settlement s, TriumphBehavior.Pending p, Agent me)
        {
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            List<Spot> spots = TownLife.SpotsOf(Mission, s);
            if (loader == null || !loader.StreamComplete(s.StringId) || spots == null) return;
            TriumphRoute route = TriumphRoute.For(Mission, s, loader, spots);
            if (route == null)
            {
                Log.Info($"alive: no avenue for a triumph in {s.Name} (no plan rows, no street of spots from a gate to the keep)");
                TriumphBehavior.Instance?.Done(p, false);
                return;
            }
            Kingdom k = Kingdom.All.FirstOrDefault(x => x.StringId == p.Kingdom) ?? s.MapFaction as Kingdom;
            CultureObject culture = k?.Culture ?? s.Culture;
            _p = p; _town = s; _spots = spots; _route = route;
            _head = 0f;
            _edge.Clear();
            _deadSlots.Clear();
            _since = _t;
            _marching = _marchedToEnd = _seen = false;
            _lastBell = _t;
            _day = (int)CampaignTime.Now.ToDays;
            Compose(culture, p, k, me);
            if (_marchers.Count < 6) { Log.Info("alive: a triumph could not be formed"); Clear(); TriumphBehavior.Instance?.Done(p, false); return; }
            _state = "forming";
            _seen = true;
            Held++;
            Report = $"{s.Name}: {_marchers.Count} marchers for {p.Victory}, avenue {route.Length:F0} m {(route.FromPlan ? "(plan)" : "(spots)")}, column {_columnLength:F0} m";
            Log.Info("alive: triumph -- " + Report);
            Gameplay.Festivals.Festivals.RingBells(route.Points[0] + new Vec3(0f, 0f, 20f));
            InformationManager.DisplayMessage(new InformationMessage($"The army enters {s.Name} in triumph: {p.Victory}.", new Color(0.9f, 0.85f, 0.6f)));
        }

        private CharacterObject Knight(CultureObject c) =>
            CharacterObject.All.Where(x => x.Culture == c && !x.IsHero && x.IsMounted && x.Tier >= 4).OrderBy(x => x.Tier).FirstOrDefault() ??
            CharacterObject.All.Where(x => x.Culture == c && !x.IsHero && x.IsMounted).OrderByDescending(x => x.Tier).FirstOrDefault();

        private void Compose(CultureObject culture, TriumphBehavior.Pending p, Kingdom k, Agent me)
        {
            int cap = BattleSettings.TriumphCrowdMax;
            float cursor = 0f;
            CharacterObject townsman = _town.Culture?.Townsman ?? culture?.Townsman;
            CharacterObject priest = townsman;
            CharacterObject knight = Knight(culture) ?? culture?.EliteBasicTroop ?? townsman;
            CharacterObject basic = culture?.BasicTroop ?? townsman;
            CharacterObject elite = culture?.EliteBasicTroop ?? basic;

            // 1. The holy image: a cart with the standard, two men leading it, then the clergy.
            AddCart("image", 0f, "dragon_banner_large", "flag_pole_big_sergeant_a");
            AddMan("handler", townsman, 1.8f, -0.9f, false, false);
            AddMan("handler", townsman, 1.8f, 0.9f, false, false);
            cursor = -7.5f;
            AddMan("priest", priest, cursor, -0.8f, false, false);
            AddMan("priest", priest, cursor, 0.8f, false, false);
            cursor -= 3.5f;

            // 2. The captives, in two files, guards at the sides.
            var captives = new List<CharacterObject>();
            foreach (var (id, n) in p.Captives)
            {
                CharacterObject c = CharacterObject.Find(id);
                for (int i = 0; i < n && c != null; i++) captives.Add(c);
            }
            captives = captives.Take(Math.Max(0, Math.Min(18, cap / 20))).ToList();
            for (int i = 0; i < captives.Count; i++)
            {
                AddMan("captive", captives[i], cursor - (i / 2) * 1.7f, i % 2 == 0 ? -1.0f : 1.0f, false, false);
                if (i % 3 == 0) AddMan("guard", basic, cursor - (i / 2) * 1.7f, i % 2 == 0 ? -2.5f : 2.5f, false, true);
            }
            cursor -= (captives.Count + 1) / 2 * 1.7f + 4f;

            // 3. The spoils: carts piled with the enemy's gear, each led by a man.
            int carts = captives.Count > 0 || p.Men >= 150 ? 3 : 2;
            string[] heaps = { "bd_cart_heap_a", "bd_cart_heap_b", "bd_cart_heap_e", "bd_cart_heap_d" };
            for (int i = 0; i < carts; i++)
            {
                AddCart("spoils", cursor, heaps[i % heaps.Length]);
                AddMan("handler", townsman, cursor + 1.8f, 0f, false, false);
                cursor -= 9f;
            }

            // 4. Notables of the city on foot.
            for (int i = 0; i < 6; i++) AddMan("notable", townsman, cursor - (i / 2) * 1.9f, i % 2 == 0 ? -1.1f : 1.1f, false, false);
            cursor -= 3 * 1.9f + 4f;

            // 5. The ruler on horseback between two bannermen, then the general and his retinue.
            AddMan("ruler", knight, cursor, 0f, true, true);
            AddMan("bannerman", elite, cursor + 0.5f, -2.4f, true, true);
            AddMan("bannerman", elite, cursor + 0.5f, 2.4f, true, true);
            cursor -= 6f;
            _generalS = -cursor;
            AddMan("general", knight, cursor, 0f, true, true);
            AddMan("retinue", knight, cursor - 1.5f, -2.2f, true, true);
            AddMan("retinue", knight, cursor - 1.5f, 2.2f, true, true);
            cursor -= 7f;

            // 6. The troops, in ranks of four: what the crowd's cap leaves, up to 40% of it for the column.
            int budget = (int)(cap * 0.4f) - _marchers.Count;
            int rows = Math.Max(4, Math.Min(32, budget / 4));
            float[] lat = { -2.4f, -0.8f, 0.8f, 2.4f };
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < 4; c++)
                    AddMan("troop", (r + c) % 3 == 0 ? elite : basic, cursor - r * 1.5f, lat[c], false, true);
            _columnLength = -(cursor - rows * 1.5f);
        }

        private void AddMan(string role, CharacterObject c, float s, float lat, bool mounted, bool armour)
        {
            if (c == null) return;
            _marchers.Add(new Marcher { Role = role, S = -s, Lat = lat, Mounted = mounted, Agent = null, Next = 0f, Prop = null, Cart = null, });
            _marchers[_marchers.Count - 1].Cart = null;
            _pendingSpawn.Add((_marchers[_marchers.Count - 1], c, armour));
        }

        private void AddCart(string role, float s, params string[] prefabs)
        {
            CartRig cart = CartRig.Create(Mission.Scene, _route.Points[0].AsVec2);
            if (!cart.Valid) return;
            string prefab = prefabs.FirstOrDefault(n => GameEntity.PrefabExists(n));
            GameEntity prop = null;
            if (prefab != null) { try { prop = GameEntity.Instantiate(Mission.Scene, prefab, true); } catch (Exception) { } }
            _marchers.Add(new Marcher { Role = role, S = -s, Cart = cart, Prop = prop });
        }

        // (Marchers are made over the first ticks of forming, a few a tick, so a column of 150 does not cost a frame.)
        private readonly List<(Marcher M, CharacterObject C, bool Armour)> _pendingSpawn = new List<(Marcher, CharacterObject, bool)>();
        private int _spawnedMarchers;

        private void SpawnSome(int count)
        {
            Vec3 gate = _route.Points[0];
            while (count-- > 0 && _pendingSpawn.Count > 0)
            {
                var (m, c, armour) = _pendingSpawn[0];
                _pendingSpawn.RemoveAt(0);
                // From a place out of sight near the gate (the way in), walking to its slot.
                Spot from = HourScene.Home(_spots, gate, _spawnedMarchers % 12);
                Vec3 at = from != null ? from.At : gate;
                m.Agent = SpawnMan(c, AlivePeople.Ground(Mission, at), (gate - at).AsVec2, m.Mounted, armour);
                if (m.Agent == null) { _marchers.Remove(m); continue; }
                _spawnedMarchers++;
                Slot(m, out Vec3 target);
                Go(m, target, m.Mounted ? 3f : 1.8f);
            }
        }

        /// <summary>Sends a marcher to a place: a man on foot as everyone in town; a rider as native's horse race does (a scripted position that
        /// never slows down, the speed limit set on the horse).</summary>
        private void Go(Marcher m, Vec3 to, float speed)
        {
            Agent a = m.Agent;
            if (a.MountAgent == null) { m.Mounted = false; TownLife.GoTo(Mission, a, to, speed); return; }
            var wp = new WorldPosition(Mission.Scene, AlivePeople.Ground(Mission, to));
            a.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NeverSlowDown);
            a.MountAgent.SetMaximumSpeedLimit(speed, false);
        }

        private Agent SpawnMan(CharacterObject c, Vec3 at, Vec2 dir, bool mounted, bool armour)
        {
            try
            {
                Equipment eq = (armour ? c.FirstBattleEquipment : (c.RandomCivilianEquipment ?? c.FirstBattleEquipment)).Clone();
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) eq[i] = EquipmentElement.Invalid;
                if (!mounted || eq[EquipmentIndex.Horse].IsEmpty) { mounted = false; eq[EquipmentIndex.Horse] = EquipmentElement.Invalid; eq[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid; }
                Vec2 d = dir.LengthSquared > 0.01f ? dir.Normalized() : new Vec2(0f, 1f);
                var data = new AgentBuildData(c).Team(global::CalradiaWorldEngine.Gameplay.Battle.CiviliansTeam.Or(Mission.PlayerTeam)).TroopOrigin(new SideOrigin(c)).Equipment(eq)
                    .InitialPosition(in at).InitialDirection(in d).Controller(AgentControllerType.AI).NoHorses(!mounted).CivilianEquipment(!armour);
                // (A rider takes the race riders' path -- the character's own monster, the horse from its equipment; a man on foot the town cast's monster.)
                if (!mounted) data = data.Monster(TaleWorlds.Core.FaceGen.GetBaseMonsterFromRace(c.Race));
                Agent a = Mission.SpawnAgent(data);
                if (a == null) return null;
                AlivePeople.NavigatorOf(a);
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"alive: a triumph marcher ({c?.StringId}) failed: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        /// <summary>The place of a marcher now: where the column's head, less his distance behind it, is on the avenue, abreast by his side.</summary>
        private void Slot(Marcher m, out Vec3 at)
        {
            float s = Math.Max(BattleSettings.TriumphFormBehind ? float.MinValue : 0f, Math.Min(_route.Length, _head - m.S + (m.Agent != null ? 2f : 0f)));
            Vec3 p = Along(s, out Vec2 dir);
            Vec2 side = new Vec2(-dir.y, dir.x);
            at = p + (side * m.Lat).ToVec3();
        }

        /// <summary>A point of the avenue at distance s from the gate; behind the gate (s below 0, triumph_form_behind: the ranks not yet
        /// on the avenue) back along its first leg, so the column forms as a column, not as a scrum on one line at the gate (the NPC audit's
        /// item 67).</summary>
        private Vec3 Along(float s, out Vec2 dir)
        {
            Vec3 p = _route.Sample(Math.Max(0f, s), out dir);
            if (s >= 0f) return p;
            Vec2 back = p.AsVec2 - dir * -s;
            return new Vec3(back.x, back.y, Mission.Scene.GetTerrainHeight(back, true));
        }

        // ---------------------------------------------------------------- running

        private void Run(Agent me, float dt)
        {
            switch (_state)
            {
                case "forming":
                    SpawnSome(6);
                    Guard();
                    PlaceCarts();
                    Dress();
                    Spectate(me);
                    int placed = _marchers.Count(m => m.Agent != null && m.Agent.IsActive() && m.Cart == null && (m.Agent.Position.AsVec2 - SlotPoint(m).AsVec2).Length < 3.5f);
                    int men = _marchers.Count(m => m.Cart == null);
                    if (_pendingSpawn.Count == 0 && (placed >= men * 0.7f || _t - _since > 70f)) { _state = "marching"; _since = _t; Log.Info("alive: the triumph sets out"); }
                    break;
                case "marching":
                    Advance(me, dt);
                    PlaceCarts();
                    Steer();
                    Guard();
                    Dress();
                    Spectate(me);
                    if (_t - _lastBell > 60f) { _lastBell = _t; Gameplay.Festivals.Festivals.RingBells(_route.Sample(_head, out _) + new Vec3(0f, 0f, 20f)); }
                    if (_head >= _route.Length - 6f)
                    {
                        _state = "thanks";
                        _since = _t;
                        _marchedToEnd = _marching;
                        Gameplay.Festivals.Festivals.RingBells(_route.Sample(_route.Length, out _) + new Vec3(0f, 0f, 20f));
                        // (The riders stand where they are: a scripted position that never slows down would keep them circling their last place.)
                        foreach (Marcher m in _marchers.Where(x => x.Agent != null && x.Agent.IsActive() && x.Mounted)) m.Agent.DisableScriptedMovement();
                        foreach (Marcher m in _marchers.Where(x => x.Agent != null && x.Agent.IsActive() && (x.Role == "priest" || x.Role == "ruler" || x.Role == "general")))
                        { TownLife.Stop(m.Agent); if (!m.Mounted) TownLife.Pose(m.Agent, "act_main_story_conspirator_kneel_down_1", "act_main_story_conspirator_kneel_down_2"); }
                        InformationManager.DisplayMessage(new InformationMessage($"At the keep of {_town.Name} the thanksgiving is sung. A feast is held in the hall tonight, and the games are tomorrow.", new Color(0.9f, 0.85f, 0.6f)));
                    }
                    break;
                case "thanks":
                    Guard();
                    PlaceCarts();
                    Spectate(me);
                    if (_t - _since > 50f) End(true);
                    break;
                case "ending":
                    break;
            }
        }

        private Vec3 SlotPoint(Marcher m) { Slot(m, out Vec3 at); return at; }

        private void Advance(Agent me, float dt)
        {
            float speed = ColumnSpeed;
            // The player in the column: the army waits for a lagging man, and hurries if he strides ahead.
            if (!_marching)
            {
                float ps = _route.Project(me.Position.AsVec2);
                Vec3 on = _route.Sample(ps, out _);
                bool eligible = _p.PlayerIn || _p.General == Hero.MainHero.StringId;
                if (eligible && (on.AsVec2 - me.Position.AsVec2).Length < 6f && ps <= _head + 3f && ps >= _head - _columnLength - 4f)
                {
                    _marching = true;
                    InformationManager.DisplayMessage(new InformationMessage("You take your place in the column of the army."));
                }
            }
            else
            {
                float ps = _route.Project(me.Position.AsVec2);
                Vec3 on = _route.Sample(ps, out _);
                bool off = (on.AsVec2 - me.Position.AsVec2).Length > 12f;
                if (off) { if (_lagSince <= 0f) _lagSince = _t; if (_t - _lagSince > 25f) { _marching = false; _lagSince = 0f; } }
                else _lagSince = 0f;
                if (ps < _head - _generalS - 10f) speed = 0f;      // wait for him
                else if (ps > _head + 2f) speed = 1.5f;
            }
            _head = Math.Min(_route.Length, _head + speed * dt);
        }

        /// <summary>The marchers walk to their places (each every second, staggered), the mounted at the column's pace.</summary>
        private void Steer()
        {
            _marchTick++;
            int phase = (int)(_marchTick % 4);
            for (int i = 0; i < _marchers.Count; i++)
            {
                Marcher m = _marchers[i];
                if (m.Cart != null || m.Agent == null || !m.Agent.IsActive() || i % 4 != phase) continue;
                Slot(m, out Vec3 target);
                float d = (m.Agent.Position.AsVec2 - target.AsVec2).Length;
                if (d < 0.8f && _head >= _route.Length - 6f) continue;
                Go(m, target, d > 6f ? (m.Mounted ? 3.5f : 2.4f) : (m.Mounted ? 1.7f : 1.5f));
            }
        }

        private float _guardAt;

        /// <summary>Once a second: a rider whose horse is gone is a man on foot; a man far from his place for ten seconds, or off the navmesh, is
        /// brought to it (unseen, or after twenty-five seconds whatever is seen); the ruler or the general lost or gone ends the triumph with a
        /// word, and the column goes home.</summary>
        private void Guard()
        {
            if (_t < _guardAt) return;
            _guardAt = _t + 1f;
            foreach (Marcher m in _marchers.ToList())
            {
                if (m.Cart != null || m.Agent == null) continue;
                if (!m.Agent.IsActive())
                {
                    _marchers.Remove(m);
                    if (m.Role == "ruler" || m.Role == "general")
                    {
                        InformationManager.DisplayMessage(new InformationMessage("The procession breaks off."));
                        Log.Info($"alive: the triumph's {m.Role} is gone -- it ends");
                        End(true);
                        return;
                    }
                    continue;
                }
                if (m.Mounted && m.Agent.MountAgent == null) m.Mounted = false;   // (thrown, or his horse killed: he walks)
                Slot(m, out Vec3 target);
                float d = (m.Agent.Position.AsVec2 - target.AsVec2).Length;
                var face = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref face, m.Agent.Position + new Vec3(0f, 0f, 0.5f), true);
                bool off = !face.IsValid() && !m.Mounted;   // (a rider's position is the saddle's: only the men on foot are checked on the mesh)
                bool far = d > (m.Mounted ? 22f : 14f) && _state == "marching";
                if (far || off) { if (m.Behind <= 0f) m.Behind = _t; } else m.Behind = 0f;
                if (m.Behind > 0f && (_t - m.Behind > 25f || _t - m.Behind > 10f && AlivePeople.Hidden(m.Agent.Position) && AlivePeople.Hidden(target)))
                {
                    m.Agent.TeleportToPosition(AlivePeople.Ground(Mission, target));
                    m.Behind = 0f;
                    Rescued++;
                }
            }
        }

        public int Rescued { get; private set; }

        private void PlaceCarts()
        {
            foreach (Marcher m in _marchers)
            {
                if (m.Cart == null) continue;
                float s = Math.Max(BattleSettings.TriumphFormBehind ? float.MinValue : 0f, Math.Min(_route.Length, _head - m.S));
                Vec3 p = Along(s, out Vec2 dir);
                m.Cart.Place(Mission.Scene, p.AsVec2, dir);
                if (m.Prop != null && m.Cart.Body != null)
                {
                    MatrixFrame f = m.Cart.Body.GetGlobalFrame();
                    f.origin += new Vec3(0f, 0f, m.Role == "image" ? 1.0f : 0.6f);
                    m.Prop.SetGlobalFrame(in f);
                }
            }
        }

        // ---------------------------------------------------------------- the crowd along the avenue

        private static long Key(int k, int side, int row) => (long)k * 8 + (side > 0 ? 4 : 0) + row;

        /// <summary>The navmesh at a point and its height (within 1.5 m of the reference height: not a roof, not a cellar).</summary>
        private bool NavZ(Vec3 q, float refZ, out float z)
        {
            z = float.NaN;
            var face = PathFaceRecord.NullFaceRecord;
            Mission.Scene.GetNavMeshFaceIndex(ref face, q + new Vec3(0f, 0f, 0.5f), true);
            if (!face.IsValid()) return false;
            z = new WorldPosition(Mission.Scene, q + new Vec3(0f, 0f, 0.5f)).GetNavMeshZ();
            return !float.IsNaN(z) && Math.Abs(z - refZ) <= 1.5f;
        }

        private readonly Dictionary<long, float> _edge = new Dictionary<long, float>();

        /// <summary>How far from the avenue's centreline the navmesh goes on one side at a slot, unbroken from 1.5 m out (scanned every 0.75 m up to
        /// the avenue's half width and a bit): where the street ends and the wall stands. 0: none.</summary>
        private float Edge(int k, int side)
        {
            long key = k * 2L + (side > 0 ? 1 : 0);
            if (_edge.TryGetValue(key, out float w)) return w;
            Vec3 p = _route.Sample(k * SlotGap + 2f, out Vec2 dir);
            Vec2 normal = new Vec2(-dir.y, dir.x) * side;
            float last = 0f, limit = Math.Max(10f, _route.HalfWidth + 2f);
            for (float lat = 1.5f; lat <= limit; lat += 0.75f)
            {
                if (NavZ(p + (normal * lat).ToVec3(), p.z, out _)) last = lat;
                else if (last > 0f) break;
            }
            return _edge[key] = last;
        }

        /// <summary>A spectator's place: at the street's edge for the first row, a step in for the second, on the navmesh at its own height;
        /// false where the street is too narrow to hold both the column and a crowd (under 2.9 m from the centre).</summary>
        private bool SpectatorPoint(int k, float s, int side, int row, out Vec3 at, out Vec2 towards)
        {
            at = Vec3.Invalid;
            Vec3 p = _route.Sample(s, out Vec2 dir);
            Vec2 normal = new Vec2(-dir.y, dir.x) * side;
            towards = new Vec2(-normal.x, -normal.y);
            float w = Edge(k, side);
            float lat = row == 0 ? w : w - 1.1f;
            if (lat < 2.9f) return false;
            lat = Math.Min(lat, Math.Max(_route.HalfWidth, 5f) + 3f);
            Vec3 q = p + (normal * lat).ToVec3();
            if (!NavZ(q, p.z, out float z))
            {
                // (Not on the mesh after all, a step off the scan's grid: the last good step in.)
                q = p + (normal * (lat - 0.75f)).ToVec3();
                if (lat - 0.75f < 2.9f || !NavZ(q, p.z, out z)) return false;
            }
            at = new Vec3(q.x, q.y, z);
            return true;
        }

        private void Spectate(Agent me)
        {
            // The slots in the window ahead of the head and a little behind it.
            int lo = Math.Max(0, (int)((_head - SpectatorBehind) / SlotGap)), hi = (int)((Math.Min(_route.Length, _head + SpectatorAhead)) / SlotGap);
            int spawnsLeft = _state == "forming" ? 6 : 4;
            int room = BattleSettings.TriumphCrowdMax - Live;
            for (int k = lo; k <= hi && spawnsLeft > 0 && room > 0; k++)
            {
                for (int side = -1; side <= 1; side += 2)
                    for (int row = 0; row < 2 && spawnsLeft > 0 && room > 0; row++)
                    {
                        long key = Key(k, side, row);
                        if (_spectators.ContainsKey(key) || _deadSlots.Contains(key)) continue;
                        float s = k * SlotGap + (row * 1.7f) + (side > 0 ? 1.4f : 0f);
                        if (!SpectatorPoint(k, s, side, row, out Vec3 at, out Vec2 towards)) { _deadSlots.Add(key); continue; }
                        Spot from = HourScene.Home(_spots, at, (k + row) % 5);
                        if (from == null) continue;
                        AlivePeople.Kind kind = TownLife.Rng.Next(8) == 0 ? AlivePeople.Kind.Child : AlivePeople.Kind.Adult;
                        Agent a = AlivePeople.Spawn(Mission, _town, kind, AlivePeople.Ground(Mission, from.At), (at - from.At).AsVec2);
                        if (a == null) { _deadSlots.Add(key); continue; }
                        _spectators[key] = new Spectator { Agent = a, At = at, S = s, Cheer = _t + 1f + (float)TownLife.Rng.NextDouble() * 3f };
                        TownLife.GoTo(Mission, a, at, kind == AlivePeople.Kind.Child ? -1f : 1.5f);
                        spawnsLeft--;
                        room--;
                    }
            }
            foreach (var kv in _spectators.ToList())
            {
                Spectator sp = kv.Value;
                if (sp.Agent == null || !sp.Agent.IsActive()) { _spectators.Remove(kv.Key); _deadSlots.Add(kv.Key); continue; }
                if (!sp.Leaving && sp.S < _head - SpectatorBehind) { sp.Leaving = true; sp.Agent.SetActionChannel(0, ActionIndexCache.act_none, true); Vec3 to = TownLife.HiddenSpot(_spots, sp.Agent.Position); if (to.IsValid) TownLife.GoTo(Mission, sp.Agent, to, 1.4f); }
                if (sp.Leaving)
                {
                    if (AlivePeople.Hidden(sp.Agent.Position)) { sp.Agent.FadeOut(false, true); _spectators.Remove(kv.Key); }
                    continue;
                }
                if (!sp.Arrived)
                {
                    if ((sp.Agent.Position.AsVec2 - sp.At.AsVec2).Length < 1.2f) { sp.Arrived = true; sp.Agent.DisableScriptedMovement(); TownLife.Face(sp.Agent, _route.Sample(sp.S, out _)); }
                    else continue;
                }
                // Cheering as the head comes near, then the column; a pose lasts two and a half seconds.
                if (sp.Pose > 0f && _t > sp.Pose) { sp.Agent.SetActionChannel(0, ActionIndexCache.act_none, true); sp.Pose = 0f; }
                if (_state == "marching" && _t >= sp.Cheer && Math.Abs(sp.S - _head) < 60f + _columnLength * 0.5f && sp.S > _head - _columnLength - 15f && sp.Pose <= 0f)
                {
                    TownLife.Face(sp.Agent, _route.Sample(sp.S, out _));
                    TownLife.Pose(sp.Agent, "act_cheer_1", "act_taunt_cheer_2", "act_taunt_cheer_3", "act_taunt_cheer_4", "act_cheering_low_01");
                    sp.Pose = _t + 2.5f;
                    sp.Cheer = _t + 3f + (float)TownLife.Rng.NextDouble() * 5f;
                    Cheers++;
                }
            }
        }

        // ---------------------------------------------------------------- dressing

        private static readonly string[] Banners = { "gonfalon_banner", "swallowtail_banner", "bd_banner_b" };

        /// <summary>Banners and gonfalons on both sides of the avenue every fourteen metres within the window of the head; taken down behind it.</summary>
        private void Dress()
        {
            if (_route == null) return;
            for (int i = _dress.Count - 1; i >= 0; i--)
            {
                if (_dressAt[i] < _head - 50f || _dress[i] == null) { try { _dress[i]?.Remove(0); } catch (Exception) { } _dress.RemoveAt(i); _dressAt.RemoveAt(i); }
            }
            string prefab = Banners.FirstOrDefault(n => GameEntity.PrefabExists(n));
            if (prefab == null) return;
            for (float s = (float)Math.Ceiling(Math.Max(0f, _head - 40f) / 14f) * 14f; s < Math.Min(_route.Length, _head + SpectatorAhead + 60f) && _dress.Count < 50; s += 14f)
            {
                if (_dressAt.Any(x => Math.Abs(x - s) < 1f)) continue;
                for (int side = -1; side <= 1; side += 2)
                {
                    Vec3 p = _route.Sample(s, out Vec2 dir);
                    Vec2 normal = new Vec2(-dir.y, dir.x) * side;
                    float edge = Edge((int)(s / SlotGap), side);
                    if (edge < 2f) continue;
                    Vec3 at = p + (normal * (edge - 0.2f)).ToVec3();
                    try
                    {
                        MatrixFrame f = MatrixFrame.Identity;
                        f.origin = at;
                        f.rotation.RotateAboutUp((float)Math.Atan2(normal.x, -normal.y));
                        GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, f, true);
                        if (e != null) { _dress.Add(e); _dressAt.Add(s); }
                    }
                    catch (Exception) { }
                }
            }
        }

        // ---------------------------------------------------------------- the end

        private void End(bool seen)
        {
            if (_state == "none") return;
            TriumphBehavior.Pending p = _p;
            _state = "ending";
            foreach (Marcher m in _marchers)
            {
                if (m.Agent != null && m.Agent.IsActive())
                {
                    TownLife.Stop(m.Agent);
                    Vec3 to = TownLife.HiddenSpot(_spots, m.Agent.Position);
                    if (to.IsValid && _town == TownLife.Inside) { Go(m, to, m.Mounted ? 3f : 1.6f); _leavers.Add(m.Agent); }
                    else m.Agent.FadeOut(true, true);
                }
                m.Cart?.Remove();
                try { m.Prop?.Remove(0); } catch (Exception) { }
            }
            _marchers.Clear();
            foreach (Spectator sp in _spectators.Values)
                if (sp.Agent != null && sp.Agent.IsActive())
                {
                    sp.Agent.SetActionChannel(0, ActionIndexCache.act_none, true);
                    Vec3 to = TownLife.HiddenSpot(_spots, sp.Agent.Position);
                    if (to.IsValid && _town == TownLife.Inside) { TownLife.GoTo(Mission, sp.Agent, to, 1.4f); _leavers.Add(sp.Agent); }
                    else sp.Agent.FadeOut(true, true);
                }
            _spectators.Clear();
            _deadSlots.Clear();
            _edge.Clear();
            foreach (GameEntity e in _dress) { try { e?.Remove(0); } catch (Exception) { } }
            _dress.Clear();
            _dressAt.Clear();
            _pendingSpawn.Clear();
            if (_marchedToEnd) { try { GainRenownAction.Apply(Hero.MainHero, 4f, false); } catch (Exception) { } InformationManager.DisplayMessage(new InformationMessage("You marched with the army to the keep: the city remembers.")); }
            TriumphBehavior.Instance?.Done(p, seen);
            Log.Info($"alive: the triumph at {_town?.Name} is over ({(seen ? "held" : "cut short")}; player {(_marchedToEnd ? "marched" : "watched")}; {Cheers} cheers)");
            _state = "none";
            _p = null;
            _marching = false;
            _route = null;
            // (The leavers fade where they are hidden: a few seconds' walk; checked in Tick below.)
        }

        /// <summary>Those sent home when it ended fade once hidden.</summary>
        private void Fade()
        {
            foreach (Agent a in _leavers.ToList())
            {
                if (a == null || !a.IsActive()) { _leavers.Remove(a); continue; }
                if (AlivePeople.Hidden(a.Position)) { a.FadeOut(false, true); _leavers.Remove(a); }
            }
        }

        private void Clear()
        {
            foreach (Marcher m in _marchers)
            {
                try { if (m.Agent != null && m.Agent.IsActive()) m.Agent.FadeOut(true, true); } catch (Exception) { }
                m.Cart?.Remove();
                try { m.Prop?.Remove(0); } catch (Exception) { }
            }
            _marchers.Clear();
            foreach (Spectator sp in _spectators.Values) { try { if (sp.Agent != null && sp.Agent.IsActive()) sp.Agent.FadeOut(true, true); } catch (Exception) { } }
            _spectators.Clear();
            foreach (Agent a in _leavers) { try { if (a.IsActive()) a.FadeOut(true, true); } catch (Exception) { } }
            _leavers.Clear();
            foreach (GameEntity e in _dress) { try { e?.Remove(0); } catch (Exception) { } }
            _dress.Clear();
            _dressAt.Clear();
            _pendingSpawn.Clear();
        }
    }
}
