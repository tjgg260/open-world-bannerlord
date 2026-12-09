using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Night;
using CalradiaWorldEngine.Gameplay.People;
using CalradiaWorldEngine.Gameplay.Routines;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// A castle's garrison seen from outside (R-119 and R-121 week 5, P6a: tools/design/SARGOT_PEOPLE.md section 3, CASTLE_POPULATION.md; switches castle_garrison_outside, castle_watch, castle_night, all default 0).
    /// Outside a visit nothing stood in a castle: its guard spots (sp_guard*) were used only by SettlementPeople while the castle was visited. With castle_garrison_outside the castle the player rides up to (within 450 m, past the 200 m where nothing appears in view) has its
    /// men on their posts, as many as the rules say (CastleRules: the roster, the posts, the hour), each coming on from a spot out of view (PartyPresence's rule: nothing appears in view) and walking to his post. With
    /// castle_watch the watch changes at dawn and at evening: the post's man walks off, out of view, and his relief walks on. With castle_night the garrison is about half by night and two sentries carry torches (Night.Torches)
    /// at night and in the evening. The armed men are on the civilians' team (Battle.CiviliansTeam: a real side-None team at peace with every team; Team.Invalid, G3's advice, only when world_civilians_team is off), never the player's team, never the shown battles'. Every part yields to a visit
    /// (SettlementPeople.VisitedId) and a besieged castle shows its siege. Budget: at most 24 men a castle by day, 14 by night, only castles within 450 m, one pass a second, at most 3 spawns a castle a pass.
    /// </summary>
    public class CastleWatch : MissionLogic
    {
        /// <summary>A castle's men are dropped beyond this (the dressed ring is 450 m: the gap is the hysteresis, so a rider at the edge does not see men come and go).</summary>
        public const float DropMetres = 520f;
        public const int SpawnsPerPass = 3;

        public static CastleWatch Instance => Mission.Current?.GetMissionBehavior<CastleWatch>();
        public static bool Enabled => BattleSettings.CastleGarrisonOutside;

        internal sealed class Post
        {
            public Spot Spot;
            public Agent Man;
            public bool Wanted, Arrived, Lit;
            public bool Torch;       // this post carries a torch at this hour (castle_night)
            public float Since;      // when his man was last sent to the post
            public float NextTry;    // the next time a man may be spawned for it
        }

        internal sealed class Leaver { public Agent Man; public float Since; }

        internal sealed class Castle
        {
            public string Id;
            public Settlement S;
            public List<Spot> All;                  // every spot of the castle that is on the navmesh: where a man may come on from or go off to
            public readonly List<Post> Posts = new List<Post>();
            public readonly List<Leaver> Off = new List<Leaver>();
            public int Phase = -1, Roster, Shown;
        }

        private readonly Dictionary<string, Castle> _castles = new Dictionary<string, Castle>();
        private float _timer, _t;
        private bool _wasOn;

        // Tests and reports.
        public int Spawned { get; private set; }
        public int Relieved { get; private set; }
        public int CastlesNow => _castles.Count;
        public int LitNow => _castles.Values.Sum(c => c.Posts.Count(p => p.Lit));
        public int PostsNow => _castles.Values.Sum(c => c.Posts.Count);
        private float _reportAt;
        public int MenNow => _castles.Values.Sum(c => c.Posts.Count(p => p.Man != null && p.Man.IsActive()));
        internal Castle CastleOf(string id) => _castles.TryGetValue(id, out Castle c) ? c : null;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            try
            {
                Update();
            }
            catch (Exception e)
            {
                Log.Info($"alive: castle watch {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _timer = 5f;
            }
        }

        protected override void OnEndMission()
        {
            foreach (Castle c in _castles.Values.ToList()) Teardown(c, true);
            _castles.Clear();
            base.OnEndMission();
        }

        private void Update()
        {
            if (!Enabled)
            {
                if (_wasOn) { foreach (Castle c in _castles.Values.ToList()) Teardown(c, false); _wasOn = false; Log.Info("alive: castle watch off"); }
                return;
            }
            Agent me = Mission.MainAgent;
            var table = AliveSpots.Table(Mission);
            if (me == null || table == null) return;
            if (!_wasOn) { _wasOn = true; Log.Info($"alive: castle watch on (garrison outside{(BattleSettings.CastleWatch ? ", the watch changes" : "")}{(BattleSettings.CastleNight ? ", night counts and torches" : "")})"); }
            Vec2 here = me.Position.AsVec2;
            string visited = SettlementPeople.VisitedId;
            foreach (var kv in table)
            {
                var (centre, reach) = AliveSpots.Of(kv.Key, kv.Value);
                float metres = Math.Max(0f, (centre - here).Length - reach);
                _castles.TryGetValue(kv.Key, out Castle had);
                if (had == null && metres > CastleRules.DressedWithinMetres) continue;
                if (had != null && metres > DropMetres) { Teardown(had, false); continue; }
                Settlement s = had?.S ?? Settlement.Find(kv.Key);
                if (s == null || !s.IsCastle) continue;
                bool isVisited = visited == kv.Key, siege = s.IsUnderSiege;
                if (had != null && (isVisited || siege)) { Teardown(had, false); continue; }
                if (had == null)
                {
                    if (!CastleRules.Dressed(isVisited, siege, metres)) continue;
                    had = Build(kv.Key, s, kv.Value);
                    if (had == null) continue;
                }
                Tick(had);
            }
            if (_t - _reportAt >= 60f && _castles.Count > 0)
            {
                _reportAt = _t;
                Log.Info($"alive: castle watch report: {CastlesNow} castles dressed, {MenNow} men on {PostsNow} posts, {LitNow} torches, spawned {Spawned}, relieved {Relieved}; phase {PhaseNow()}");
            }
        }

        private Castle Build(string id, Settlement s, List<Spot> spots)
        {
            var c = new Castle { Id = id, S = s, All = spots };
            c.All = new List<Spot>(spots.Count);
            int offPosts = 0;
            foreach (Spot sp in spots)
            {
                // (Only spots on the navmesh, at their own height: an off-mesh spawn or walk costs a whole-world search, ALIVE_WORLD 0.4. Checked once, when the castle is dressed.)
                bool on = OnNavmesh(sp.At);
                if (on) c.All.Add(sp);
                if (sp.Name != null && (sp.Name.StartsWith("sp_guard", StringComparison.Ordinal) || sp.Name.StartsWith("sp_prison_guard", StringComparison.Ordinal)))
                {
                    if (on) c.Posts.Add(new Post { Spot = sp });
                    else offPosts++;
                }
            }
            Log.Info($"alive: castle watch: {s.Name} dressed: {c.Posts.Count} posts on the navmesh{(offPosts > 0 ? $", {offPosts} posts off it (not used)" : "")}, {c.All.Count} of {spots.Count} spots on it");
            if (c.Posts.Count == 0) return null;   // (no post, no garrison to show: tried again when the player comes back)
            _castles[id] = c;
            return c;
        }

        private bool OnNavmesh(Vec3 at)
        {
            var face = PathFaceRecord.NullFaceRecord;
            Mission.Scene.GetNavMeshFaceIndex(ref face, new Vec3(at.x, at.y, at.z + 0.5f), true);
            return face.IsValid();
        }

        /// <summary>The phase the rules use: the routine clock's, and with castle_night off the night counts as the evening (every post kept, no torches).</summary>
        private static int PhaseNow()
        {
            int phase = RoutineClock.Known ? (int)RoutineClock.Phase : CastleRules.Afternoon;
            if (phase == CastleRules.Night && !BattleSettings.CastleNight) phase = CastleRules.Evening;
            return phase;
        }

        private void Tick(Castle c)
        {
            int phase = PhaseNow();
            if (phase != c.Phase)
            {
                bool watch = BattleSettings.CastleWatch && c.Phase >= 0 && CastleRules.WatchChanges(c.Phase, phase);
                Retarget(c, phase, watch);
                c.Phase = phase;
            }
            int spawned = 0;
            foreach (Post p in c.Posts)
            {
                if (p.Man != null && !p.Man.IsActive()) { p.Man = null; p.Arrived = false; p.Lit = false; }   // (killed, or removed by something else)
                if (p.Man == null && p.Wanted && spawned < SpawnsPerPass && _t >= p.NextTry && TrySpawn(c, p)) spawned++;
                if (p.Man != null) Place(c, p);
            }
            for (int i = c.Off.Count - 1; i >= 0; i--)
            {
                Leaver l = c.Off[i];
                if (l.Man == null || !l.Man.IsActive()) { c.Off.RemoveAt(i); continue; }
                if (AlivePeople.Hidden(l.Man.Position)) { l.Man.FadeOut(false, true); c.Off.RemoveAt(i); continue; }
                if (_t - l.Since > 30f) { l.Since = _t; Walk(l.Man, ExitFor(c, l.Man.Position)); }
            }
        }

        /// <summary>The hour has turned (or the castle was just dressed): which posts are manned, which carry a torch; with a change of the watch every man on post is relieved (he walks off, a new man comes on).</summary>
        private void Retarget(Castle c, int phase, bool watch)
        {
            c.Roster = RosterOf(c.S);
            c.Shown = CastleRules.GarrisonShown(c.Roster, c.Posts.Count, phase);
            var names = new List<string>(c.Posts.Count);
            foreach (Post p in c.Posts) names.Add(p.Spot.Name);
            List<int> kept = CastleRules.PostsKept(names, c.Shown);
            foreach (Post p in c.Posts) { p.Wanted = false; p.Torch = false; }
            int torches = BattleSettings.CastleNight ? CastleRules.Torches(c.Shown, phase) : 0;
            for (int k = 0; k < kept.Count; k++) { Post p = c.Posts[kept[k]]; p.Wanted = true; p.Torch = k < torches; }
            foreach (Post p in c.Posts)
                if (p.Man != null && (!p.Wanted || watch)) Relieve(c, p);
            Log.Info($"alive: castle watch: {c.S.Name}, {c.Posts.Count} posts, {c.Roster} in the garrison, {c.Shown} on post ({(watch ? "the watch changes, " : "")}phase {phase})");
        }

        private void Relieve(Castle c, Post p)
        {
            Agent man = p.Man;
            p.Man = null;
            p.Arrived = false;
            if (p.Lit) { Night.Torches.Instance?.Douse(man); p.Lit = false; }
            p.NextTry = _t + 4f;   // (his relief comes on a moment after he goes)
            if (man == null || !man.IsActive()) return;
            c.Off.Add(new Leaver { Man = man, Since = _t });
            Walk(man, ExitFor(c, man.Position));
            Relieved++;
        }

        /// <summary>A man for the post: from a spot of the castle out of view (the post itself when that is unseen), who then walks to his post. False when nothing is out of view (tried again in 3 s).</summary>
        private bool TrySpawn(Castle c, Post p)
        {
            Vec3 from = default;
            bool found = AlivePeople.Hidden(p.Spot.At);
            if (found) from = p.Spot.At;
            else
            {
                int n = c.All.Count;
                int start = (int)(_t * 7f) % Math.Max(1, n);
                for (int k = 0; k < Math.Min(8, n) && !found; k++)
                {
                    Spot s = c.All[(start + k * 13) % n];
                    if ((s.At.AsVec2 - p.Spot.At.AsVec2).Length > 90f || !AlivePeople.Hidden(s.At)) continue;
                    from = s.At;
                    found = true;
                }
            }
            if (!found) { p.NextTry = _t + 3f; return false; }
            Agent man = CastleMen.Spawn(Mission, c.S, AlivePeople.Ground(Mission, from), p.Spot.Facing);
            if (man == null) { p.NextTry = _t + 10f; return false; }
            Spawned++;
            AlivePeople.Extras.Add((man, "CastleWatch.TrySpawn"));
            p.Man = man;
            p.Arrived = false;
            p.Since = _t;
            if ((from.AsVec2 - p.Spot.At.AsVec2).Length > 1.5f) Walk(man, p.Spot.At);
            return true;
        }

        /// <summary>A man on his way to his post, or standing on it: arrived within 1.3 m he stands facing the way the spot faces; re-sent every 20 s if he has stopped short; the torch lit or put out by the hour.</summary>
        private void Place(Castle c, Post p)
        {
            Agent man = p.Man;
            if (!p.Arrived)
            {
                if ((man.Position.AsVec2 - p.Spot.At.AsVec2).Length < 1.3f)
                {
                    p.Arrived = true;
                    Vec2 f = p.Spot.Facing.LengthSquared > 0.01f ? p.Spot.Facing.Normalized() : new Vec2(0f, 1f);
                    var wp = new WorldPosition(Mission.Scene, AlivePeople.Ground(Mission, p.Spot.At));
                    man.SetScriptedPositionAndDirection(ref wp, MathF.Atan2(-f.x, f.y), false);
                }
                else if (_t - p.Since > 20f) { p.Since = _t; Walk(man, p.Spot.At); }
            }
            Torches torches = Night.Torches.Instance;
            if (p.Arrived && torches != null)
            {
                if (p.Torch) { if (!p.Lit && torches.Light(man)) p.Lit = true; }
                else if (p.Lit) { torches.Douse(man); p.Lit = false; }
            }
        }

        /// <summary>Where a man going off goes: the spot of the castle farthest from the player that is out of view (else the farthest of all).</summary>
        private Vec3 ExitFor(Castle c, Vec3 from)
        {
            Vec2 me = Mission.MainAgent?.Position.AsVec2 ?? from.AsVec2;
            Spot best = null, bestHidden = null;
            float bd = -1f, bhd = -1f;
            foreach (Spot s in c.All)
            {
                float d = (s.At.AsVec2 - me).LengthSquared;
                if (d > bd) { bd = d; best = s; }
                if (d > bhd && AlivePeople.Hidden(s.At)) { bhd = d; bestHidden = s; }
            }
            return (bestHidden ?? best)?.At ?? from;
        }

        private void Walk(Agent a, Vec3 to)
        {
            var wp = new WorldPosition(Mission.Scene, AlivePeople.Ground(Mission, to));
            a.SetMaximumSpeedLimit(1.2f, false);
            a.SetScriptedPosition(ref wp, false);
        }

        /// <summary>The troops in the castle's garrison party (heroes are not counted).</summary>
        private static int RosterOf(Settlement s)
        {
            int n = 0;
            var men = s.Town?.GarrisonParty?.MemberRoster?.GetTroopRoster();
            if (men == null) return 0;
            foreach (var e in men) if (e.Character != null && !e.Character.IsHero) n += Math.Max(0, e.Number);
            return n;
        }

        private void Teardown(Castle c, bool ending)
        {
            foreach (Post p in c.Posts)
            {
                if (p.Lit) { try { Night.Torches.Instance?.Douse(p.Man); } catch (Exception) { } p.Lit = false; }
                Drop(p.Man);
                p.Man = null;
            }
            foreach (Leaver l in c.Off) Drop(l.Man);
            c.Off.Clear();
            _castles.Remove(c.Id);
        }

        private static void Drop(Agent a)
        {
            if (a == null || !a.IsActive()) return;
            try { a.FadeOut(true, true); } catch (Exception) { }
        }
    }

    /// <summary>A castle's man at arms (R-121 week 5, P6a): one of the garrison party's troops by level, in his battle gear with no shield or missile weapons and a spear in hand, the owner clan's banner, the "_settlement" body and
    /// the "_guard" stance, on the civilians' team (world_civilians_team, shipping 1: a real team of side None at peace with every team, so no IsEnemyOf throws and no fight takes the man for a target) and Team.Invalid only when that switch is off, with a plain SimpleAgentOrigin (never PartyGroupAgentOrigin outside a battle: HOTFIX row 46). The same build as the barred-door guards of Interiors/InteriorAccess, kept apart so that
    /// file's proven path stays untouched.</summary>
    internal static class CastleMen
    {
        public static Agent Spawn(Mission m, Settlement castle, Vec3 at, Vec2 dir)
        {
            try
            {
                CultureObject c = castle.Culture;
                CharacterObject troop = null;
                var men = castle.Town?.GarrisonParty?.MemberRoster?.GetTroopRoster()?.Where(e => e.Character != null && !e.Character.IsHero && e.Number > 0).ToList();
                if (men != null && men.Count > 0)
                {
                    float total = men.Sum(e => (float)Math.Max(1, e.Character.Level)), pick = MBRandom.RandomFloat * total;
                    foreach (var e in men) { pick -= Math.Max(1, e.Character.Level); if (pick <= 0f) { troop = e.Character; break; } }
                    troop = troop ?? men[men.Count - 1].Character;
                }
                troop = troop ?? c?.Guard ?? c?.PrisonGuard;
                if (troop == null) return null;
                Equipment eq = Equipment.GetRandomEquipmentElements(troop, false, Equipment.EquipmentType.Battle);
                bool polearm = false;
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
                {
                    ItemObject item = eq[i].Item;
                    if (item == null) continue;
                    switch (item.ItemType)
                    {
                        case ItemObject.ItemTypeEnum.Shield:
                        case ItemObject.ItemTypeEnum.Bow:
                        case ItemObject.ItemTypeEnum.Arrows:
                        case ItemObject.ItemTypeEnum.Crossbow:
                        case ItemObject.ItemTypeEnum.Bolts:
                        case ItemObject.ItemTypeEnum.Thrown:
                            eq[i] = EquipmentElement.Invalid;
                            break;
                        case ItemObject.ItemTypeEnum.Polearm:
                            polearm = true;
                            break;
                    }
                }
                if (!polearm)
                {
                    ItemObject spear = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<ItemObject>(c?.StringId == "battania" ? "northern_spear_2_t3" : "western_spear_3_t3");
                    if (spear != null)
                    {
                        EquipmentIndex free = EquipmentIndex.None;
                        for (EquipmentIndex i = EquipmentIndex.Weapon1; i < EquipmentIndex.NumAllWeaponSlots && free == EquipmentIndex.None; i++)
                            if (eq[i].Item == null) free = i;
                        if (free != EquipmentIndex.None) eq[free] = eq[EquipmentIndex.WeaponItemBeginSlot];
                        eq[EquipmentIndex.WeaponItemBeginSlot] = new EquipmentElement(spear);
                    }
                }
                eq[EquipmentIndex.Horse] = EquipmentElement.Invalid;
                eq[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
                Monster monster = TaleWorlds.Core.FaceGen.GetMonsterWithSuffix(troop.Race, "_settlement");
                Banner banner = castle.OwnerClan?.Banner;
                Vec2 d = dir.LengthSquared > 0.01f ? dir.Normalized() : new Vec2(0f, 1f);
                AgentBuildData data = new AgentBuildData(troop).TroopOrigin(new SimpleAgentOrigin(troop, -1, banner)).Equipment(eq).Monster(monster).Banner(banner)
                    .Team(global::CalradiaWorldEngine.Gameplay.Battle.CiviliansTeam.Or(Team.Invalid)).InitialPosition(in at).InitialDirection(in d).NoHorses(true).Controller(AgentControllerType.AI);
                Agent a = m.SpawnAgent(data);
                if (a == null) return null;
                string stance = ActionSetCode.GenerateActionSetNameWithSuffix(monster, troop.IsFemale, "_guard");
                AnimationSystemData anim = monster.FillAnimationSystemData(MBGlobals.GetActionSet(stance), troop.GetStepSize(), false);
                a.SetActionSet(ref anim);
                a.SetMaximumSpeedLimit(1.2f, false);
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"alive: a man for {castle?.Name}'s post failed: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }
    }
}
