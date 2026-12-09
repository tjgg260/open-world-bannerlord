using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Interaction;
using HarmonyLib;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Looting
{
    /// <summary>
    /// Physical looting and captured horses (GAMEPLAY_PLAN wishlist; battle_settings physical_loot, off by default until
    /// the smoke test). The spoils stay native and are not doubled: the player's battle ends natively (OpenWorldBattles
    /// hands the result to PlayerEncounter), and when the encounter reaches its loot step (PlayerEncounter.DoLootInventory,
    /// v1.5.5: the loot screen on RosterToReceiveLootItems) the prefix (<see cref="LootPatches"/>) takes that roster
    /// instead of showing the screen, and lays it on the field:
    /// <list type="bullet">
    /// <item>horse items go to the riderless horses of the fight (a horse of the same kind first, with its harness);</item>
    /// <item>everything else is shared out over the enemy fallen of the fight (their bodies stay where they fell);</item>
    /// <item>on foot at a body, the use key searches it: the native loot screen on that body's share (what is left stays
    /// on the body);</item>
    /// <item>a riderless horse can be mounted (native mounting) or, from the saddle, led to the herd ("Lead the horse to
    /// your herd"): its share joins the party's goods; a horse the loot had no item for (one more than native gave) brings
    /// its own horse and harness -- caught by hand, so it is the player's;</item>
    /// <item>the player's men strip the bodies and round up the horses a few at a time while the player stays near;</item>
    /// <item>walking <see cref="LeaveMetres"/> away, or <see cref="FieldSeconds"/> on, the men bring in what is left: the
    /// party ends up with exactly the native loot, plus the horses caught by hand.</item>
    /// </list>
    /// A battle with no fallen recorded here (a simulation) keeps the native loot screen.
    /// </summary>
    public class LootField : MissionLogic
    {
        public static bool Enabled => BattleSettings.PhysicalLoot;
        public static bool PursesOn => Enabled && BattleSettings.LootPurses;
        public static bool OwnKitOn => Enabled && BattleSettings.LootOwnFallen;
        /// <summary>loot_bodies (tools/design/LOOT_AND_AMBUSH.md): 1 each piece of native's loot on a man who wore it; 2 the dead carry
        /// all they wore (<see cref="LayWholeKits"/>).</summary>
        public static bool BodiesOn => Enabled && BattleSettings.LootBodies > 0;
        public static LootField Instance => Mission.Current?.GetMissionBehavior<LootField>();

        public const float SearchMetres = 2.2f, LeaveMetres = 400f, FieldSeconds = 480f, HorseRadius = 300f, ReachMetres = 3f;
        public const float StuckSeconds = 20f;
        public const int MaxBodies = 200, StrippersAtOnce = 2, WranglersAtOnce = 1;

        public sealed class Body
        {
            public Vec3 At;
            public ItemRoster Items = new ItemRoster();
            public Agent Stripper;
            public float Closest, ClosestAt;   // the stripper's progress: nearest he came, and when
            public int Count => Items.Sum(e => e.Amount);
            public int Gold;                   // a purse: its share of the gold the defeated lost (native PlunderedGold)
            public bool Own;                   // one of the player's own fallen, with a piece of his kit
            public List<ItemObject> Worn;      // loot_bodies: what he wore and carried when he fell (his spawn kit, no horse); null when off
            public bool Killed;                // dead, not knocked out (loot_bodies 2: only the dead are stripped of all they wore)
            public bool HasLoot => Count > 0 || Gold > 0;
        }

        public sealed class Horse
        {
            public Agent Agent;
            public ItemRoster Carried;   // its share of the native loot (null: none was left for it)
            public bool Caught;
            public Agent Wrangler;
            public Agent LedBy;
            public float LedSince;
        }

        private readonly List<Body> _fallen = new List<Body>();      // this fight's enemy fallen (positions)
        private readonly List<(Body Body, CharacterObject Troop)> _ownFallen = new List<(Body, CharacterObject)>();   // the player's own men killed in it
        private float _purseAt = -1f;
        private readonly HashSet<Agent> _fightMounts = new HashSet<Agent>();   // the horses of this fight's enemy riders
        private readonly List<Body> _bodies = new List<Body>();      // the field: bodies with a share of the loot
        private readonly List<Horse> _horses = new List<Horse>();
        private bool _fighting;
        private readonly Dictionary<Agent, float> _stuck = new Dictionary<Agent, float>();
        private float _t, _fightEndedAt = -1f, _fieldSince = -1f, _timer, _workLogAt;
        private Vec2 _centre = Vec2.Invalid;
        private Agent _lastPlayerHorse;
        private Body _prompted;

        // ---------------------------------------------------------------- what the tests read
        public int FieldsLaid { get; private set; }
        public int ItemsLaid { get; private set; }
        public int HorseItemsLaid { get; private set; }
        public int BodiesSearched { get; private set; }
        public int ItemsStripped { get; private set; }
        public int ItemsBroughtIn { get; private set; }
        public int HorsesCaught { get; private set; }
        public int HorsesExtra { get; private set; }
        /// <summary>Items the native loot had that are not food (food is eaten as time passes: tests compare these), and
        /// the items of horses caught that the loot had none for.</summary>
        public int ItemsLaidNonFood { get; private set; }
        public int ExtraItems { get; private set; }
        public int NativeScreensKept { get; private set; }
        /// <summary>The gold plundered for the player, held back until the field is laid (or paid when it cannot be).</summary>
        public int PendingPurse { get; private set; }
        public int PurseGoldLaid { get; private set; }
        public int PurseGoldPaid { get; private set; }
        public int OwnKitLaid { get; private set; }
        /// <summary>Weapons and armour in the native loot laid on enemy bodies (counted with loot_bodies off too), and, with it on,
        /// how each found its body: on a man who wore that very piece, on one who wore its kind, or on anyone.</summary>
        public int LaidWearable { get; private set; }
        public int LaidOnWearer { get; private set; }
        public int LaidOnKind { get; private set; }
        public int LaidOnAnyone { get; private set; }
        public int BodiesKitRead { get; private set; }
        /// <summary>loot_bodies 2: pieces of the dead men's own kit laid on them, and native's weapons and armour they replace.</summary>
        public int KitPiecesLaid { get; private set; }
        public int NativeWearDropped { get; private set; }
        public int OwnFallenCount => _ownFallen.Count;
        public bool FieldOpen => _bodies.Count > 0 || _horses.Any(h => !h.Caught);
        public IReadOnlyList<Body> Bodies => _bodies;
        public IEnumerable<Horse> LooseHorses => _horses.Where(h => !h.Caught && h.Agent.IsActive());
        public int ItemsOnField => _bodies.Sum(b => b.Count) + _horses.Where(h => !h.Caught && h.Carried != null).Sum(h => h.Carried.Sum(e => e.Amount));

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void AfterStart()
        {
            // The field is not saved: a save (yours, or an autosave at a pause) brings the spoils in first.
            if (Campaign.Current != null) CampaignEvents.OnBeforeSaveEvent.AddNonSerializedListener(this, () => { if (Enabled && (FieldOpen || PendingPurse > 0)) BringIn("saving"); });
        }

        protected override void OnEndMission()
        {
            if (PendingPurse > 0) SettlePurse("the mission ended");
            CampaignEvents.OnBeforeSaveEvent.ClearListeners(this);
            base.OnEndMission();
        }

        // ---------------------------------------------------------------- the fight

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (!Enabled || !_fighting || affected == null || !WorkerMarshal.IsHuman(affected) || WorkerMarshal.IsMain(affected)) return;
            if (state != AgentState.Killed && state != AgentState.Unconscious) return;
            Team mine = Mission.PlayerTeam;
            Team team = WorkerMarshal.TeamOf(affected);
            if (team == mine && mine != null)
            {
                // One of the player's own men killed (a man only knocked out gets up again): his kit may be gathered after a win.
                if (OwnKitOn && state == AgentState.Killed && _ownFallen.Count < MaxBodies && affected.Character is CharacterObject troop && !troop.IsHero &&
                    OwnParty(affected))
                    _ownFallen.Add((new Body { At = WorkerMarshal.PositionOf(affected), Own = true }, troop));
                return;
            }
            // (Team.Invalid's IsEnemyOf throws: a man of no side killed in a fight threw here, and the system guard turned looting off
            // for the session -- run 20261106_200437.)
            if (team == null || team == Team.Invalid || mine == null || !team.IsEnemyOf(mine)) return;
            Agent mount = WorkerMarshal.MountOf(affected);
            if (mount != null) _fightMounts.Add(mount);
            if (_fallen.Count < MaxBodies) _fallen.Add(new Body { At = WorkerMarshal.PositionOf(affected), Worn = BodiesOn ? WornBy(affected) : null, Killed = state == AgentState.Killed });
        }

        /// <summary>loot_bodies: the man's spawn kit, his weapons and armour (no horse or harness: those go to the loose horses).
        /// Managed fields only (this handler can run on a worker); null when it cannot be read.</summary>
        private static List<ItemObject> WornBy(Agent a)
        {
            try
            {
                Equipment eq = a.SpawnEquipment;
                if (eq == null) return null;
                var worn = new List<ItemObject>(8);
                for (int s = (int)EquipmentIndex.WeaponItemBeginSlot; s < (int)EquipmentIndex.NumEquipmentSetSlots; s++)
                {
                    if (s == (int)EquipmentIndex.Horse || s == (int)EquipmentIndex.HorseHarness) continue;
                    ItemObject it = eq[s].Item;
                    if (it != null) worn.Add(it);
                }
                return worn;
            }
            catch { return null; }
        }

        private static bool _ownPartyFailLogged;

        /// <summary>Whether the man fought for the player's own party. Reading a dead man's combatant can throw (perf run
        /// 2026-10-26 11:48: a NullReferenceException in this handler for a man killed by fall damage, from the origin's
        /// party lookup); such a man is left out of the own-kit roll, logged once.</summary>
        private static bool OwnParty(Agent a)
        {
            try { return a.Origin?.BattleCombatant == (IBattleCombatant)PartyBase.MainParty; }
            catch (Exception e)
            {
                if (!_ownPartyFailLogged) { _ownPartyFailLogged = true; Log.Info($"looting: a fallen man's party could not be read ({e.GetType().Name}: {e.Message}); left out of the own-kit roll"); }
                return false;
            }
        }

        public override void OnMissionTick(float dt)
        {
            if (!Enabled || Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            _t += dt;
            Agent me = Mission.MainAgent;
            if (me != null && me.MountAgent != null) _lastPlayerHorse = me.MountAgent;
            bool fight = OpenWorldCampaignContext.InPlayerFight;
            if (fight && !_fighting)
            {
                _fighting = true;
                _fallen.Clear();
                _ownFallen.Clear();
                _fightMounts.Clear();
            }
            else if (!fight && _fighting)
            {
                _fighting = false;
                _fightEndedAt = _t;
                HoldLooseHorses();
            }
            if (_bodies.Count > 0) PromptAndSearch(me);
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            try
            {
                if (_fighting && Mission.PlayerTeam != null)
                    foreach (Team t in Mission.Teams) if (t.IsEnemyOf(Mission.PlayerTeam)) foreach (Agent a in t.ActiveAgents) if (a.MountAgent != null) _fightMounts.Add(a.MountAgent);
                TickField(me);
            }
            catch (Exception e) { Log.Info($"looting: tick failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); _timer = 5f; }
        }

        /// <summary>The fight is over: its riderless horses stop where they are (native would send them running) and wait.</summary>
        private void HoldLooseHorses()
        {
            Agent me = Mission.MainAgent;
            Vec2 c = _fallen.Count > 0 ? Centre(_fallen) : me?.Position.AsVec2 ?? Vec2.Invalid;
            if (!c.IsValid) return;
            var scoutHorses = new HashSet<Agent>(Party.Scouts.Instance?.LooseHorseAgents ?? Enumerable.Empty<Agent>());
            foreach (Agent a in Mission.Agents.ToList())
            {
                // (The enemy's horses only: a fallen rider of the player's, a stray mount or a baggage mule is nobody's spoil.)
                if (!a.IsActive() || !a.IsMount || a.RiderAgent != null || !_fightMounts.Contains(a) || scoutHorses.Contains(a)) continue;
                if ((a.Position.AsVec2 - c).Length > HorseRadius || _horses.Any(h => h.Agent == a)) continue;
                Stand(a, a.Position);
                _horses.Add(new Horse { Agent = a });
            }
            Log.Info($"looting: the fight is over -- {_fallen.Count} enemy fallen, {_horses.Count(h => !h.Caught)} riderless horses held on the field");
        }

        // ---------------------------------------------------------------- the native loot, laid on the field

        /// <summary>LootPatches: the encounter's loot step. Takes the loot onto the field (true) when this fight's fallen are
        /// known; false keeps the native loot screen.</summary>
        internal bool TakeLoot(ItemRoster loot)
        {
            bool hasLoot = loot != null && loot.Count > 0;
            if (!hasLoot && PendingPurse <= 0 && _ownFallen.Count == 0) return false;
            if (_fighting && !OpenWorldCampaignContext.InPlayerFight)
            {
                // The loot step came inside OpenWorldBattles' tick (no prisoner screen first), ahead of ours.
                _fighting = false;
                _fightEndedAt = _t;
                HoldLooseHorses();
            }
            bool recent = _fightEndedAt >= 0f && _t - _fightEndedAt < 120f;
            // (Enemy bodies to lay it on; or, when the native loot and purse are nothing, the player's own men's kit alone.)
            if (!recent || (_fallen.Count == 0 && (hasLoot || PendingPurse > 0 || _ownFallen.Count == 0)))
            {
                NativeScreensKept++;
                SettlePurse("no fallen recorded");
                Log.Info($"looting: no fallen recorded for this battle ({_fallen.Count}, ended {(_fightEndedAt < 0f ? "never" : $"{_t - _fightEndedAt:F0} s ago")}) -- the native loot screen");
                return false;
            }
            var all = new List<EquipmentElement>();
            if (hasLoot)
            {
                foreach (ItemRosterElement e in loot)
                {
                    for (int k = 0; k < e.Amount; k++) all.Add(e.EquipmentElement);
                }
            }
            int total = all.Count;
            ItemsLaidNonFood += all.Count(x => x.Item != null && !x.Item.IsFood);
            // Horses (and harness) to the riderless horses: the same kind first.
            foreach (Horse h in _horses.Where(x => !x.Caught && x.Carried == null && x.Agent.IsActive()))
            {
                ItemObject own = h.Agent.SpawnEquipment?[EquipmentIndex.Horse].Item;
                int k = all.FindIndex(x => x.Item != null && x.Item.HasHorseComponent && (own == null || x.Item == own));
                if (k < 0) k = all.FindIndex(x => x.Item != null && x.Item.HasHorseComponent);
                if (k < 0) break;
                h.Carried = new ItemRoster();
                h.Carried.AddToCounts(all[k], 1);
                all.RemoveAt(k);
                HorseItemsLaid++;
                ItemObject harness = h.Agent.SpawnEquipment?[EquipmentIndex.HorseHarness].Item;
                int j = all.FindIndex(x => x.Item != null && (x.Item == harness || (harness == null && x.Item.ItemType == ItemObject.ItemTypeEnum.HorseHarness)));
                if (j >= 0) { h.Carried.AddToCounts(all[j], 1); all.RemoveAt(j); }
            }
            // The rest over the bodies, one by one, the heaviest pieces first so every body has something.
            var bodies = _fallen.Take(MaxBodies).ToList();
            int i = 0;
            if (bodies.Count > 0)
            {
                LaidWearable += all.Count(x => Wearable(x.Item));
                if (BodiesOn && BattleSettings.LootBodies >= 2) LayWholeKits(all, bodies);
                else if (BodiesOn) LayOnWearers(all, bodies);
                else
                    foreach (EquipmentElement e in all.OrderByDescending(x => x.Item?.Value ?? 0))
                    {
                        bodies[i % bodies.Count].Items.AddToCounts(e, 1);
                        i++;
                    }
                LayPurses(bodies);
            }
            int ownKit = LayOwnKit();
            foreach (Body b in bodies.Where(b => b.HasLoot)) _bodies.Add(b);
            _fallen.Clear();
            _ownFallen.Clear();
            _centre = Centre(_bodies.Count > 0 ? _bodies : bodies);
            _fieldSince = _t;
            FieldsLaid++;
            ItemsLaid += total;
            loot?.Clear();
            int horsesLoaded = _horses.Count(h => !h.Caught && h.Carried != null);
            Log.Info($"looting: the native loot ({total} items) laid on the field -- {_bodies.Count} bodies, {horsesLoaded} of {_horses.Count(h => !h.Caught)} loose horses carry a horse of it");
            int purses = _bodies.Count(b => b.Gold > 0);
            Say($"The field is yours: {_bodies.Count(b => !b.Own)} fallen to search{(purses > 0 ? $" (some with purses)" : "")}{(ownKit > 0 ? $", {ownKit} of your own men's kit to gather" : "")} and {_horses.Count(h => !h.Caught)} loose horses. Your men start gathering the spoils.");
            return true;
        }

        // ---------------------------------------------------------------- purses and the player's own fallen

        /// <summary>CommitGoldChanges' prefix: the player's plundered gold is held back (instead of paid at the battle's end)
        /// when the field it can be laid on is known. The total is native's.</summary>
        internal bool HoldPurse(int gold)
        {
            if (!PursesOn || gold <= 0 || _fallen.Count == 0) return false;
            if (!(_fighting || (_fightEndedAt >= 0f && _t - _fightEndedAt < 120f))) return false;
            PendingPurse += gold;
            _purseAt = _t;
            Log.Info($"looting: {gold} denars of plunder held back for the purses on the fallen ({PendingPurse} pending)");
            return true;
        }

        /// <summary>Pays whatever purse is still held (the field was not laid, the player left, a save, the mission ended).</summary>
        internal void SettlePurse(string why)
        {
            if (PendingPurse <= 0) return;
            int gold = PendingPurse;
            PendingPurse = 0;
            _purseAt = -1f;
            Pay(gold, why);
        }

        /// <summary>A weapon (shields and ammunition too) or a piece of armour a man wears; not a horse's harness.</summary>
        private static bool Wearable(ItemObject it) =>
            it != null && !it.HasHorseComponent && it.ItemType != ItemObject.ItemTypeEnum.HorseHarness && (it.HasArmorComponent || it.WeaponComponent != null);

        /// <summary>loot_bodies: native's loot (its amount and money unchanged) laid piece by piece, the dearest first, on a man who
        /// wore it: one who wore that very item and has not got it yet, else one who wore its kind with fewer of that kind on him
        /// than he wore, else the body with least on it (food, goods, a piece no one here wore -- native draws from any of a
        /// troop's kit sets). Among equals, the least laden, so the field stays spread.</summary>
        private void LayOnWearers(List<EquipmentElement> all, List<Body> bodies)
        {
            if (bodies.Count == 0) return;
            // The choice is the plain-number rule in Logic/LootPlan.cs (tested without the game by tools/unittests/RuleTests): items
            // become ids here, and what is already on a body (a dead man's own kit, laid before) is its starting load.
            var ids = new Dictionary<ItemObject, int>();
            int Id(ItemObject o) => o == null ? 0 : ids.TryGetValue(o, out int v) ? v : (ids[o] = ids.Count + 1);
            int Kind(ItemObject o) => o == null ? -1 : (int)o.ItemType;
            var pieces = all.Select(e => new Logic.LootPlan.Piece { Item = Id(e.Item), Kind = Kind(e.Item), Value = e.Item?.Value ?? 0, Wearable = Wearable(e.Item) }).ToList();
            var plan = new List<Logic.LootPlan.Body>();
            foreach (Body b in bodies)
            {
                var pb = new Logic.LootPlan.Body { WornItems = b.Worn?.Select(Id).ToList(), WornKinds = b.Worn?.Select(Kind).ToList() };
                foreach (ItemRosterElement r in b.Items)
                    for (int k = 0; k < r.Amount; k++) { pb.LaidItems.Add(Id(r.EquipmentElement.Item)); pb.LaidKinds.Add(Kind(r.EquipmentElement.Item)); pb.Laid++; }
                plan.Add(pb);
            }
            Logic.LootPlan.Result res = Logic.LootPlan.Lay(pieces, plan);
            for (int i = 0; i < all.Count; i++) bodies[res.Body[i]].Items.AddToCounts(all[i], 1);
            int same = res.OnWearer, kind = res.OnKind, anyone = res.OnAnyone;
            int read = bodies.Count(b => b.Worn != null);
            LaidOnWearer += same;
            LaidOnKind += kind;
            LaidOnAnyone += anyone;
            BodiesKitRead += read;
            Log.Info($"looting: laid on the wearers -- of {same + kind + anyone} weapons and armour, {same} on a man who wore that very piece, {kind} on one who wore its kind, {anyone} on anyone; {all.Count - same - kind - anyone} other goods spread; kit read for {read} of {bodies.Count} bodies");
        }
        /// <summary>A seam for other systems: a piece that is not left on a body (fieldcraft's army_supplies gathers the fallen's
        /// ammunition by itself). Null: everything stays on the bodies.</summary>
        public static Func<ItemObject, bool> LeaveOffBodies;

        /// <summary>loot_bodies 2 (the KCD2 way): every DEAD man's body carries all he wore and carried, each piece in a condition
        /// drawn from the item's own native modifiers, mostly worn (<see cref="WornModifier"/>). The knocked-out are taken
        /// prisoner as now, so native's pieces stand only for them: of native's weapons and armour, the share of the knocked-out
        /// among the fallen is kept (the dearest first) and laid on wearers as level 1, with all of native's other goods; the rest
        /// of native's weapons and armour is dropped (the dead men's own kit replaces it). Totals for the tests: the pieces added
        /// and dropped go into <see cref="ItemsLaidNonFood"/>.</summary>
        private void LayWholeKits(List<EquipmentElement> all, List<Body> bodies)
        {
            int kit = 0, left = 0;
            foreach (Body b in bodies)
            {
                if (!b.Killed || b.Worn == null) continue;
                foreach (ItemObject it in b.Worn)
                {
                    if (it == null || (LeaveOffBodies != null && LeaveOffBodies(it))) { left++; continue; }
                    b.Items.AddToCounts(new EquipmentElement(it, WornModifier(it)), 1);
                    kit++;
                }
            }
            int dead = bodies.Count(b => b.Killed && b.Worn != null);
            var wear = all.Where(x => Wearable(x.Item)).OrderByDescending(x => x.Item.Value).ToList();
            int keep = bodies.Count == 0 ? 0 : (int)Math.Round(wear.Count * (double)(bodies.Count - dead) / bodies.Count);
            var rest = wear.Take(keep).Concat(all.Where(x => !Wearable(x.Item))).ToList();
            int dropped = wear.Count - keep;
            LayOnWearers(rest, bodies);
            KitPiecesLaid += kit;
            NativeWearDropped += dropped;
            ItemsLaidNonFood += kit - dropped;
            Log.Info($"looting: whole kits on the dead -- {kit} pieces on {dead} dead men ({left} left off for another system); of native's {wear.Count} weapons and armour, " +
                     $"{keep} kept for the {bodies.Count - dead} knocked out, {dropped} dropped");
        }

        /// <summary>A condition for a piece off a dead man: 3 in 10 as made; otherwise one of the item's own native modifiers that
        /// lowers its price (battered, rusty, cracked, bent, ...); none if it has none.</summary>
        private static ItemModifier WornModifier(ItemObject it)
        {
            try
            {
                ItemModifierGroup g = it.ItemComponent?.ItemModifierGroup;
                if (g == null || MBRandom.RandomFloat < 0.3f) return null;
                var worn = g.ItemModifiers.Where(m => m != null && m.PriceMultiplier < 1f).ToList();
                return worn.Count == 0 ? null : worn[MBRandom.RandomInt(worn.Count)];
            }
            catch (Exception) { return null; }
        }

        private void Pay(int gold, string why)
        {
            if (gold <= 0) return;
            GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, gold, true);
            PurseGoldPaid += gold;
            Log.Info($"looting: {gold} denars paid to the player ({why})");
            Say($"You take {gold} denars of the plunder.");
        }

        /// <summary>The held gold in purses on some of the enemy fallen (about one per 25 denars, at most one per body); the
        /// last gets what is left, so the sum is the native amount.</summary>
        private void LayPurses(List<Body> bodies)
        {
            int gold = PendingPurse;
            if (gold <= 0) return;
            PendingPurse = 0;
            _purseAt = -1f;
            int n = PurseRules.Count(gold, bodies.Count);   // the rules: PurseRules.cs (offline tests)
            var chosen = bodies.OrderBy(_ => MBRandom.RandomFloat).Take(n).ToList();
            var weights = chosen.Select(_ => 0.5f + MBRandom.RandomFloat).ToList();
            int[] shares = PurseRules.Shares(gold, weights);
            for (int k = 0; k < chosen.Count; k++) chosen[k].Gold += shares[k];
            PurseGoldLaid += gold;
        }

        /// <summary>Some of the player's own killed men carry a piece of their kit, found by the native casualty item rule
        /// (BattleRewardModel: the expected value of a casualty of that level, an item from the troop's own battle equipment).
        /// Returns how many bodies were laid.</summary>
        private int LayOwnKit()
        {
            if (!OwnKitOn || _ownFallen.Count == 0) return 0;
            float pct = BattleSettings.LootOwnFallenPercent / 100f;
            BattleRewardModel model = Campaign.Current.Models.BattleRewardModel;
            int n = 0;
            foreach ((Body b, CharacterObject troop) in _ownFallen.Take(MaxBodies))
            {
                if (MBRandom.RandomFloat >= pct) continue;
                float value = model.GetExpectedLootedItemValueFromCasualty(Hero.MainHero, troop);
                if (value <= 0f) continue;
                EquipmentElement item = model.GetLootedItemFromTroop(troop, value);
                if (item.Item == null) continue;
                b.Items.AddToCounts(item, 1);
                _bodies.Add(b);
                n++;
            }
            OwnKitLaid += n;
            return n;
        }

        // ---------------------------------------------------------------- on the field

        private void PromptAndSearch(Agent me)
        {
            if (me == null || !me.IsActive() || me.HasMount || Campaign.Current.CurrentMenuContext != null ||
                Campaign.Current.ConversationManager.IsConversationInProgress || OpenWorldCampaignContext.InPlayerFight) return;
            Body near = null;
            float best = SearchMetres;
            foreach (Body b in _bodies)
            {
                float d = (b.At.AsVec2 - me.Position.AsVec2).Length;
                if (d < best && b.HasLoot && b.Stripper == null) { best = d; near = b; }
            }
            if (near == null) { _prompted = null; return; }
            if (near != _prompted)
            {
                _prompted = near;
                string what = near.Count > 0 ? $"{near.Count} items{(near.Gold > 0 ? $" and a purse of {near.Gold} denars" : "")}" : $"a purse of {near.Gold} denars";
                Say($"[{GameTexts.FindText("str_ui_agent_interaction_use")}] {(near.Own ? "Gather the kit of your fallen man" : "Search the body")} ({what})");
            }
            if (InteractionHub.Instance?.Focused == null && Mission.InputManager != null && Mission.InputManager.IsGameKeyPressed(13)) Search(near);
        }

        /// <summary>The native loot screen on this body's share (tests call it).</summary>
        public bool Search(Body b)
        {
            if (b == null || !b.HasLoot) return false;
            BodiesSearched++;
            Log.Info($"looting: searching a body ({b.Count} items, {b.Gold} denars)");
            Audio.ActionSounds.BodySearched(b.Gold > 0);   // (action_sounds, D108: the rustle, the purse's clink)
            if (b.Gold > 0)
            {
                int purse = b.Gold;
                b.Gold = 0;
                Pay(purse, "a purse on a body");
            }
            if (b.Count == 0)
            {
                _bodies.Remove(b);
                return true;
            }
            InventoryScreenHelper.OpenScreenAsLoot(new Dictionary<PartyBase, ItemRoster> { { PartyBase.MainParty, b.Items } });
            return true;
        }

        private void TickField(Agent me)
        {
            // Horses led to the herd: they follow the man (or the player) and go once out of sight.
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            foreach (Horse h in _horses.Where(x => x.Caught && x.LedBy != null).ToList())
            {
                if (!h.Agent.IsActive()) { _horses.Remove(h); continue; }
                if (_t - h.LedSince > 60f || (pp != null && pp.Hidden(h.Agent.Position) && _t - h.LedSince > 5f)) { h.Agent.FadeOut(false, true); _horses.Remove(h); continue; }
                if (h.LedBy.IsActive()) Stand(h.Agent, h.LedBy.Position - (h.LedBy.LookDirection.AsVec2.LengthSquared > 0.01f ? h.LedBy.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f)).ToVec3() * 2f);
            }
            if (PendingPurse > 0 && _purseAt >= 0f && _t - _purseAt > 120f && PlayerEncounter.Current == null && !OpenWorldCampaignContext.InPlayerFight)
                SettlePurse("the loot step never came");
            if (!FieldOpen || me == null) return;
            // The player rode off on a loose horse: caught.
            Horse ridden = _horses.FirstOrDefault(h => !h.Caught && me.MountAgent == h.Agent);
            if (ridden != null) Catch(ridden, null, "you mounted it");
            if (OpenWorldCampaignContext.InPlayerFight || PlayerEncounter.Current != null) return;
            bool away = _centre.IsValid && (me.Position.AsVec2 - _centre).Length > LeaveMetres;
            if (away || (_fieldSince >= 0f && _t - _fieldSince > FieldSeconds))
            {
                BringIn(away ? "you left the field" : "the field is stripped");
                return;
            }
            // The men at work.
            if (pp == null) return;
            // (Riders too: the survivors of a fight are often the horsemen -- a standalone run had 11, none on foot.)
            var busy = new HashSet<Agent>(_bodies.Select(b => b.Stripper).Concat(_horses.SelectMany(h => new[] { h.Wrangler, h.LedBy })).Where(a => a != null));
            var free = pp.PlayerMen.Where(a => !Party.Scouts.IsScout(a) &&
                                               !(_stuck.TryGetValue(a, out float stuckAt) && _t - stuckAt < 120f) &&
                                               !busy.Contains(a)).ToList();
            foreach (Body b in _bodies.ToList())
            {
                if (b.Stripper == null) continue;
                if (!b.Stripper.IsActive()) { b.Stripper = null; continue; }
                float d = (b.Stripper.Position.AsVec2 - b.At.AsVec2).Length;
                if (d > ReachMetres)
                {
                    if (d < b.Closest - 1f) { b.Closest = d; b.ClosestAt = _t; }
                    else if (_t - b.ClosestAt > StuckSeconds)
                    {
                        // No nearer in 20 s (a rider sent to a body sat 11.6 m off it, standalone run 20261018_000317):
                        // back to his formation, and the body is someone else's.
                        Log.Info($"looting: {b.Stripper.Name} got no nearer to his body in {StuckSeconds:F0} s ({d:F1} m off, mount {b.Stripper.HasMount}) -- someone else goes");
                        _stuck[b.Stripper] = _t;
                        Release(b.Stripper);
                        b.Stripper = null;
                    }
                    continue;
                }
                int n = b.Count;
                int purse = b.Gold;
                Log.Info($"looting: {b.Stripper.Name} stripped a body ({n} items, {purse} denars)");
                foreach (ItemRosterElement e in b.Items) MobileParty.MainParty.ItemRoster.AddToCounts(e.EquipmentElement, e.Amount);
                b.Items.Clear();
                b.Gold = 0;
                if (purse > 0) Pay(purse, "a purse taken by your men");
                ItemsStripped += n;
                Release(b.Stripper);
                b.Stripper = null;
                _bodies.Remove(b);
                if (n > 0) Say($"Your men stripped a body: {n} items to the baggage.");   // (a purse says its own)
            }
            if (_t > _workLogAt)
            {
                _workLogAt = _t + 10f;
                foreach (Body b in _bodies.Where(x => x.Stripper != null))
                {
                    Agent a = b.Stripper;
                    Log.Info($"looting: at work: {a.Name} {(a.Position.AsVec2 - b.At.AsVec2).Length:F1} m from his body (height {a.Position.z - b.At.z:F1}), speed {a.Velocity.Length:F1}, " +
                             $"formation {a.Formation?.FormationIndex.ToString() ?? "none"}, mount {a.HasMount}, state {a.State}");
                }
            }
            foreach (Body b in _bodies.Where(b => b.Stripper == null && b.HasLoot).OrderBy(b => (b.At.AsVec2 - me.Position.AsVec2).LengthSquared).Skip(1).ToList())
            {
                if (_bodies.Count(x => x.Stripper != null) >= StrippersAtOnce || free.Count == 0) break;
                Agent man = free.OrderBy(a => (a.Position - b.At).LengthSquared).First();
                free.Remove(man);
                b.Stripper = man;
                b.Closest = (man.Position.AsVec2 - b.At.AsVec2).Length;
                b.ClosestAt = _t;
                Stand(man, b.At, walk: true);
                Log.Info($"looting: {man.Name} goes to strip a body {(man.Position - b.At).Length:F0} m off ({b.Count} items)");
            }
            foreach (Horse h in _horses.Where(x => !x.Caught && x.Wrangler != null).ToList())
            {
                if (!h.Wrangler.IsActive() || !h.Agent.IsActive()) { Release(h.Wrangler); h.Wrangler = null; continue; }
                if ((h.Wrangler.Position.AsVec2 - h.Agent.Position.AsVec2).Length < ReachMetres + 1f) Catch(h, h.Wrangler, "rounded up");
            }
            foreach (Horse h in _horses.Where(x => !x.Caught && x.Wrangler == null && x.Agent.IsActive()).ToList())
            {
                if (_horses.Count(x => x.Wrangler != null && !x.Caught) >= WranglersAtOnce || free.Count == 0) break;
                Agent man = free.OrderBy(a => (a.Position - h.Agent.Position).LengthSquared).First();
                free.Remove(man);
                h.Wrangler = man;
                Stand(man, h.Agent.Position, walk: true);
                Log.Info($"looting: {man.Name} goes to round up a loose horse {(man.Position - h.Agent.Position).Length:F0} m off");
            }
            foreach (Horse h in _horses.Where(x => !x.Caught && !x.Agent.IsActive()).ToList())
            {
                // A horse killed, routed or faded: the loot it carried goes to the party, and its wrangler is free.
                if (h.Carried != null) foreach (ItemRosterElement e in h.Carried) { MobileParty.MainParty.ItemRoster.AddToCounts(e.EquipmentElement, e.Amount); ItemsBroughtIn += e.Amount; }
                if (h.Wrangler != null) Release(h.Wrangler);
                _horses.Remove(h);
            }
        }

        /// <summary>A loose horse caught: its share of the loot (or, if none was left for it, its own horse and harness)
        /// joins the party's goods. by: the man who leads it away (null: the player).</summary>
        public void Catch(Horse h, Agent by, string how)
        {
            if (h == null || h.Caught) return;
            h.Caught = true;
            ItemRoster items = h.Carried;
            if (items == null && by != null) items = new ItemRoster();   // rounded up by the men: only what the native loot gave
            if (items == null)
            {
                items = new ItemRoster();
                EquipmentElement horse = h.Agent.SpawnEquipment != null ? h.Agent.SpawnEquipment[EquipmentIndex.Horse] : EquipmentElement.Invalid;
                EquipmentElement harness = h.Agent.SpawnEquipment != null ? h.Agent.SpawnEquipment[EquipmentIndex.HorseHarness] : EquipmentElement.Invalid;
                if (horse.Item != null) items.AddToCounts(horse, 1);
                if (harness.Item != null) items.AddToCounts(harness, 1);
                HorsesExtra++;
                ExtraItems += items.Sum(e => e.Amount);
            }
            foreach (ItemRosterElement e in items) MobileParty.MainParty.ItemRoster.AddToCounts(e.EquipmentElement, e.Amount);
            h.Carried = null;
            HorsesCaught++;
            if (h.Wrangler != null && h.Wrangler != by) Release(h.Wrangler);
            h.Wrangler = null;
            if (by != null || how != "you mounted it")
            {
                h.LedBy = by ?? Mission.MainAgent;
                h.LedSince = _t;
                if (by != null) Release(by);
            }
            else
            {
                h.Agent.DisableScriptedMovement();
            }
            string name = items.FirstOrDefault(e => e.EquipmentElement.Item?.HasHorseComponent == true).EquipmentElement.Item?.Name?.ToString() ?? "a horse";
            Log.Info($"looting: a horse caught ({how}): {name}, {items.Sum(e => e.Amount)} items to the party");
            Say($"{name} {(by != null ? "rounded up by your men" : how == "you mounted it" ? "is yours" : "led to your herd")}.");
        }

        /// <summary>The men bring in whatever is still on the field (the native total is kept).</summary>
        public void BringIn(string why)
        {
            int n = 0;
            int purses = 0;
            foreach (Body b in _bodies)
            {
                foreach (ItemRosterElement e in b.Items) { MobileParty.MainParty.ItemRoster.AddToCounts(e.EquipmentElement, e.Amount); n += e.Amount; }
                b.Items.Clear();
                purses += b.Gold;
                b.Gold = 0;
                if (b.Stripper != null) Release(b.Stripper);
            }
            if (purses > 0) Pay(purses, "the purses brought in");
            SettlePurse(why);
            _bodies.Clear();
            _stuck.Clear();
            foreach (Horse h in _horses.Where(x => !x.Caught).ToList())
            {
                if (h.Carried != null)
                {
                    foreach (ItemRosterElement e in h.Carried) { MobileParty.MainParty.ItemRoster.AddToCounts(e.EquipmentElement, e.Amount); n += e.Amount; }
                    h.Carried = null;
                }
                if (h.Wrangler != null) Release(h.Wrangler);
                if (h.Agent.IsActive()) h.Agent.DisableScriptedMovement();
                _horses.Remove(h);
            }
            ItemsBroughtIn += n;
            _fieldSince = -1f;
            _centre = Vec2.Invalid;
            Log.Info($"looting: field closed ({why}) -- the men brought in the last {n} items");
            if (n > 0) Say($"Your men bring in the rest of the spoils ({n} items).");
        }

        // ---------------------------------------------------------------- helpers

        private static Vec2 Centre(List<Body> list)
        {
            if (list.Count == 0) return Vec2.Invalid;
            Vec2 s = Vec2.Zero;
            foreach (Body b in list) s += b.At.AsVec2;
            return s * (1f / list.Count);
        }

        /// <summary>A horse held where it is, or one of the men sent to a spot (walk): out of his formation while he works
        /// (its follow order fought the scripted move: in a standalone run nobody reached a body in 40 s) and by the engine's
        /// path search to the spot itself (the last point of a straight navmesh line can stop short of it).</summary>
        private void Stand(Agent a, Vec3 at, bool walk = false)
        {
            if (a == null || !a.IsActive()) return;
            WorldPosition wp;
            if (walk)
            {
                if (a.Formation != null) a.Formation = null;
                a.SetMaximumSpeedLimit(1.6f, false);
                wp = new WorldPosition(Mission.Scene, new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at.AsVec2, true)));
            }
            else
            {
                var from = new WorldPosition(Mission.Scene, a.Position);
                wp = new WorldPosition(Mission.Scene, Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, at.AsVec2));
            }
            a.SetScriptedPosition(ref wp, false);
        }

        /// <summary>Done: free again, and one of the player's men back in his formation (PartyOrders).</summary>
        private static void Release(Agent a)
        {
            if (a == null || !a.IsActive()) return;
            a.DisableScriptedMovement();
            a.SetMaximumSpeedLimit(-1f, false);
            if (a.IsHuman && a.Formation == null && a.Character is CharacterObject troop && Party.PartyPresence.Instance?.PlayerMen.Contains(a) == true)
                Party.PartyOrders.Assign(a, troop);
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));
    }

    /// <summary>"Lead the horse to your herd": from the saddle, at a riderless horse of the field (on foot the native
    /// mounting takes it).</summary>
    public class HorseHandler : IInteractionHandler
    {
        public string Id => "horse";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = new TextObject("{=!}Lead the horse to your herd");
            LootField f = LootField.Instance;
            return LootField.Enabled && f != null && target is Agent a && player.HasMount && f.LooseHorses.Any(h => h.Agent == a);
        }

        public bool Interact(Agent player, IFocusable target)
        {
            LootField f = LootField.Instance;
            LootField.Horse h = f?.LooseHorses.FirstOrDefault(x => x.Agent == target as Agent);
            if (h == null) return false;
            f.Catch(h, null, "led");
            return true;
        }
    }

    /// <summary>
    /// The encounter's loot step (PlayerEncounter.DoLootInventory, private in v1.5.5: opens the loot screen on
    /// RosterToReceiveLootItems, then moves on to LootShips). With physical_loot on and this fight's fallen known, the
    /// roster is laid on the field (<see cref="LootField.TakeLoot"/>) and emptied first, so the native step finds nothing
    /// and moves on; the screen comes when a body is searched.
    /// </summary>
    internal static class LootPatches
    {
        public static void Apply(Harmony h)
        {
            var target = AccessTools.Method(typeof(PlayerEncounter), "DoLootInventory");
            try
            {
                if (target == null) throw new MissingMethodException("PlayerEncounter.DoLootInventory");
                h.Patch(target, prefix: new HarmonyMethod(typeof(LootPatches), nameof(DoLootInventoryPrefix)));
                GameplayHost.Patched.Add("PlayerEncounter.DoLootInventory (prefix)");
                MethodBase commit = AccessTools.Method(typeof(MapEventParty), "CommitGoldChanges");
                if (commit != null)
                {
                    h.Patch(commit, prefix: new HarmonyMethod(typeof(LootPatches), nameof(CommitGoldPrefix)));
                    GameplayHost.Patched.Add("MapEventParty.CommitGoldChanges (prefix)");
                }
                else GameplayHost.PatchFailures.Add("MapEventParty.CommitGoldChanges: not found");
                MethodBase discard = AccessTools.Method(typeof(CampaignEventDispatcher), "OnItemsDiscardedByPlayer");
                if (discard != null)
                {
                    h.Patch(discard, prefix: new HarmonyMethod(typeof(LootPatches), nameof(DiscardPrefix)));
                    GameplayHost.Patched.Add("CampaignEventDispatcher.OnItemsDiscardedByPlayer (prefix)");
                }
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"PlayerEncounter.DoLootInventory: {e.Message}");
            }
        }

        /// <summary>A body's loot screen closed: what is left stays on the body (the men bring it in), so it is not a donation
        /// (the screen's Loot mode pays Steward XP for every item "discarded" on each open and close).</summary>
        private static bool DiscardPrefix(ItemRoster roster) => !(LootField.Instance?.Bodies.Any(b => b.Items == roster) ?? false);

        /// <summary>The player's party is paid the gold it plundered at the battle's end (MapEventParty.CommitGoldChanges, called
        /// from CalculateAndCommitMapEventResults before the loot step): with loot_purses on and the fight's fallen known the
        /// amount is held and laid as purses on the enemy fallen (the loot step, <see cref="LootField.TakeLoot"/>) instead.</summary>
        private static void CommitGoldPrefix(MapEventParty __instance)
        {
            try
            {
                if (Compat.ServeAsSoldierCompat.Serving) return;   // compat_serveassoldier: SaS gives an enlisted player's plunder share to his lord
                if (!LootField.PursesOn || OpenWorldCampaignContext.Current == null || __instance == null || __instance.Party != PartyBase.MainParty || __instance.PlunderedGold <= 0) return;
                LootField f = LootField.Instance;
                if (f != null && f.HoldPurse(__instance.PlunderedGold)) __instance.PlunderedGold = 0;
            }
            catch (Exception e)
            {
                Log.Info($"looting: holding the plundered gold failed, it is paid natively: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Tests: the encounter's loot steps seen (with the switch on, in the world), and those with no loot.</summary>
        public static int LootSteps { get; private set; }
        public static int EmptyLootSteps { get; private set; }

        private static void DoLootInventoryPrefix(PlayerEncounter __instance)
        {
            try
            {
                if (!LootField.Enabled || OpenWorldCampaignContext.Current == null) return;
                LootField f = LootField.Instance;
                ItemRoster loot = __instance.RosterToReceiveLootItems;
                LootSteps++;
                if (loot.Count == 0)
                {
                    EmptyLootSteps++;
                    Log.Info("looting: the encounter's loot step has no items (native loot empty)");
                }
                if (f != null && (loot.Count > 0 || f.PendingPurse > 0 || f.OwnFallenCount > 0)) f.TakeLoot(loot);
                f?.SettlePurse("the loot step came with no field to lay it on");
            }
            catch (Exception e)
            {
                Log.Info($"looting: taking the loot failed, the native screen shows it: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
