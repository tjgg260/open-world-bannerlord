using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// Pack animals behind the other parties' columns (ALIVE_WORLD 8.2; battle_settings caravan_loads, village_donkeys and
    /// baggage_ai_trains; WISHLIST_WORLD 9e). A party <see cref="PartyPresence"/> shows at full size is followed by its beasts of
    /// burden, as the player's own baggage train is (the same mule loads and camel saddles, spawned the same way):
    /// <list type="bullet">
    /// <item><b>caravans</b>: as many animals as the cargo's weight asks (one to 120 of it), the party's own pack animals at least,
    /// up to <see cref="CaravanMax"/>; camels for the Aserai and Khuzait, mules elsewhere;</item>
    /// <item><b>villagers</b> taking goods to market: one loaded mule (the doc's donkey: the game has none);</item>
    /// <item><b>lords' trains</b>: the pack animals in the lord's stores, up to <see cref="LordMax"/>, a heavy store of goods counting
    /// for one more per 250 of weight.</item>
    /// </list>
    /// The animals walk two abreast behind the column's last man, at the column's pace, and are brought up out of sight if they fall
    /// far behind. They appear and vanish only where the camera cannot see it (PartyPresence.Hidden); the world holds at most
    /// <see cref="Cap"/> of them, the nearest parties' first. They have no team and no part in a fight: a party in a battle loses
    /// them from view like any walker it is not fighting with.
    /// </summary>
    public class PartyPacks : MissionLogic
    {
        public const int Cap = 40, CaravanMax = 10, LordMax = 4, LordMaxColumn = 12;
        public const float Behind = 3.5f, Spacing = 2.6f, WeightPerAnimal = 120f, MaxPace = 5f, CatchUp = 60f;

        /// <summary>D167 (party_fallen_stay): train places whose animal was killed, not refilled while the world is up.</summary>
        private readonly HashSet<(MobileParty, int)> _killed = new HashSet<(MobileParty, int)>();

        // ---- party_carcass_loot (D167): a party's mule, camel or horse the player kills can be searched for what it carried.
        private sealed class Carcass
        {
            public Vec3 At;
            public MobileParty Party;
            public EquipmentElement Harness;   // (a rider's horse: its saddle and trappings; a pack animal: none, its goods are the party's)
            public bool Mount;
        }

        /// <summary>The most dead animals remembered, and how near the player must stand to search one (m).</summary>
        private const int MaxCarcasses = 32;
        private const float SearchMetres = 2.5f;
        private readonly Dictionary<Agent, Carcass> _struck = new Dictionary<Agent, Carcass>();
        private readonly List<Carcass> _carcasses = new List<Carcass>();
        private Carcass _prompted;

        /// <summary>The party a shown pack animal belongs to (null: not one of ours).</summary>
        public MobileParty PartyOfAnimal(Agent a)
        {
            foreach (Pack k in _packs) if (k.Agent == a) return k.Party;
            return null;
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            try
            {
                if (!BattleSettings.PartyCarcassLoot || affectorAgent == null || affectorAgent != Mission.MainAgent || affectedAgent == null || affectedAgent.IsHuman) return;
                Agent rider = affectedAgent.RiderAgent;
                MobileParty p = rider != null ? PartyPresence.Instance?.PartyOf(rider) : PartyOfAnimal(affectedAgent);
                if (p == null || p == MobileParty.MainParty) return;
                EquipmentElement harness = rider != null ? rider.SpawnEquipment[EquipmentIndex.HorseHarness] : default(EquipmentElement);
                _struck[affectedAgent] = new Carcass { Party = p, Harness = harness, Mount = rider != null };
            }
            catch (Exception e)
            {
                Log.Info($"pack animals: noting a struck beast failed: {e.GetType().Name}: {e.Message}");
            }
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            try
            {
                if (agentState != AgentState.Killed || affectedAgent == null || !_struck.TryGetValue(affectedAgent, out Carcass c)) return;
                _struck.Remove(affectedAgent);
                c.At = WorkerMarshal.PositionOf(affectedAgent);
                if (_carcasses.Count >= MaxCarcasses) _carcasses.RemoveAt(0);
                _carcasses.Add(c);
                Log.Info($"pack animals: a {(c.Mount ? "horse" : "pack animal")} of {c.Party.Name} fell -- it can be searched (party_carcass_loot)");
            }
            catch (Exception e)
            {
                Log.Info($"pack animals: a fallen beast could not be kept: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Near a dead animal on foot: say once what can be done, and take it on the use key.</summary>
        private void PromptCarcass()
        {
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive() || me.HasMount || Campaign.Current == null || Campaign.Current.CurrentMenuContext != null ||
                Campaign.Current.ConversationManager.IsConversationInProgress || Context.OpenWorldCampaignContext.InPlayerFight) return;
            Carcass near = null;
            float best = SearchMetres;
            foreach (Carcass c in _carcasses)
            {
                float d = (c.At.AsVec2 - me.Position.AsVec2).Length;
                if (d < best) { best = d; near = c; }
            }
            if (near == null) { _prompted = null; return; }
            if (near != _prompted)
            {
                _prompted = near;
                Say($"[{GameTexts.FindText("str_ui_agent_interaction_use")}] Take what the dead {(near.Mount ? "horse" : "mule")} carried");
            }
            if (Interaction.InteractionHub.Instance?.Focused == null && Mission.InputManager != null && Mission.InputManager.IsGameKeyPressed(13)) Take(near);
        }

        /// <summary>Moves a share of the party's goods (pack animals only) and the saddle (horses) to the player, with one line.</summary>
        private void Take(Carcass c)
        {
            _carcasses.Remove(c);
            _prompted = null;
            var names = new List<string>();
            MobileParty p = c.Party;
            ItemRoster mine = MobileParty.MainParty.ItemRoster;
            if (!c.Harness.IsEmpty)
            {
                mine.AddToCounts(c.Harness, 1);
                names.Add(c.Harness.Item.Name.ToString());
            }
            if (!c.Mount && p != null && p.IsActive)
            {
                ItemRoster goods = p.ItemRoster;
                int animals = 1 + _packs.Count(k => k.Party == p && k.Agent != null && k.Agent.IsActive());
                float total = 0f;
                var kept = new List<(EquipmentElement Element, int Count)>();
                for (int i = 0; i < goods.Count; i++)
                {
                    ItemRosterElement e = goods.GetElementCopyAtIndex(i);
                    if (e.EquipmentElement.Item == null || e.Amount <= 0 || e.EquipmentElement.Item.HorseComponent != null) continue;
                    kept.Add((e.EquipmentElement, e.Amount));
                    total += e.EquipmentElement.Item.Weight * e.Amount;
                }
                float room = CarcassRules.Share(total, animals, WeightPerAnimal);
                foreach (var (element, count) in kept)
                {
                    int units = CarcassRules.Units(count, element.Item.Weight, room, names.Count == 0);
                    if (units <= 0) continue;
                    room -= units * element.Item.Weight;
                    mine.AddToCounts(element, units);
                    goods.AddToCounts(element, -units);
                    names.Add($"{units} x {element.Item.Name}");
                }
            }
            string beast = c.Mount ? "horse" : "mule";
            Say(names.Count > 0 ? $"You take {string.Join(", ", names)} from the dead {beast}." : $"The dead {beast} carried nothing you can take.");
            Log.Info($"pack animals: searched a dead {beast} of {p?.Name}: {names.Count} kinds taken (party_carcass_loot)");
        }

        private static void Say(string text) => TaleWorlds.Library.InformationManager.DisplayMessage(new TaleWorlds.Library.InformationMessage(text));

        private sealed class Pack
        {
            public Agent Agent;
            public MobileParty Party;
            public int Slot;
            public float Unwanted = -1f;   // since when the animal has had no place in a train (seen: it waits, then goes anyway)
        }

        private readonly List<Pack> _packs = new List<Pack>();
        private float _t, _next;

        public static PartyPacks Instance => Mission.Current?.GetMissionBehavior<PartyPacks>();
        public int Shown => _packs.Count(p => p.Agent != null && p.Agent.IsActive());
        public static int Spawned { get; private set; }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        protected override void OnEndMission() => Clear();

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_carcasses.Count > 0)
            {
                try { PromptCarcass(); }
                catch (Exception e) { Log.Info($"pack animals: searching failed: {e.GetType().Name}: {e.Message}"); _carcasses.Clear(); }
            }
            if (_t < _next) return;
            _next = _t + 0.5f;
            try { Update(); }
            catch (Exception e)
            {
                Log.Info($"pack animals: {e.GetType().Name}: {e.Message}");
                _next = _t + 5f;
            }
        }

        private void Update()
        {
            PartyPresence presence = PartyPresence.Instance;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;   // (between lives the trains are kept, as PartyPresence keeps its parties)
            bool on = (BattleSettings.CaravanLoads || BattleSettings.VillageDonkeys || BattleSettings.BaggageAiTrains) && presence != null && PartyPresence.Enabled
                      && me != null && me.IsActive() && Campaign.Current != null && !Interiors.Interiors.IsInside;
            var wanted = new Dictionary<MobileParty, (int N, bool Camel, Vec2 Heading, float Speed)>();
            if (on)
            {
                int left = Cap;
                foreach (var col in presence.FullColumns())
                {
                    if (left <= 0) break;
                    int n = Math.Min(Wanted(col.Party, out bool camel), left);
                    if (n <= 0) continue;
                    wanted[col.Party] = (n, camel, col.Heading, col.Speed);
                    left -= n;
                }
            }
            // Those no longer wanted go (unseen), the rest are kept up and placed.
            foreach (Pack k in _packs.ToList())
            {
                bool alive = k.Agent != null && k.Agent.IsActive();
                if (!alive)
                {
                    if (BattleSettings.PartyFallenStay && k.Agent != null && k.Agent.State == AgentState.Killed) _killed.Add((k.Party, k.Slot));
                    _packs.Remove(k);
                    continue;
                }
                if (!wanted.TryGetValue(k.Party, out var w) || k.Slot >= w.N)
                {
                    if (k.Unwanted < 0f) k.Unwanted = _t;
                    if (presence == null || presence.Hidden(k.Agent.Position) || (_t - k.Unwanted > 180f && !BattleSettings.PartyPermanent)) { k.Agent.FadeOut(true, true); _packs.Remove(k); }
                    else Stand(k.Agent);   // seen: it waits where it is until it can go unseen (or three minutes; party_permanent: however long)
                }
                else k.Unwanted = -1f;
            }
            int spawnBudget = 3;   // (a few each half second: a whole train at once is one long frame)
            foreach (var kv in wanted)
            {
                MobileParty party = kv.Key;
                List<Agent> men = presence.MenOf(party).Concat(presence.PrisonersOf(party)).ToList();   // (the train walks behind the chained file, not in it)
                if (men.Count == 0) continue;
                Vec2 heading = kv.Value.Heading.IsNonZero() ? kv.Value.Heading.Normalized() : new Vec2(0f, 1f);
                Vec2 tail = men.OrderBy(a => Vec2.DotProduct(a.Position.AsVec2, heading)).First().Position.AsVec2;
                var mine = _packs.Where(k => k.Party == party).ToList();
                for (int slot = 0; slot < kv.Value.N; slot++)
                {
                    Pack k = mine.FirstOrDefault(x => x.Slot == slot);
                    Vec2 at = SlotPoint(tail, heading, slot);
                    if ((BattleSettings.PartyColumnTrain || BattleSettings.PartyCamp) && presence.TrainSlot(party, slot, out Vec2 inColumn)) at = inColumn;   // (party_column: between the main body and the rearguard; party_camp: the picket line)
                    if (k == null)
                    {
                        if (_killed.Contains((party, slot))) continue;   // (D167: a killed pack animal stays dead)
                        if (spawnBudget <= 0) continue;
                        k = Spawn(party, slot, kv.Value.Camel, at, heading, presence);
                        if (k == null) continue;
                        spawnBudget--;
                        _packs.Add(k);
                    }
                    Follow(k, at, kv.Value.Speed, presence, me);
                }
            }
        }

        // ---------------------------------------------------------------- who is wanted

        private static int Wanted(MobileParty p, out bool camel)
        {
            camel = false;
            if (p == null || !p.IsActive || p.CurrentSettlement != null || p.IsCurrentlyAtSea) return 0;
            bool caravan = p.IsCaravan && BattleSettings.CaravanLoads, villager = p.IsVillager && BattleSettings.VillageDonkeys,
                 lord = p.IsLordParty && p.LeaderHero != null && BattleSettings.BaggageAiTrains;
            if (!caravan && !villager && !lord) return 0;
            ItemRoster goods = p.ItemRoster;
            int animals = 0;
            float weight = 0f;
            for (int i = 0; i < goods.Count; i++)
            {
                ItemObject item = goods.GetItemAtIndex(i);
                int n = goods.GetElementNumber(i);
                if (item == null || n <= 0) continue;
                if (item.HorseComponent != null) { if (item.HorseComponent.IsPackAnimal) animals += n; }
                else weight += item.Weight * n;
            }
            string culture = null;
            try { culture = p.Party.Culture?.StringId; } catch (Exception) { }
            camel = culture == "aserai" || culture == "khuzait";
            if (caravan) return Math.Min(CaravanMax, Math.Max(animals, weight < 20f ? 0 : (int)Math.Ceiling(weight / WeightPerAnimal)));
            if (villager) return weight > 30f ? 1 : 0;
            // With the march order a host's train is as big as the host needs, one beast to 25 men (not what its stores hold: native's hosts
            // carry little and buy as they go, and an army with four mules looks like no army), up to LordMaxColumn.
            if (BattleSettings.PartyColumnTrain) return Math.Min(LordMaxColumn, Math.Max(animals, p.MemberRoster.TotalManCount / 25));
            return Math.Min(LordMax, Math.Max(animals, (int)(weight / 250f)));
        }

        /// <summary>How many beasts a party's train shows (PartyPresence.Column leaves them room).</summary>
        internal static int TrainFor(MobileParty p) => Wanted(p, out _);

        /// <summary>Tests: the party's beasts in the world.</summary>
        internal List<Agent> AnimalsOf(MobileParty p) => _packs.Where(k => k.Party == p && k.Agent != null && k.Agent.IsActive()).Select(k => k.Agent).ToList();

        // ---------------------------------------------------------------- the animals

        private static Vec2 SlotPoint(Vec2 tail, Vec2 heading, int slot) =>
            tail - heading * (Behind + (slot / 2) * Spacing) + heading.LeftVec() * (slot % 2 == 0 ? 1.1f : -1.1f);

        private Pack Spawn(MobileParty party, int slot, bool camel, Vec2 at, Vec2 heading, PartyPresence presence)
        {
            if (Mission.AllAgents.Count + 2 > Sieges.SiegeAftermath.AgentCap - 80) return null;   // (OpenWorldBattles' reserve: the engine checks no free slot)
            if (!Ambush.Hiding.OnNavmesh(Mission.Scene, at, out Vec3 pos)) return null;
            if (!presence.Hidden(pos)) return null;   // nothing appears in view: tried again in half a second
            try
            {
                ItemObject beast = MBObjectManager.Instance.GetObject<ItemObject>(camel ? "pack_camel_unmountable" : "mule_unmountable");
                if (beast == null) return null;
                // compat_living_economy: a caravan's animals all carry the load its specialty names (grain in bags, raw materials in the pack,
                // luxuries in baskets); a general or livestock caravan keeps the old mix by slot
                string leLoad = party.IsCaravan ? Compat.LivingEconomyRules.LoadId(Compat.LivingEconomyBridge.SpecialtyOf(party), camel, slot) : null;
                ItemObject load = MBObjectManager.Instance.GetObject<ItemObject>(leLoad ?? (camel ? (slot % 2 == 0 ? "camel_saddle_a" : "camel_saddle_b") : "mule_load_" + "abc"[slot % 3]));
                Agent a = Mission.SpawnMonster(new ItemRosterElement(beast, 1), load != null ? new ItemRosterElement(load, 1) : default(ItemRosterElement), in pos, in heading);
                if (a == null) return null;
                a.SetAgentFlags(a.GetAgentFlags() & ~AgentFlag.CanWander);
                Spawned++;
                return new Pack { Agent = a, Party = party, Slot = slot };
            }
            catch (Exception e)
            {
                Log.Info($"pack animals: a beast of {party.Name} could not be spawned: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        private void Follow(Pack k, Vec2 slot, float partySpeed, PartyPresence presence, Agent me)
        {
            Agent a = k.Agent;
            Vec2 here = a.Position.AsVec2;
            float behind = (here - slot).Length;
            if (behind > CatchUp && presence.Hidden(a.Position) && Ambush.Hiding.OnNavmesh(Mission.Scene, slot, out Vec3 there) && presence.Hidden(there))
            {
                a.TeleportToPosition(there);   // far behind and unseen: brought up
                return;
            }
            float pace = Math.Min(MaxPace, Math.Max(1.4f, partySpeed * 1.1f));
            a.SetMaximumSpeedLimit(behind > 10f ? Math.Min(MaxPace, pace * 1.3f) : pace, false);
            if (!Ambush.Hiding.OnNavmesh(Mission.Scene, slot, out Vec3 target)) return;
            var wp = new WorldPosition(Mission.Scene, target);
            a.SetScriptedPosition(ref wp, false, behind > 10f ? Agent.AIScriptedFrameFlags.NeverSlowDown : Agent.AIScriptedFrameFlags.None);
        }

        private void Stand(Agent a)
        {
            var wp = new WorldPosition(Mission.Scene, a.Position);
            a.SetScriptedPosition(ref wp, false);
        }

        private void Clear()
        {
            foreach (Pack k in _packs)
            {
                try { if (k.Agent != null && k.Agent.IsActive()) k.Agent.FadeOut(true, true); } catch (Exception) { }
            }
            _packs.Clear();
        }
    }
}
