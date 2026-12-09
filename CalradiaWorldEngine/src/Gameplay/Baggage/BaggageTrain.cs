using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Baggage
{
    /// <summary>
    /// The baggage train (WISHLIST_WORLD.md 9), behind battle_settings baggage_train=1: the player's party's real
    /// baggage at the rear of its column, physical.
    /// <list type="bullet">
    /// <item><b>Who walks in it</b>, from the native roster:
    /// <list type="bullet">
    /// <item>pack animals: one shown per animal, up to <see cref="MaxPack"/>, as their unmountable kind with a load
    /// (mule loads; camel saddles for camels);</item>
    /// <item>livestock as themselves, up to <see cref="MaxLivestock"/>;</item>
    /// <item>drivers, one per four beasts (the culture's villagers);</item>
    /// <item>camp followers, 5% of the party, up to <see cref="MaxFollowers"/> (decision D8 default);</item>
    /// <item>with baggage_wagons=1, wagons derived from the cargo: one per 400 weight carried, up to <see cref="MaxWagons"/>,
    /// each a CartRig behind a draught horse (D8: derived, no new item; a spike).</item>
    /// </list></item>
    /// <item><b>How it moves:</b> along the player's own track, starting <see cref="Rear"/> m behind them, two abreast,
    /// at a walk; it runs to catch up when it falls back, and is brought up out of sight if it is far behind.</item>
    /// <item><b>Cut off</b> (D8 default: the rule applies): a train more than <see cref="CutOffRange"/> m from the player
    /// for a minute is cut off. The party can't eat what it carries until it is within <see cref="RejoinRange"/> m
    /// again (BaggagePatches: native food consumption skipped for the main party). Livestock is still slaughtered
    /// natively.</item>
    /// <item><b>Raided</b> in the player's in-place battle: the train halts where it is. If no fighting man of the
    /// player's stands within <see cref="GuardRange"/> m of it for 10 s, the enemy sends its nearest formation at it.
    /// If the enemy holds it unguarded for 20 s, it is taken: a quarter of the goods and pack animals is lost (D8
    /// default: harsh but not ruinous). Followers run from a battle.</item>
    /// </list>
    /// It hides at sea, in settlements, as a prisoner and in someone's army (where the campaign moves the party).
    /// Not yet: AI parties' trains, the taken goods in the winner's native loot, wagons kept to roads.
    /// </summary>
    public class BaggageTrain : MissionLogic
    {
        public static int MaxPack = 30, MaxLivestock = 12, MaxFollowers = 8, MaxWagons = 4;
        public static float Rear = 35f, Spacing = 3.2f, CutOffRange = 300f, RejoinRange = 120f, GuardRange = 30f;
        /// <summary>A laden train's fastest pace, m/s (a mule's trot): it keeps up with men on foot, not with a gallop.
        /// Out of sight, a straggler is brought up to its place only while the train as a whole is within
        /// <see cref="CutOffRange"/>; a train left beyond it walks after you and is cut off after a minute.</summary>
        public static float MaxPace = 5f, Hop = 60f;

        public sealed class Member
        {
            public Agent Agent;
            public string Kind;        // pack, livestock, driver, follower, draught
            public string ItemId;
            public CartRig Cart;
        }

        private readonly List<Member> _members = new List<Member>();
        private readonly List<Vec2> _trail = new List<Vec2>();
        private float _t, _next, _farFor, _unguardedFor, _heldFor;
        private bool _sentEnemy, _taken;
        private readonly ItemRoster _spoils = new ItemRoster();   // baggage_loot: what the enemy took in this battle

        public static BaggageTrain Instance => Mission.Current?.GetMissionBehavior<BaggageTrain>();
        /// <summary>The train is cut off: the party can't eat what it carries.</summary>
        public static bool CutOff { get; private set; }
        public IReadOnlyList<Member> Members => _members;
        public int Taken { get; private set; }
        public int CaughtUp { get; private set; }
        public string LastReport { get; private set; } = "";
        /// <summary>Tests: the members' speeds now, by kind ("pack 2.1, driver 3.0 m/s").</summary>
        public string LastFollow { get; private set; } = "";

        public string Speeds() => string.Join(", ", _members.Where(m => m.Agent != null && m.Agent.IsActive()).GroupBy(m => m.Kind)
            .Select(g => $"{g.Key} {g.Average(m => m.Agent.GetCurrentVelocity().Length):F1}"));

        public Vec2 Centre
        {
            get
            {
                Vec2 sum = Vec2.Zero;
                int n = 0;
                foreach (Member m in _members)
                {
                    if (m.Agent == null || !m.Agent.IsActive()) continue;
                    sum += m.Agent.Position.AsVec2;
                    n++;
                }
                return n == 0 ? Vec2.Invalid : sum * (1f / n);
            }
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            Agent me = Mission.MainAgent;
            bool hide = !BattleSettings.BaggageTrain || Campaign.Current == null || me == null || !me.IsActive() || MobileParty.MainParty == null ||
                        MobileParty.MainParty.IsCurrentlyAtSea || MobileParty.MainParty.CurrentSettlement != null || PlayerCaptivity.IsCaptive ||
                        MobileParty.MainParty.Army != null && MobileParty.MainParty.Army.LeaderParty != MobileParty.MainParty;
            if (hide)
            {
                if (_members.Count > 0) Clear();
                CutOff = false;
                return;
            }
            Vec2 p = me.Position.AsVec2;
            if (_trail.Count == 0 || (p - _trail[_trail.Count - 1]).Length > 1.5f)
            {
                _trail.Add(p);
                if (_trail.Count > 600) _trail.RemoveRange(0, 100);
            }
            foreach (Member m in _members.Where(m => m.Cart != null && m.Agent != null && m.Agent.IsActive()))
                m.Cart.Place(Mission.Scene, m.Agent.Position.AsVec2, m.Agent.GetMovementDirection().IsNonZero() ? m.Agent.GetMovementDirection() : m.Agent.LookDirection.AsVec2);
            if (_t < _next) return;
            _next = _t + 0.5f;
            try
            {
                Sync(me, !Context.OpenWorldCampaignContext.InPlayerFight);   // nobody new walks into a fight
                if (Context.OpenWorldCampaignContext.InPlayerFight) Battle(me);
                else { Follow(me); _unguardedFor = _heldFor = 0f; _sentEnemy = _taken = false; }
                CheckCutOff(me);
            }
            catch (Exception e)
            {
                Log.Info($"baggage: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _next = _t + 5f;
            }
        }

        // ---------------------------------------------------------------- who is in it

        private void Sync(Agent me, bool add)
        {
            MobileParty party = MobileParty.MainParty;
            ItemRoster goods = party.ItemRoster;
            var want = new List<(string Kind, string Item)>();
            int pack = 0, stock = 0;
            for (int i = 0; i < goods.Count; i++)
            {
                ItemObject item = goods.GetItemAtIndex(i);
                int n = goods.GetElementNumber(i);
                if (item?.HorseComponent == null || n <= 0) continue;
                if (item.HorseComponent.IsPackAnimal)
                    for (int k = 0; k < n && pack < MaxPack; k++, pack++) want.Add(("pack", item.StringId));
                else if (item.HorseComponent.IsLiveStock)
                    for (int k = 0; k < n && stock < MaxLivestock; k++, stock++) want.Add(("livestock", item.StringId));
            }
            float weight = 0f;
            for (int i = 0; i < goods.Count; i++)
            {
                ItemObject item = goods.GetItemAtIndex(i);
                if (item != null && item.HorseComponent == null) weight += item.Weight * goods.GetElementNumber(i);
            }
            int wagons = BattleSettings.BaggageWagons ? Math.Min(MaxWagons, (int)(weight / 400f)) : 0;
            for (int k = 0; k < wagons; k++) want.Add(("draught", "sumpter_horse"));
            int drivers = Math.Min(8, (pack + stock + wagons + 3) / 4);
            for (int k = 0; k < drivers; k++) want.Add(("driver", null));
            int followers = Math.Min(MaxFollowers, party.MemberRoster.TotalManCount / 20);
            for (int k = 0; k < followers; k++) want.Add(("follower", null));
            // Remove what is no longer there (sold, slaughtered, lost), then add what is missing.
            foreach (var g in _members.GroupBy(m => (m.Kind, m.ItemId)).ToList())
            {
                int keep = want.Count(w => w.Kind == g.Key.Kind && w.Item == g.Key.ItemId);
                foreach (Member m in g.Skip(keep).ToList()) Drop(m);
            }
            _members.RemoveAll(m => { bool gone = m.Agent == null || !m.Agent.IsActive(); if (gone) m.Cart?.Remove(); return gone; });
            if (add) foreach (var g in want.GroupBy(w => w))
            {
                int have = _members.Count(m => m.Kind == g.Key.Kind && m.ItemId == g.Key.Item);
                for (int k = have; k < g.Count(); k++) Add(g.Key.Kind, g.Key.Item, me);
            }
        }

        private void Add(string kind, string itemId, Agent me)
        {
            int slot = _members.Count;
            Vec2 at = SlotPoint(me.Position.AsVec2, slot, out _);
            Vec3 pos = OnNavmesh(at);
            if (!pos.IsValid) pos = OnNavmesh(me.Position.AsVec2 - me.LookDirection.AsVec2.Normalized() * Rear);
            if (!pos.IsValid) return;
            Vec2 dir = me.LookDirection.AsVec2.Normalized();
            CultureObject culture = Hero.MainHero.Culture;
            Agent a = null;
            try
            {
                if (kind == "driver" || kind == "follower")
                {
                    CharacterObject c = kind == "driver" ? culture.Villager : (slot % 2 == 0 ? culture.Townswoman : culture.Townsman);
                    c = c ?? culture.Villager ?? culture.BasicTroop;
                    var data = new AgentBuildData(c).Team(Mission.PlayerTeam).TroopOrigin(new SimpleAgentOrigin(c)).InitialPosition(in pos).InitialDirection(in dir)
                        .CivilianEquipment(true).NoHorses(true).Controller(AgentControllerType.AI);
                    a = Mission.SpawnAgent(data);
                }
                else
                {
                    string shown = itemId == "mule" ? "mule_unmountable" : itemId == "pack_camel" || itemId == "camel" ? "pack_camel_unmountable" : itemId;
                    ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>(shown) ?? MBObjectManager.Instance.GetObject<ItemObject>(itemId);
                    if (item == null) return;
                    ItemObject load = kind != "pack" ? null : MBObjectManager.Instance.GetObject<ItemObject>(shown.Contains("camel") ? (slot % 2 == 0 ? "camel_saddle_a" : "camel_saddle_b") : "mule_load_" + "abc"[slot % 3]);
                    a = Mission.SpawnMonster(new ItemRosterElement(item, 1), load != null ? new ItemRosterElement(load, 1) : default(ItemRosterElement), in pos, in dir);
                    a?.SetAgentFlags(a.GetAgentFlags() & ~AgentFlag.CanWander);
                }
            }
            catch (Exception e)
            {
                Log.Info($"baggage: a {kind} ({itemId}) could not be spawned: {e.GetType().Name}: {e.Message}");
                return;
            }
            if (a == null) return;
            var m = new Member { Agent = a, Kind = kind, ItemId = itemId };
            if (kind == "draught") m.Cart = CartRig.Create(Mission.Scene, pos.AsVec2);
            _members.Add(m);
        }

        private void Drop(Member m)
        {
            m.Cart?.Remove();
            if (m.Agent != null && m.Agent.IsActive()) m.Agent.FadeOut(true, true);
            _members.Remove(m);
        }

        private void Clear()
        {
            foreach (Member m in _members.ToList()) Drop(m);
            _members.Clear();
            _trail.Clear();
        }

        // ---------------------------------------------------------------- the march

        /// <summary>A member's place: <see cref="Rear"/> m back along the player's track, then two abreast.</summary>
        private Vec2 SlotPoint(Vec2 player, int slot, out Vec2 heading)
        {
            float back = Rear + (slot / 2) * Spacing;
            Vec2 at = PointBack(player, back, out heading);
            Vec2 side = heading.IsNonZero() ? heading.LeftVec() : new Vec2(1f, 0f);
            return at + side * (slot % 2 == 0 ? 1.1f : -1.1f);
        }

        private Vec2 PointBack(Vec2 player, float distance, out Vec2 heading)
        {
            Vec2 p = player;
            float left = distance;
            heading = Vec2.Zero;
            for (int i = _trail.Count - 1; i >= 0; i--)
            {
                Vec2 q = _trail[i];
                float seg = (q - p).Length;
                if (seg > 0.01f) heading = (p - q).Normalized();
                if (seg >= left && seg > 0.001f) return p + (q - p) * (left / seg);
                left -= seg;
                p = q;
            }
            Agent me = Mission.MainAgent;
            Vec2 look = me != null ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            if (!heading.IsNonZero()) heading = look;
            return p - heading * left;
        }

        private void Follow(Agent me)
        {
            Vec2 player = me.Position.AsVec2;
            Vec2 look = me.LookDirection.AsVec2.Normalized();
            float pace = Math.Max(1.4f, (me.MountAgent ?? me).GetCurrentVelocity().Length * 1.1f);
            float hurry = Math.Min(Math.Max(3f, pace), MaxPace);
            Vec2 centre = Centre;
            bool trainNear = centre.IsValid && (centre - player).Length < CutOffRange;
            for (int i = 0; i < _members.Count; i++)
            {
                Member m = _members[i];
                if (m.Agent == null || !m.Agent.IsActive()) continue;
                Vec2 slot = SlotPoint(player, i, out _);
                float behind = (m.Agent.Position.AsVec2 - slot).Length;
                Vec2 toAgent = m.Agent.Position.AsVec2 - player;
                bool unseen = Vec2.DotProduct(toAgent.Normalized(), look) < 0f || toAgent.Length > 400f;
                if (behind > 150f && unseen && trainNear)
                {
                    Vec3 there = OnNavmesh(slot);
                    if (there.IsValid) { m.Agent.TeleportToPosition(there); CaughtUp++; }
                    continue;
                }
                // Far from its place (left behind): hops of Hop metres towards it -- an order hundreds of metres away
                // stalled (the cut-off train crept at 0.5 m/s and never rejoined).
                Vec3 at = behind > Hop * 1.5f ? HopTowards(m.Agent.Position.AsVec2, slot) : OnNavmesh(slot);
                if (i == 0) LastFollow = $"first member at ({m.Agent.Position.x:F0},{m.Agent.Position.y:F0}), its place ({slot.x:F0},{slot.y:F0}) {behind:F0} m off, order ({at.x:F0},{at.y:F0}), train near {trainNear}, unseen {unseen}";
                if (!trainNear && unseen && behind > Hop)
                {
                    // Left far behind and out of sight, agents hundreds of metres from the player still crawl (~1 m/s
                    // whatever the order): the train makes up the rest of its pace unseen, as PartyPresence's parties
                    // do, in steps along its way.
                    float gap = Math.Max(0f, hurry - m.Agent.GetCurrentVelocity().Length) * 0.5f;
                    Vec2 dir = (slot - m.Agent.Position.AsVec2).Normalized();
                    Vec3 step = gap > 0.05f ? OnNavmesh(m.Agent.Position.AsVec2 + dir * gap) : Vec3.Invalid;
                    if (step.IsValid) m.Agent.TeleportToPosition(step);
                }
                if (!at.IsValid) continue;
                m.Agent.SetMaximumSpeedLimit(behind > 12f ? hurry : Math.Min(pace, MaxPace), false);
                var wp = new WorldPosition(Mission.Scene, at);
                m.Agent.SetScriptedPosition(ref wp, false, behind > 12f ? Agent.AIScriptedFrameFlags.NeverSlowDown : Agent.AIScriptedFrameFlags.None);
            }
        }

        private Vec3 HopTowards(Vec2 from, Vec2 to)
        {
            Vec2 dir = (to - from).Normalized();
            Vec2 side = dir.LeftVec();
            foreach (float off in new[] { 0f, 8f, -8f, 16f, -16f })
            {
                Vec3 at = OnNavmesh(from + dir * Hop + side * off);
                if (at.IsValid) return at;
            }
            return OnNavmesh(to);
        }

        private void CheckCutOff(Agent me)
        {
            Vec2 c = Centre;
            if (!c.IsValid || _members.Count == 0) { if (CutOff) Rejoined(); return; }
            float d = (c - me.Position.AsVec2).Length;
            _farFor = d > CutOffRange ? _farFor + 0.5f : 0f;
            if (!CutOff && _farFor >= 60f)
            {
                CutOff = true;
                Say("Your baggage train is cut off: what it carries is out of reach until it rejoins you.");
            }
            else if (CutOff && d < RejoinRange) Rejoined();
        }

        private void Rejoined()
        {
            CutOff = false;
            _farFor = 0f;
            Say("Your baggage train has caught up.");
        }

        // ---------------------------------------------------------------- in a battle

        private void Battle(Agent me)
        {
            Vec2 c = Centre;
            if (!c.IsValid) return;
            Team ours = Mission.PlayerTeam, theirs = Mission.GetMissionBehavior<OpenWorldBattles>()?.EnemyTeam;
            var train = new HashSet<Agent>(_members.Select(m => m.Agent));
            int guards = 0, enemies = 0;
            foreach (Agent a in Mission.Agents)
            {
                if (!a.IsHuman || !a.IsActive() || train.Contains(a) || (a.Position.AsVec2 - c).Length > GuardRange) continue;
                if (a.Team == ours) guards++;
                else if (theirs != null && a.Team == theirs) enemies++;
            }
            // Followers run from the fight; the beasts and drivers stand where they are.
            foreach (Member m in _members.Where(m => m.Kind == "follower" && m.Agent != null && m.Agent.IsActive()))
            {
                Vec2 away = (m.Agent.Position.AsVec2 - me.Position.AsVec2).Normalized();
                Vec3 at = OnNavmesh(m.Agent.Position.AsVec2 + away * 20f);
                if (!at.IsValid) continue;
                m.Agent.SetMaximumSpeedLimit(-1f, false);
                var wp = new WorldPosition(Mission.Scene, at);
                m.Agent.SetScriptedPosition(ref wp, false);
            }
            _unguardedFor = guards == 0 ? _unguardedFor + 0.5f : 0f;
            if (_unguardedFor >= 10f && !_sentEnemy && theirs != null)
            {
                Formation f = theirs.FormationsIncludingEmpty.Where(x => x.CountOfUnits > 0).OrderBy(x => (x.CachedAveragePosition - c).LengthSquared).FirstOrDefault();
                if (f != null)
                {
                    Vec3 at = OnNavmesh(c);
                    if (at.IsValid)
                    {
                        f.SetMovementOrder(MovementOrder.MovementOrderMove(new WorldPosition(Mission.Scene, at)));
                        _sentEnemy = true;
                        Say("The enemy goes for your unguarded baggage!");
                    }
                }
            }
            _heldFor = guards == 0 && enemies > 0 ? _heldFor + 0.5f : 0f;
            if (_heldFor >= 20f && !_taken) { _taken = true; TakeTrain(); }   // once a battle
        }

        /// <summary>The enemy took the train: a quarter of the goods (food and trade goods) and of the pack animals.</summary>
        private void TakeTrain()
        {
            _heldFor = 0f;
            Taken++;
            ItemRoster goods = MobileParty.MainParty.ItemRoster;
            int lost = 0;
            for (int i = goods.Count - 1; i >= 0; i--)
            {
                ItemObject item = goods.GetItemAtIndex(i);
                int n = goods.GetElementNumber(i);
                if (item == null || n <= 0) continue;
                bool baggage = item.IsFood || item.IsTradeGood || item.HorseComponent?.IsPackAnimal == true;
                if (!baggage) continue;
                int take = (int)Math.Ceiling(n * 0.25f);
                goods.AddToCounts(item, -take);
                if (BattleSettings.BaggageLoot) _spoils.AddToCounts(item, take);
                lost += take;
            }
            LastReport = $"the baggage train was taken: {lost} loads lost";
            Say($"The enemy has taken your baggage train! {lost} loads of goods, food and pack animals are lost.");
            Log.Info("baggage: " + LastReport);
            foreach (Member m in _members.Where(m => m.Kind == "pack").Take((int)Math.Ceiling(_members.Count(x => x.Kind == "pack") * 0.25f)).ToList()) Drop(m);
        }

        private Vec3 OnNavmesh(Vec2 p)
        {
            Scene scene = Mission.Scene;
            float h = scene.GetTerrainHeight(p, true);
            if (h < Naval.WorldWater.SeaLevelAt(scene, p) + 0.2f) return Vec3.Invalid;
            var face = PathFaceRecord.NullFaceRecord;
            Vec3 at = new Vec3(p.x, p.y, h + 0.3f);
            scene.GetNavMeshFaceIndex(ref face, at, true);
            return face.IsValid() ? at : Vec3.Invalid;
        }

        public override void AfterStart()
        {
            if (Campaign.Current != null) CampaignEvents.OnPlayerBattleEndEvent.AddNonSerializedListener(this, OnPlayerBattleEnd);
        }

        /// <summary>baggage_loot: the taken goods are the battle's spoils: won, they come back; lost, they are gone.</summary>
        private void OnPlayerBattleEnd(TaleWorlds.CampaignSystem.MapEvents.MapEvent e)
        {
            try
            {
                if (_spoils.Count == 0) return;
                if (BattleSettings.BaggageTrain && BattleSettings.BaggageLoot && e != null && e.WinningSide == e.PlayerSide)
                {
                    int back = 0;
                    foreach (ItemRosterElement el in _spoils) { MobileParty.MainParty.ItemRoster.AddToCounts(el.EquipmentElement, el.Amount); back += el.Amount; }
                    Say($"You win the field, and your baggage is yours again: {back} loads recovered.");
                    Log.Info($"baggage: {back} loads recovered with the victory");
                }
                _spoils.Clear();
            }
            catch (Exception ex) { Log.Info($"baggage: the spoils: {ex.GetType().Name}: {ex.Message}"); _spoils.Clear(); }
        }

        protected override void OnEndMission()
        {
            CampaignEvents.OnPlayerBattleEndEvent.ClearListeners(this);
            foreach (Member m in _members) m.Cart?.Remove();
            _members.Clear();
            _spoils.Clear();
            CutOff = false;
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
    }
}
