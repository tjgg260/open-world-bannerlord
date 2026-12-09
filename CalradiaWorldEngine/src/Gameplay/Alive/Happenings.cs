using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Baggage;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The roadside director (ALIVE_WORLD.md section 1, foundation A2), behind battle_settings alive_encounters
    /// (1 = a rider meets something every ~5-8 minutes on a busy road, 2 = busy, for tests; 0 = off; decision 1, the
    /// recommended default). Wave 1's four kinds, all driven by what is true in the campaign:
    /// <list type="bullet">
    /// <item><b>Pilgrims</b> walking the road toward you, by day (fewer when the land is at war).</item>
    /// <item><b>Refugees</b> from a village that really is looted, walking to its town.</item>
    /// <item><b>A broken wagon</b> by the road, by day, more in rain.</item>
    /// <item><b>A wounded soldier</b> within 3 km of a land battle under 2 campaign days old (<see cref="HappeningsBehavior"/>).</item>
    /// </list>
    /// Every 5 s the director looks at the road the player is on (<see cref="RoadLines"/>); each road kilometre travelled
    /// rolls (0.35, seeded by road, kilometre and campaign day, so a reload meets the same thing), with a global
    /// cooldown of 6 real minutes (2 at alive_encounters=2) and one of each kind a day in each 5 km region. A scene is
    /// built 600-900 m ahead along the road (never in view within 200 m: F5), at least 250 m from a settlement, on the
    /// navmesh, and torn down 1.2 km behind out of view or 3 campaign hours after. One at a time. Not during a battle,
    /// a conversation, a menu or inside an interior. What the player chose is a <see cref="HappeningsBehavior"/>
    /// outcome (decision 2, as seen: Knowledge facts once that layer is on main).
    /// Native incidents are <see cref="PhysicalIncidents"/>' (alive_incidents): while one is staged on the road,
    /// no roadside scene is built.
    /// </summary>
    public sealed partial class Happenings : MissionLogic
    {
        public enum Kind { Pilgrims, Refugees, BrokenWagon, Wounded, Deserters, LostChild, Duel, Funeral,
                           // R-147 roadside moments (Happenings.Moments.cs; roadside_moments): built only with that switch on.
                           Traveller, Sheep, Brawl, Pedlar, DeadHorse, Hunter, Messenger, Ford, Beggar }

        public sealed class Live
        {
            public Kind Kind;
            public Vec2 At;                    // the scene's centre (on the road)
            public int Road = -1;
            public float Along;                // its place along the road
            public int Dir = 1;                // the way its walkers go along the road (+1 / -1)
            public float Speed;                // walkers' pace, m/s (0 = they stay)
            public readonly List<Agent> People = new List<Agent>();
            public readonly List<GameEntity> Props = new List<GameEntity>();
            public Settlement Near, Goal;
            public Village Village;            // refugees: their village
            public HappeningsBehavior.Battle Battle;
            public ItemRoster Goods;           // the wagon's goods
            public double BuiltHour;
            public float ClosestApproach = float.MaxValue;
            public bool Done;                  // the player made a choice
            public bool Halted;                // walkers stopped for the player
            public string Choice = "";
            public bool Told;                  // the scene's first-hand fact has been told
            // The added kinds (Happenings.More.cs).
            public Agent Child;                // lost child
            public bool Following;             // the child (or the funeral's guest) goes with the player
            public Settlement Home;            // the child's village
            public HappeningsBehavior.Death Death;   // funeral: whose
            public CartRig Cart;               // funeral: the bier's cart
            public readonly List<GameEntity> Shroud = new List<GameEntity>();
            public Vec2 GraveAt;
            public bool AtGrave, Walked;
            public Hero HeroA, HeroB;          // duel
            public Agent DuelA, DuelB;
            public FistFights.Fight Bout;
            public int DuelWinner = -1;        // 0 = A, 1 = B
            public bool Escort;                // refugees: the player sees them to their town
            public float AwayFor;
            public int PrevRoad = -1;          // alive_roadside_escort_walk: the piece they came off (not walked back onto)
            public float StuckFor;             // alive_roadside_escort_walk: seconds at a road's end with no way on
            public int Count;                  // deserters: how many
            // R-147 roadside moments (Happenings.Moments.cs).
            public int Scene = -1;             // the moment catalogue's row (-1: built by the old director or a test)
            public int Variant;                // which of the kind's variants (its lines and cast)
            public bool Counted;               // met or ridden past: the next gap has started
            public float BuiltAt;              // the riding clock when it was staged (MomentRules.Clock)
        }

        public const float AheadMin = 600f, AheadMax = 900f, FromSettlement = 250f, TearDown = 1200f;

        public static Happenings Instance => Mission.Current?.GetMissionBehavior<Happenings>();

        private RoadLines _roads;
        private float _t, _nextLook, _nextWalk, _lastBuilt = -10000f;
        private int _lastRoad = -1;
        private float _lastAlong, _travelled;
        private int _lastKm = int.MinValue;
        private readonly Dictionary<Agent, Live> _of = new Dictionary<Agent, Live>();

        public Live Current { get; private set; }
        public int Built { get; private set; }
        public int Rolls { get; private set; }
        /// <summary>Tests: the chance that every roll lost so far lost (the product of 1 - chance over the rolls whose dice said nothing). A ride with no
        /// scene in it is bad luck, not a fault, while this stays over a few in a hundred (vc6 run 20261125_005648: six rolls at 0.35, all nothing, 7.5 %).</summary>
        public float MissOdds { get; private set; } = 1f;
        /// <summary>Natural scenes built under <see cref="HoldMetres"/> from the player (alive_roadside_hold keeps this at 0).</summary>
        public int BuiltTooNear { get; private set; }
        /// <summary>Scenes put off because their point ahead was too near the player (the road ended, or bent back).</summary>
        public int Deferred { get; private set; }
        /// <summary>No scene is built nearer the player than this (the F5 rule: nothing appears in view within 200 m).</summary>
        public const float HoldMetres = 220f;
        private bool _deferred;
        public int TornDown { get; private set; }
        public int BuiltInView { get; private set; }
        internal RoadLines Roads => _roads ?? (_roads = RoadLines.Load(Mission.SceneName));

        public Live Of(Agent a) => a != null && _of.TryGetValue(a, out Live l) ? l : null;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            try
            {
                RoadsideTalk.Tick(dt);
                TavernBrawl.Tick();
                Contests.Tick();
                if (Current == null && BattleSettings.AliveEncounters <= 0) return;
                if (Current != null && BattleSettings.AliveEncounters <= 0) { Remove(); RemoveBehind(); return; }
                Agent me = Mission.MainAgent;
                if (me == null || !me.IsActive() || Campaign.Current == null) return;
                if (_t > _nextWalk) { _nextWalk = _t + 0.5f; Walk(me); }
                if (_t > _nextLook) { _nextLook = _t + (BattleSettings.RoadsideMoments ? MomentLookSeconds : 5f); Look(me); }
            }
            catch (Exception e)
            {
                Log.Info($"happenings: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _nextLook = _t + 30f;
            }
        }

        private static bool Busy()
        {
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation) return true;
            if (Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return true;
            if (Campaign.Current?.CurrentMenuContext != null) return true;
            if (Interiors.Interiors.IsInside) return true;
            if (Context.OpenWorldCampaignContext.InPlayerFight) return true;
            MobileParty mp = MobileParty.MainParty;
            return mp == null || mp.CurrentSettlement != null || mp.MapEvent != null || mp.IsCurrentlyAtSea || mp.SiegeEvent != null;
        }

        // ---------------------------------------------------------------- the director

        private void Look(Agent me)
        {
            if (BattleSettings.RoadsideMoments) { MomentLook(me); return; }   // R-147: the moments' own pacing (Happenings.Moments.cs)
            Vec2 p = me.Position.AsVec2;
            if (Current != null)
            {
                float d = (Current.At - p).Length;
                Current.ClosestApproach = Math.Min(Current.ClosestApproach, d);
                if (Current.Following || Current.Escort) return;   // a child taken home, mourners walked with, refugees seen to town: the player is part of the scene
                bool behind = Vec2.DotProduct((Current.At - p).Normalized(), me.LookDirection.AsVec2.Normalized()) < 0.2f;
                bool stale = CampaignTime.Now.ToHours - Current.BuiltHour > 3 && Current.ClosestApproach < 200f;
                float tear = BattleSettings.AliveRoadsideWeights && Current.Speed > 0f ? TearDown * 2f : TearDown;   // walkers go on when the player turns back
                if ((d > tear && behind) || (stale && behind && d > 200f)) Remove();
                return;
            }
            if (Busy()) return;
            string incident = PhysicalIncidents.Instance?.State;
            if (incident == "waiting" || incident == "met") return;   // a native incident is staged on the road
            if (!Roads.Nearest(p, 40f, out int road, out float along, out _))
            {
                _lastRoad = -1;
                return;
            }
            if (road == _lastRoad) _travelled += Math.Abs(along - _lastAlong);
            int dir = road == _lastRoad && along < _lastAlong ? -1 : 1;
            _lastRoad = road;
            _lastAlong = along;
            int km = (int)(_travelled / 1000f);
            if (km == _lastKm && !_deferred) return;
            _lastKm = km;
            float cooldown = BattleSettings.AliveEncounters >= 2 ? 120f : BattleSettings.AliveEncountersCooldown;
            if (_t - _lastBuilt < cooldown) return;
            if (!_deferred) Rolls++;
            int day = (int)CampaignTime.Now.ToDays;
            var rnd = new Random(Seed(road, (int)(along / 1000f), day));
            float chance = RollChance(p) * (BattleSettings.AliveEncounters >= 2 ? 2f : 1f);
            if (rnd.NextDouble() >= chance)
            {
                if (!_deferred) MissOdds *= 1f - Math.Min(1f, chance);
                Log.Info($"happenings: roll {Rolls} at {_t:F0} s, ridden {_travelled:F0} m: chance {chance:F2}, nothing");
                return;
            }
            float ahead = AheadMin + (float)rnd.NextDouble() * (AheadMax - AheadMin);
            if (BattleSettings.AliveRoadsideHold)
            {
                // The point ahead is walked over the road's junctions: clamped to the piece the player is on (630 m on
                // average) it could land beside him (35 m, runs 20261025_112112 and 115852). Still too near (a road's end, a
                // hairpin): the scene waits, and this roll is tried again in 5 s from farther along.
                Roads.Walk(road, along, dir, ahead, out int road2, out float along2, out int dir2);
                Vec2 far = Roads.PointAt(road2, along2, out _);
                if ((far - p).Length < HoldMetres)
                {
                    if (!_deferred) Deferred++;
                    _deferred = true;
                    return;
                }
                _deferred = false;
                Kind? held = Choose(far, rnd);
                Log.Info($"happenings: roll {Rolls} at {_t:F0} s, ridden {_travelled:F0} m: chance {chance:F2}, {held?.ToString() ?? "no kind fits"}");
                if (held != null) Build(held.Value, road2, along2, -dir2, rnd);
                return;
            }
            Vec2 spot = Roads.PointAt(road, along + dir * ahead, out _);
            Kind? kind = Choose(spot, rnd);
            Log.Info($"happenings: roll {Rolls} at {_t:F0} s, ridden {_travelled:F0} m: chance {chance:F2}, {kind?.ToString() ?? "no kind fits"}");
            if (kind == null) return;
            Build(kind.Value, road, along + dir * ahead, -dir, rnd);
        }

        /// <summary>The chance of a scene a road kilometre: 0.35 on a T1-T2 road, 0.25 on T3, 0.15 off the roads, and a
        /// third of that for a marching army or a big column (alive_roadside_weights; ALIVE_WORLD 1.3).</summary>
        private static float RollChance(Vec2 at)
        {
            if (!BattleSettings.AliveRoadsideWeights) return 0.35f;
            float c = 0.35f;
            try
            {
                int tier = CalradiaWorldEngine.Gameplay.Roads.RoadNetwork.Current?.TierAt(at) ?? 0;
                c = tier == 0 ? 0.15f : tier >= 3 ? 0.25f : 0.35f;
                MobileParty mp = MobileParty.MainParty;
                if (mp != null && (mp.Army != null || mp.MemberRoster.TotalManCount > 80)) c *= 0.35f;
            }
            catch (Exception e)
            {
                Log.Info($"happenings: tier read failed: {e.GetType().Name}: {e.Message}");
            }
            return c;
        }

        private static int Seed(int road, int km, int day) => unchecked(road * 73856093 ^ km * 19349663 ^ day * 83492791);

        /// <summary>Which kind fits the spot, weighted by what is true there; null when none may happen.</summary>
        private Kind? Choose(Vec2 spot, Random rnd)
        {
            Dictionary<Kind, float> w = Weights(spot, true);
            if (w == null || w.Count == 0) return null;
            double roll = rnd.NextDouble() * w.Values.Sum();
            foreach (var kv in w)
            {
                roll -= kv.Value;
                if (roll <= 0) return kv.Key;
            }
            return w.Keys.Last();
        }

        /// <summary>The kinds with a cause at the spot and their weights (null: too near a settlement). <paramref name="perRegionDay"/>: one of
        /// each kind a day in each 5 km region (the old director; R-147's moments space kinds by their own rule instead).</summary>
        private Dictionary<Kind, float> Weights(Vec2 spot, bool perRegionDay)
        {
            if (NearSettlement(spot, FromSettlement) != null) return null;
            HappeningsBehavior hb = HappeningsBehavior.Instance;
            float hour = CampaignTime.Now.CurrentHourInDay;
            bool day = hour >= 6f && hour < 19.5f;
            Settlement near = Nearest(spot);
            var w = new Dictionary<Kind, float>();
            if (day) w[Kind.Pilgrims] = near?.MapFaction != null && near.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction) ? 0.5f : 1f;
            if (day && BattleSettings.AliveRoadsideWeights && near != null && CalradiaWorldEngine.Gameplay.Festivals.Festivals.HolyDay(near) != null) w[Kind.Pilgrims] = w[Kind.Pilgrims] * 3f;   // a feast day fills the pilgrim roads
            if (LootedVillageNear(spot, 4000f) != null || WorldStory.WorldReach.RefugeesFleeNear(spot)) w[Kind.Refugees] = 6f;   // (a sacked town's country too, world_story)
            if (day) w[Kind.BrokenWagon] = Raining(spot) ? 2f : 1f;
            if (hb?.BattleNear(spot, 3000f, 48) != null) w[Kind.Wounded] = 5f;
            MoreWeights(w, spot, day, near, hb);
            if (BattleSettings.RoadsideMoments) MomentWeights(w, spot, day, near, hb);   // R-147's kinds
            if (perRegionDay) foreach (Kind k in w.Keys.ToList()) if (hb != null && !hb.Ready(k.ToString(), spot)) w.Remove(k);
            return w;
        }

        private static bool Raining(Vec2 scene)
        {
            try
            {
                MapWeatherModel.WeatherEvent e = Campaign.Current.Models.MapWeatherModel.GetWeatherEventInPosition(LivingWorld.SceneToMap(scene));
                return e == MapWeatherModel.WeatherEvent.LightRain || e == MapWeatherModel.WeatherEvent.HeavyRain;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static Vec2 ScenePos(Settlement s) => LivingWorld.MapToScene(s.Position.ToVec2());

        private static Settlement NearSettlement(Vec2 at, float range) =>
            Settlement.All.FirstOrDefault(s => (s.IsTown || s.IsCastle || s.IsVillage || s.IsHideout) && (ScenePos(s) - at).Length < range);

        private static Settlement Nearest(Vec2 at, Func<Settlement, bool> where = null) =>
            Settlement.All.Where(s => (s.IsTown || s.IsCastle || s.IsVillage) && (where == null || where(s))).OrderBy(s => (ScenePos(s) - at).LengthSquared).FirstOrDefault();

        private static Village LootedVillageNear(Vec2 at, float range) =>
            Village.All.Where(v => v.VillageState == Village.VillageStates.Looted && (ScenePos(v.Settlement) - at).Length < range)
                .OrderBy(v => (ScenePos(v.Settlement) - at).LengthSquared).FirstOrDefault();

        // ---------------------------------------------------------------- building

        /// <summary>Tests: a kind built now, `ahead` metres along the road the player is on (or along their heading off
        /// the road), whatever the rolls and cooldowns.</summary>
        public Live Force(Kind kind, float ahead = 250f)
        {
            Agent me = Mission.MainAgent;
            if (me == null) return null;
            if (Current != null) Remove();
            Vec2 p = me.Position.AsVec2;
            var rnd = new Random((int)(_t * 1000) ^ (int)kind);
            if (Roads.Nearest(p, 300f, out int road, out float along, out _))
            {
                Vec2 fwd = me.LookDirection.AsVec2.Normalized();
                Roads.PointAt(road, along, out Vec2 heading);
                int dir = Vec2.DotProduct(heading, fwd) >= 0 ? 1 : -1;
                float target = along + dir * ahead;
                if (target < 0 || target > Roads.Length(road)) { dir = -dir; target = along + dir * ahead; }
                return Build(kind, road, target, -dir, rnd);
            }
            return BuildAt(kind, p + me.LookDirection.AsVec2.Normalized() * ahead, -1, 0f, 1, rnd);
        }

        private Live Build(Kind kind, int road, float along, int walkDir, Random rnd)
        {
            along = MathF.Clamp(along, 0f, Roads.Length(road));
            Vec2 at = Roads.PointAt(road, along, out _);
            return BuildAt(kind, at, road, along, walkDir, rnd);
        }

        private Live BuildAt(Kind kind, Vec2 at, int road, float along, int walkDir, Random rnd)
        {
            Agent me = Mission.MainAgent;
            var l = new Live { Kind = kind, At = at, Road = road, Along = along, Dir = walkDir, BuiltHour = CampaignTime.Now.ToHours };
            l.Near = Nearest(at);
            CultureObject culture = l.Near?.Culture ?? Hero.MainHero.Culture;
            Vec2 side = RoadSide(l);
            switch (kind)
            {
                case Kind.Pilgrims:
                {
                    int n = 3 + rnd.Next(6);
                    for (int i = 0; i < n; i++) Person(l, i % 2 == 0 ? culture.Villager : culture.VillageWoman ?? culture.Villager, at + Along(l, -i * 1.6f) + side * ((i % 2) * 1.2f - 0.6f), false);
                    l.Speed = 1.1f;
                    break;
                }
                case Kind.Refugees:
                {
                    l.Village = LootedVillageNear(at, 6000f) ?? Nearest(at, s => s.IsVillage)?.Village;
                    l.Goal = WorldStory.WorldReach.RefugeeGoal(l.Village) ?? l.Village?.Bound;   // (not back into a town just sacked, world_story)
                    if (l.Village != null) culture = l.Village.Settlement.Culture;
                    if (l.Goal != null && road >= 0)
                    {
                        // Toward their town along the road.
                        Vec2 ahead = Roads.PointAt(road, along + 50f, out _), back = Roads.PointAt(road, along - 50f, out _);
                        l.Dir = (ScenePos(l.Goal) - ahead).Length < (ScenePos(l.Goal) - back).Length ? 1 : -1;
                    }
                    int n = 6 + rnd.Next(7);
                    for (int i = 0; i < n; i++) Person(l, i % 3 == 1 ? culture.VillageWoman ?? culture.Villager : culture.Villager, at + Along(l, -i * 1.5f) + side * ((i % 2) * 1.4f - 0.7f), false);
                    Beast(l, "mule", at + Along(l, -n * 1.5f - 2f));
                    l.Speed = 0.9f;
                    break;
                }
                case Kind.BrokenWagon:
                {
                    Vec2 cart = at + side * 4f;
                    Prop(l, rnd.Next(2) == 0 ? "bd_cartbroken_a" : "bd_cartbroken_b", cart, Heading(l));
                    Prop(l, "bd_sack_a", cart + side * 2f + Along(l, 1.5f), 0f);
                    Prop(l, "bd_sack_a", cart + side * 2.4f - Along(l, 1.2f), 1.3f);
                    Agent carter = Person(l, rnd.Next(3) == 0 ? culture.Townsman ?? culture.Villager : culture.Villager, cart + Along(l, 1.8f) - side * 0.6f, false);
                    Pose(carter, "act_repair");
                    Beast(l, "mule", cart - Along(l, 4f) + side * 1.5f);
                    l.Goods = Goods(culture, rnd);
                    break;
                }
                case Kind.Wounded:
                {
                    l.Battle = HappeningsBehavior.Instance?.BattleNear(at, 3500f, 48);
                    CharacterObject troop = MBObjectManager.Instance.GetObject<CharacterObject>(l.Battle?.Troop ?? "") ??
                                            MBObjectManager.Instance.GetObject<CultureObject>(l.Battle?.LoserCulture ?? "")?.BasicTroop ?? culture.BasicTroop;
                    Agent man = Person(l, troop, at + side * 5f, true);
                    Pose(man, "act_dungeon_prisoner_sitting_ground_cycle");
                    break;
                }
                case Kind.Deserters: case Kind.LostChild: case Kind.Duel: case Kind.Funeral:
                    BuildMore(kind, l, at, rnd, culture, side);
                    break;
                default:
                    BuildMoment(kind, l, at, rnd, culture, side);   // R-147's kinds (Happenings.Moments.cs)
                    break;
            }
            if (l.People.Count == 0)
            {
                foreach (GameEntity e in l.Props) e?.Remove(0);
                l.Cart?.Remove();
                foreach (GameEntity e in l.Shroud) e?.Remove(0);
                Log.Info($"happenings: {kind} could not be placed at ({at.x:F0},{at.y:F0})");
                return null;
            }
            Current = l;
            Built++;
            _lastBuilt = _t;
            HappeningsBehavior.Instance?.Used(kind.ToString(), at);
            float dist = me != null ? (at - me.Position.AsVec2).Length : -1f;
            bool inView = me != null && dist < 200f && Vec2.DotProduct((at - me.Position.AsVec2).Normalized(), me.LookDirection.AsVec2.Normalized()) > 0.3f;
            if (inView) BuiltInView++;
            if (me != null && dist < 200f) BuiltTooNear++;
            Log.Info($"happenings: {kind} built at ({at.x:F0},{at.y:F0}), {dist:F0} m from the player, near {l.Near?.Name}: {l.People.Count} people ({l.People.Count(AnimationReady)} with animation state), {l.Props.Count} props" +
                     (l.Battle != null ? $"; the battle of {l.Battle.Winner} against {l.Battle.Loser}" : "") + (l.Village != null ? $"; from {l.Village.Name}" : ""));
            return l;
        }

        private Vec2 Heading(Live l)
        {
            if (l.Road < 0) return Mission.MainAgent?.LookDirection.AsVec2.Normalized() ?? new Vec2(1f, 0f);
            Roads.PointAt(l.Road, l.Along, out Vec2 h);
            return h.IsNonZero() ? h : new Vec2(1f, 0f);
        }

        private Vec2 Along(Live l, float metres) => Heading(l) * (metres * l.Dir);

        private Vec2 RoadSide(Live l) => Heading(l).LeftVec();

        private static float Heading(Vec2 v) => (float)Math.Atan2(v.y, v.x);

        private Agent Person(Live l, CharacterObject c, Vec2 p, bool armed, bool child = false)
        {
            if (c == null) { Log.Info("happenings: no character for a person"); return null; }
            Vec3 at = OnNavmesh(p);
            if (!at.IsValid) at = OnNavmesh(l.At);
            if (!at.IsValid) { Log.Info($"happenings: no navmesh for {c.Name} near ({p.x:F0},{p.y:F0})"); return null; }
            Vec2 dir = (Heading(l) * l.Dir).Normalized();
            if (!dir.IsNonZero()) dir = new Vec2(1f, 0f);
            try
            {
                var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c)).InitialPosition(in at).InitialDirection(in dir)
                    .CivilianEquipment(!armed).NoHorses(true).Controller(AgentControllerType.AI);
                Monster monster = null;
                if (child)   // D159: a child's skeleton, body and age, as AlivePeople.Spawn and native's CreateMaleChild
                {
                    monster = TaleWorlds.Core.FaceGen.GetMonsterWithSuffix(c.Race, "_child");
                    data.Monster(monster);
                    AlivePeople.AsChild(data, c);
                }
                Agent a = Mission.SpawnAgent(data);
                if (child && a != null)
                {
                    AnimationSystemData anim = monster.FillAnimationSystemData(MBGlobals.GetActionSet(ActionSetCode.GenerateActionSetNameWithSuffix(monster, c.IsFemale, "_child")), c.GetStepSize(), false);
                    a.SetActionSet(ref anim);
                    AlivePeople.CountChild(a);
                }
                l.People.Add(a);
                _of[a] = l;
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"happenings: {c.Name} could not be spawned: {e.Message}");
                return null;
            }
        }

        private void Beast(Live l, string item, Vec2 p)
        {
            ItemObject it = MBObjectManager.Instance.GetObject<ItemObject>(item);
            Vec3 at = OnNavmesh(p);
            if (it == null || !at.IsValid) return;
            try
            {
                Vec2 dir = Heading(l) * l.Dir;
                Agent a = Mission.SpawnMonster(new ItemRosterElement(it, 1), default(ItemRosterElement), in at, in dir);
                if (a == null) return;
                a.SetAgentFlags(a.GetAgentFlags() & ~AgentFlag.CanWander);
                l.People.Add(a);
                _of[a] = l;
            }
            catch (Exception e)
            {
                Log.Info($"happenings: a {item} could not be spawned: {e.Message}");
            }
        }

        private void Prop(Live l, string prefab, Vec2 p, Vec2 heading) => Prop(l, prefab, p, Heading(heading));

        private void Prop(Live l, string prefab, Vec2 p, float yaw)
        {
            try
            {
                GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, true);
                if (e == null) return;
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp(yaw);
                f.origin = new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true));
                e.SetGlobalFrame(in f);
                l.Props.Add(e);
            }
            catch (Exception e)
            {
                Log.Info($"happenings: prop {prefab}: {e.Message}");
            }
        }

        private static readonly System.Reflection.FieldInfo AgentPointer = typeof(Agent).GetField("_pointer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        /// <summary>Whether the agent has its animation state (native agent +0x588: the per-channel action data), which
        /// native GetCurrentActionType and its kin read unchecked (Native+0x6E217E, a read of 0x2470 when it is null). A
        /// deleted agent has none: the play tests' faded horse left under the player crashed the first talk that way
        /// (the roadside people themselves always had it). Kept as a guard before a talk.</summary>
        public static bool AnimationReady(Agent a)
        {
            try
            {
                if (a == null || !a.IsActive() || AgentPointer == null) return false;
                UIntPtr p = (UIntPtr)AgentPointer.GetValue(a);
                if (p == UIntPtr.Zero) return false;
                return System.Runtime.InteropServices.Marshal.ReadIntPtr(new IntPtr((long)p.ToUInt64() + 0x588)) != IntPtr.Zero;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Diagnostics: the native agent pointer (to match a crash dump's registers).</summary>
        public static string Ptr(Agent a)
        {
            try { return a == null ? "none" : $"0x{((UIntPtr)AgentPointer.GetValue(a)).ToUInt64():X}{(a.IsActive() ? "" : " (inactive)")}{(AnimationReady(a) ? "" : " NO-ANIM")}"; }
            catch (Exception) { return "?"; }
        }

        internal static void Pose(Agent a, string action)
        {
            if (a == null || !a.IsActive()) return;
            try
            {
                ActionIndexCache act = ActionIndexCache.Create(action);
                if (!MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) { Log.Info($"happenings: {action} not in {a.Name}'s action set"); return; }
                a.SetActionChannel(0, in act, ignorePriority: true, startProgress: KneelClip.StartOf(action));   // (anim_kneel_from)
            }
            catch (Exception e)
            {
                Log.Info($"happenings: pose {action}: {e.Message}");
            }
        }

        private static ItemRoster Goods(CultureObject culture, Random rnd)
        {
            var r = new ItemRoster();
            string[] goods = { "grain", "wine", "pottery", "linen", "oil", "cheese", "flax", "hides", "beer", "fish" };
            for (int i = 0; i < 3; i++)
            {
                ItemObject it = MBObjectManager.Instance.GetObject<ItemObject>(goods[rnd.Next(goods.Length)]);
                if (it != null) r.AddToCounts(it, 2 + rnd.Next(5));
            }
            return r;
        }

        /// <summary>A navmesh point at or near p (within 6 m). The road's own points can fail the 3D query just above the
        /// terrain (the road surface and its faces sit above it), so the height is tried at several lifts and the spot is
        /// searched outward. (The 2D, height-ignoring query crashed the engine here: read of 0x0 in Native+0x4CAE3B.)</summary>
        private Vec3 OnNavmesh(Vec2 p)
        {
            Scene scene = Mission.Scene;
            foreach (float r in new[] { 0f, 1.5f, 3f, 6f })
            {
                int n = r == 0f ? 1 : 8;
                for (int k = 0; k < n; k++)
                {
                    Vec2 q = p + new Vec2((float)Math.Cos(k * Math.PI / 4), (float)Math.Sin(k * Math.PI / 4)) * r;
                    float h = scene.GetTerrainHeight(q, true);
                    if (h < Naval.WorldWater.SeaLevelAt(scene, q) + 0.3f) continue;
                    var face = PathFaceRecord.NullFaceRecord;
                    foreach (float lift in new[] { 0.3f, 1f, 2f })
                    {
                        scene.GetNavMeshFaceIndex(ref face, new Vec3(q.x, q.y, h + lift), true);
                        if (face.IsValid()) return new Vec3(q.x, q.y, h + lift);
                    }
                }
            }
            return Vec3.Invalid;
        }

        /// <summary>Tests: the global cooldown forgotten (a forced scene sets it).</summary>
        public void ResetCooldownForTest()
        {
            _lastBuilt = -10000f;
            _lastKm = int.MinValue;
        }

        // ---------------------------------------------------------------- walking and leaving

        private void Walk(Agent me)
        {
            if (Current != null) WalkOne(me, Current);
            for (int i = _behind.Count - 1; i >= 0; i--) WalkOne(me, _behind[i]);   // R-147: moments ridden past walk on until they go
        }

        private void WalkOne(Agent me, Live l)
        {
            l.People.RemoveAll(a => !a.IsActive());
            if (l.People.Count == 0) { RemoveLive(l); return; }
            MoreTick(me, l);
            bool talking = Mission.Mode == MissionMode.Conversation || Campaign.Current?.ConversationManager?.IsConversationInProgress == true;
            if (l.Speed <= 0f || l.Road < 0 || talking) return;
            // The player close: they stop to meet him (a conversation started with an agent in scripted movement
            // crashed the engine in a native agent call).
            if (!l.Escort && !l.Following && l.People.Any(a => (a.Position.AsVec2 - me.Position.AsVec2).Length < 25f)) { Halt(l); return; }
            l.Halted = false;
            if (l.Kind == Kind.Refugees && l.Goal != null && (ScenePos(l.Goal) - l.At).Length < FromSettlement)
            {
                l.Speed = 0f;   // at their town: they wait at its edge
                return;
            }
            // The group's centre moves on along the road; each walker keeps its place in the file.
            l.Along = MathF.Clamp(l.Along + l.Dir * l.Speed * 0.5f, 0f, Roads.Length(l.Road));
            if (BattleSettings.AliveRoadsideEscortWalk && l.Goal != null) GoOnToward(l);
            l.At = Roads.PointAt(l.Road, l.Along, out _);
            Vec2 side = RoadSide(l);
            for (int i = 0; i < l.People.Count; i++)
            {
                Agent a = l.People[i];
                Vec2 slot = Roads.PointAt(l.Road, MathF.Clamp(l.Along - l.Dir * (i * 1.6f - 6f), 0f, Roads.Length(l.Road)), out _) + side * ((i % 2) * 1.3f - 0.65f);
                Vec3 at = OnNavmesh(slot);
                if (!at.IsValid) continue;
                a.SetMaximumSpeedLimit(l.Speed * 1.3f, false);
                var wp = new WorldPosition(Mission.Scene, at);
                a.SetScriptedPosition(ref wp, false);
            }
            AfterWalk(l);
        }

        /// <summary>alive_roadside_escort_walk: walkers with a town to reach (refugees) go on over junctions, onto the joined piece whose
        /// far end is nearest their town. In 0.1 their walk was clamped to the piece they started on (pieces average 630 m), so they
        /// stopped at the first junction; an escort never arrived, and while it lasted no other roadside scene came. At a road's end
        /// with no way on for 20 s, an escort ends: within 2 km of the town they go on alone and thank the player as if seen in.</summary>
        private void GoOnToward(Live l)
        {
            float len = Roads.Length(l.Road);
            bool atEnd = l.Dir > 0 ? l.Along >= len - 0.01f : l.Along <= 0.01f;
            if (!atEnd) { l.StuckFor = 0f; return; }
            Vec2 goal = ScenePos(l.Goal);
            Vec2 here = Roads.PointAt(l.Road, l.Along, out _);
            if (Roads.NextToward(l.Road, l.Dir > 0, goal, l.PrevRoad, out int next, out bool nextFromEnd))
            {
                Vec2 far = Roads.PointAt(next, nextFromEnd ? 0f : Roads.Length(next), out _);
                if ((far - goal).Length < (here - goal).Length + 150f)   // (no long way round, away from their town)
                {
                    l.PrevRoad = l.Road;
                    l.Road = next;
                    l.Along = nextFromEnd ? Roads.Length(next) : 0f;
                    l.Dir = nextFromEnd ? -1 : 1;
                    l.StuckFor = 0f;
                    return;
                }
            }
            l.StuckFor += 0.5f;
            if (l.StuckFor < 20f || !l.Escort || l.Done) return;
            float left = (here - goal).Length;
            Log.Info($"happenings: {l.Kind} at a road's end {left:F0} m from {l.Goal.Name} with no way on");
            if (left < 2000f)
            {
                foreach (Hero n in l.Goal.Notables) TaleWorlds.CampaignSystem.Actions.ChangeRelationAction.ApplyPlayerRelation(n, 3, false, true);
                InformationManager.DisplayMessage(new InformationMessage($"{l.Goal.Name} is in sight. The refugees thank you and go on alone.", Colors.Green));
                Resolve(l, "escorted them to town");
            }
            else
            {
                InformationManager.DisplayMessage(new InformationMessage("The refugees take their own way from here. They thank you for your company."));
                Resolve(l, "walked with them a while");
            }
            l.Escort = false;
        }

        /// <summary>The walkers stand where they are (scripted movement off).</summary>
        public void Halt(Live l)
        {
            if (l == null || l.Halted) return;
            l.Halted = true;
            foreach (Agent a in l.People.Where(a => a.IsActive()))
            {
                try { a.DisableScriptedMovement(); a.SetMaximumSpeedLimit(-1f, false); }
                catch (Exception e) { Log.Info($"happenings: halt: {e.Message}"); }
            }
        }

        /// <summary>The scene goes (out of view, or by the test).</summary>
        public void Remove()
        {
            Live l = Current;
            if (l == null) return;
            Current = null;
            Tear(l);
        }

        /// <summary>A scene goes, whether it is the current one or one ridden past (R-147).</summary>
        private void RemoveLive(Live l)
        {
            if (l == null) return;
            if (l == Current) { Remove(); return; }
            if (_behind.Remove(l)) Tear(l);
        }

        private void Tear(Live l)
        {
            var going = l.People.ToList();
            l.People.Clear();
            foreach (Agent a in going)
            {
                _of.Remove(a);
                try { if (a.IsActive()) a.FadeOut(true, true); } catch (Exception e) { Log.Info($"happenings: fade: {e.Message}"); }
            }
            foreach (GameEntity e in l.Props)
            {
                try { e?.Remove(0); } catch (Exception ex) { Log.Info($"happenings: prop removal: {ex.Message}"); }
            }
            l.Props.Clear();
            l.Cart?.Remove();
            foreach (GameEntity sh in l.Shroud) { try { sh?.Remove(0); } catch (Exception) { } }
            l.Shroud.Clear();
            TornDown++;
            Log.Info($"happenings: {l.Kind} torn down ({(l.Done ? l.Choice : "no choice made")})");
        }

        /// <summary>The choice is made: recorded, and the walkers go on (the carter, mended, drives off).</summary>
        internal void Resolve(Live l, string choice)
        {
            if (l == null) return;
            l.Done = true;
            l.Choice = choice;
            HappeningsBehavior.Instance?.Record(l.Kind.ToString(), l.At, choice);
            RoadsideExtras.Resolved(l, choice);
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (affected != null && _of.TryGetValue(affected, out Live l))
            {
                _of.Remove(affected);
                l.People.Remove(affected);
            }
        }

        protected override void OnEndMission()
        {
            Current = null;
            _of.Clear();
        }
    }
}
