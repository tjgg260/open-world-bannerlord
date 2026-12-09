using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using CampaignSettlement = TaleWorlds.CampaignSystem.Settlements.Settlement;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// R-146 Phase 1, the alarm (switches siege_alarm, siege_alarm_hands, siege_alarm_walls; rules: SiegeAlarmRules). Once a
    /// second, for each town or castle streamed in: who of the realm's enemies its walls see (or its own parties report), weighed
    /// against its garrison. On an alarm the bell rings, the field hands run for the gate (WorkLife asks <see cref="HandsIn"/>
    /// and <see cref="Refuge"/>), the gates swing shut behind them (doors only: no navmesh face switch, the curfew's way), and
    /// garrison men stand on the wall walks near the player. Two game hours with no threat and it all goes back. AI sieges and
    /// the player's own approach come through the same rule: a hostile host in sight.
    /// A campaign siege is the siege's (CampaignSiegeSync / SiegeTransition); the curfew leaves alone gates the alarm holds.
    /// Not yet: the owner's own people let in through a shut gate; the watch on walls of a settlement with no siege layer.
    /// </summary>
    public class SiegeAlarm : MissionLogic
    {
        public static SiegeAlarm Instance => Mission.Current?.GetMissionBehavior<SiegeAlarm>();

        private const float TickEvery = 1f, WallsNear = 900f, PopSafe = 300f, HandsFresh = 5f, VillageReach = 3000f;
        // A man for a post in view comes on from a spot of the town out of view within this, and walks up (vc16 20261202_164253:
        // Sargot's posts all stand within 200 m of its gate, in view of a player there, and none was ever posted).
        private const float ComeFromMetres = 180f, Arrive = 1.5f, ResendAfter = 20f;
        private const int MaxWalled = 2, SpawnsPerTick = 2, SpotTries = 12;

        /// <summary>A man of the wall watch: his post, and whether he has reached it.</summary>
        private sealed class Man
        {
            public Agent A;
            public int Post;
            public bool Arrived;
            public float Since;
        }

        private sealed class Live
        {
            public string Id;
            public CampaignSettlement Settlement;
            public readonly SiegeAlarmRules.Track Track = new SiegeAlarmRules.Track();
            public bool? HasGates;
            public Vec3 Refuge = Vec3.Invalid;
            public Task<List<(Vec3 At, Vec2 Facing)>> PostsTask;
            public List<(Vec3 At, Vec2 Facing)> Posts;
            public readonly List<Man> Sentries = new List<Man>();
            public float HandsAt = -1e9f;
            public SiegeAlarmRules.Level Level;
            public string Why = "";
        }

        private readonly Dictionary<string, Live> _live = new Dictionary<string, Live>();
        private readonly List<string> _gone = new List<string>();
        private float _t, _timer;
        private Team _team;
        private bool _failed;

        // The parties' world positions, once a tick (reused).
        private Vec2[] _at = new Vec2[256];
        private MobileParty[] _party = new MobileParty[256];
        private int _count;

        /// <summary>Counters (tests, logs).</summary>
        public int Bells { get; private set; }
        public int Shuts { get; private set; }
        public int Opens { get; private set; }
        public int SentriesPosted { get; private set; }
        /// <summary>Men who came on out of view and walked up to a post in view; men put on their post once both were unseen.</summary>
        public int SentriesWalked { get; private set; }
        public int SentriesPlaced { get; private set; }
        public int Alarms { get; private set; }
        public int StandDowns { get; private set; }
        public string Last { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public static bool On => BattleSettings.SiegeAlarm;

        /// <summary>The settlement's alarm state, or Calm.</summary>
        public SiegeAlarmRules.State StateOf(string id) => _live.TryGetValue(id, out Live l) ? l.Track.State : SiegeAlarmRules.State.Calm;
        public int SentriesOf(string id) => _live.TryGetValue(id, out Live l) ? l.Sentries.Count : 0;
        /// <summary>The watch standing on their posts (not on their way).</summary>
        public int OnPostsOf(string id)
        {
            if (!_live.TryGetValue(id, out Live l)) return 0;
            int n = 0;
            foreach (Man m in l.Sentries) if (m.Arrived && m.A.IsActive()) n++;
            return n;
        }
        /// <summary>The settlement's wall-walk posts (-1 while still being read).</summary>
        public int PostsOf(string id) => _live.TryGetValue(id, out Live l) && l.Posts != null ? l.Posts.Count : -1;
        public bool GatesHeld(string id) => _live.TryGetValue(id, out Live l) && l.Track.GatesShut;
        /// <summary>Test setup only (play:siegealarm): forget a settlement's alarm, opening the gates it holds and taking its
        /// men off the walls, so the word starts from a calm town. The next tick sees it afresh.</summary>
        public void ForgetForTest(string id, NativeSettlementLoader loader)
        {
            if (!_live.TryGetValue(id, out Live l)) return;
            foreach (Man m in l.Sentries) if (m.A.IsActive()) m.A.FadeOut(true, false);
            if (l.Track.GatesShut) loader?.SetGates(id, true, false);
            _live.Remove(id);
            Log.Info($"siege alarm: {l.Settlement.Name} forgotten (test setup)");
        }
        public string WhyOf(string id) => _live.TryGetValue(id, out Live l) ? l.Why : "";

        /// <summary>CurfewGates: gates the alarm holds (shut, or to be shut) are the alarm's.</summary>
        public static bool Holds(string id)
        {
            if (!On) return false;
            SiegeAlarm a = Instance;
            return a != null && a._live.TryGetValue(id, out Live l) && (l.Track.GatesShut || l.Track.State == SiegeAlarmRules.State.Alarm);
        }

        /// <summary>WorkLife: the alarmed fortification whose hands these are (the settlement itself, or a village's bound town
        /// or castle), or null.</summary>
        public static CampaignSettlement HandsIn(CampaignSettlement s)
        {
            if (!On || !BattleSettings.SiegeAlarmHands || s == null) return null;
            SiegeAlarm a = Instance;
            if (a == null) return null;
            CampaignSettlement f = s.IsFortification ? s : s.Village?.Bound;
            if (f == null || !a._live.TryGetValue(f.StringId, out Live l) || l.Track.State != SiegeAlarmRules.State.Alarm) return null;
            // (A village's hands run to its town only from within VillageReach of it; further off they go home.)
            if (f != s && (s.Position.ToVec2() - f.Position.ToVec2()).Length * LivingWorld.Scale > VillageReach) return null;
            return f;
        }

        /// <summary>WorkLife: where a hand of this fortification runs: just inside its nearest gate (Vec3.Invalid if none);
        /// and it tells the alarm a hand is still out.</summary>
        public static Vec3 Refuge(CampaignSettlement f)
        {
            SiegeAlarm a = Instance;
            if (a == null || f == null || !a._live.TryGetValue(f.StringId, out Live l)) return Vec3.Invalid;
            l.HandsAt = a._t;
            return l.Refuge;
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!On || Campaign.Current == null || (_timer -= dt) > 0f) return;
            _timer = TickEvery;
            long perf = Perf.Start();
            try { Tick(); }
            catch (Exception e)
            {
                if (!_failed) Log.Info($"siege alarm: tick failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _failed = true;
            }
            finally { Perf.Add(GetType().Name, perf); }
        }

        private void Tick()
        {
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null) return;
            Agent me = Mission.MainAgent;
            Vec2 player = me != null && me.IsActive() ? me.Position.AsVec2 : Vec2.Invalid;
            Positions(player);
            bool night = CalradiaWorldEngine.Gameplay.Routines.CurfewGates.Night;
            double hours = CampaignTime.Now.ToHours;
            bool swung = false;
            int walled = 0;
            foreach (Live l in _live.Values) l.Level = (SiegeAlarmRules.Level)(-1);   // (not live this tick, unless seen below)
            foreach ((string id, string kind, Vec2 centre, bool assembled) in loader.LiveSettlements)
            {
                if (!assembled) continue;
                if (!_live.TryGetValue(id, out Live l))
                {
                    CampaignSettlement cs = CampaignSettlement.Find(id);
                    if (cs == null || !cs.IsFortification) continue;
                    l = new Live { Id = id, Settlement = cs };
                    _live[id] = l;
                }
                CampaignSettlement s = l.Settlement;
                if (l.HasGates == null)
                {
                    List<Vec3> gates = loader.GatePositions(id);
                    l.HasGates = gates.Count > 0;
                    l.Refuge = RefugeOf(gates, centre);
                }
                l.Level = Seen(s, centre, night, l.Track.State != SiegeAlarmRules.State.Calm, out l.Why);
                bool besieged = s.IsUnderSiege || loader.InSiegeState(id);
                bool handsOut = _t - l.HandsAt < HandsFresh;
                float gatesAt = l.Track.GatesAt;
                bool shutBefore = l.Track.GatesShut;
                SiegeAlarmRules.State was = l.Track.State;
                SiegeAlarmRules.Wants w = SiegeAlarmRules.Step(l.Track, l.Level, hours, _t, night, besieged, handsOut, l.HasGates == true);
                if (w.Changed) Changed(l, was);
                if (w.Bell) Bell(centre);
                if (w.ShutGates || w.OpenGates)
                {
                    if (swung)
                    {
                        // One settlement's doors a tick (CurfewGates: every town's at once cost 308-340 ms): next tick.
                        l.Track.GatesShut = shutBefore;
                        l.Track.GatesAt = gatesAt;
                    }
                    else
                    {
                        swung = true;
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        loader.SetGates(id, w.OpenGates, false);
                        if (w.OpenGates) Opens++; else Shuts++;
                        Log.Info($"siege alarm: {s.Name} gates {(w.OpenGates ? "open" : "shut")} ({sw.Elapsed.TotalMilliseconds:F0} ms, doors only)");
                    }
                }
                bool near = player.IsValid && (centre - player).Length < WallsNear;
                bool wantWalls = w.Walls && BattleSettings.SiegeAlarmWalls && near && walled < MaxWalled;
                if (wantWalls) walled++;
                Walls(l, centre, wantWalls, player);
            }
            // Settlements streamed out: their sentries go, their state is forgotten (a gate shut by the alarm and streamed out
            // is rebuilt open by the loader).
            _gone.Clear();
            foreach (Live l in _live.Values) if ((int)l.Level < 0) _gone.Add(l.Id);
            foreach (string id in _gone)
            {
                Live l = _live[id];
                foreach (Man m in l.Sentries) if (m.A.IsActive()) m.A.FadeOut(true, false);
                _live.Remove(id);
            }
        }

        // ---- who the walls see

        private void Positions(Vec2 player)
        {
            MBReadOnlyList<MobileParty> all = MobileParty.All;
            if (_at.Length < all.Count) { _at = new Vec2[all.Count + 64]; _party = new MobileParty[all.Count + 64]; }
            _count = 0;
            for (int i = 0; i < all.Count; i++)
            {
                MobileParty p = all[i];
                if (p == null || !p.IsActive || p.CurrentSettlement != null || p.IsCaravan || p.IsVillager || p.IsMilitia || p.IsGarrison) continue;
                if (p.MemberRoster.TotalHealthyCount < SiegeAlarmRules.WatchMen && p != MobileParty.MainParty) continue;
                _party[_count] = p;
                _at[_count] = p == MobileParty.MainParty && player.IsValid ? player : LivingWorld.MapToScene(p.Position.ToVec2());
                _count++;
            }
        }

        private SiegeAlarmRules.Level Seen(CampaignSettlement s, Vec2 centre, bool night, bool alarmed, out string why)
        {
            why = "";
            IFaction mine = s.MapFaction;
            if (mine == null) return SiegeAlarmRules.Level.None;
            float sight = SiegeAlarmRules.Sight(night, 0f);
            float garrison = s.Town?.GarrisonParty?.Party?.EstimatedStrength ?? 0f;
            SiegeAlarmRules.Level worst = SiegeAlarmRules.Level.None;
            int worstMen = 0;
            for (int i = 0; i < _count; i++)
            {
                MobileParty p = _party[i];
                if (p.MapFaction == null || !FactionManager.IsAtWarAgainstFaction(p.MapFaction, mine)) continue;
                float d = (_at[i] - centre).Length;
                if (d > SiegeAlarmRules.ScoutReach + sight * SiegeAlarmRules.HoldFactor) continue;
                bool seen = SiegeAlarmRules.Sees(d, sight, alarmed);
                string how = "seen from the walls";
                if (!seen && SiegeNews.On)
                {
                    // siege_alarm_news: only word that has reached the town -- a rider or refugees, at their pace (SiegeNews).
                    seen = SiegeNews.Knows(s, p, d, out string source);
                    if (seen) how = $"word from {source}";
                }
                else if (!seen)
                {
                    for (int k = 0; k < _count && !seen; k++)
                    {
                        MobileParty f = _party[k];
                        if (f.MapFaction != mine || !f.IsLordParty) continue;
                        seen = SiegeAlarmRules.Reported((_at[k] - centre).Length, (_at[k] - _at[i]).Length, night);
                        if (seen) how = $"reported by {f.Name}";
                    }
                }
                if (!seen) continue;
                int men = Men(p, out float strength);
                SiegeAlarmRules.Level lvl = SiegeAlarmRules.Weigh(men, strength, garrison, p.IsBandit, p.IsCurrentlyAtSea);
                if (!SiegeAlarmRules.Outranks(lvl, men, worst, worstMen)) continue;   // (the worst threat; of equal ones the biggest host)
                worst = lvl;
                worstMen = men;
                why = $"{p.Name}, {men} men, {d:F0} m, {how} (garrison strength {garrison:F0})";
            }
            return worst;
        }

        /// <summary>A party's men and strength: an army's leader counts the whole army.</summary>
        private static int Men(MobileParty p, out float strength)
        {
            int men = p.MemberRoster.TotalHealthyCount;
            strength = p.Party.EstimatedStrength;
            if (p.Army != null && p.Army.LeaderParty == p)
            {
                foreach (MobileParty m in p.Army.Parties)
                {
                    if (m == p || m == null) continue;
                    men += m.MemberRoster.TotalHealthyCount;
                    strength += m.Party.EstimatedStrength;
                }
            }
            return men;
        }

        // ---- what the town does

        private void Changed(Live l, SiegeAlarmRules.State was)
        {
            SiegeAlarmRules.State now = l.Track.State;
            if (now == SiegeAlarmRules.State.Alarm) Alarms++;
            if (SiegeAlarmRules.StoodDown(was, now)) StandDowns++;
            Last = $"{l.Settlement.Name}: {was} -> {now}{(l.Why.Length > 0 ? " (" + l.Why + ")" : "")}";
            Log.Info("siege alarm: " + Last);
            // siege_alarm_news: what the walls saw is news too (the Knowledge layer: the town and those in sight of it hold it).
            Knowledge.KnowledgeBehavior kb = Knowledge.KnowledgeBehavior.Instance;
            if (now == SiegeAlarmRules.State.Alarm && SiegeNews.On && kb != null && Knowledge.KnowledgeBehavior.Active && l.Why.Contains("seen from the walls"))
            {
                kb.Add(new Knowledge.Fact
                {
                    Kind = Knowledge.FactKind.Sighting, Importance = Knowledge.Importance.Local, Truth = Knowledge.Truth.True,
                    Settlement = l.Id, X = l.Settlement.Position.ToVec2().x, Y = l.Settlement.Position.ToVec2().y,
                    Text = $"A host seen from the walls of {l.Settlement.Name}: {l.Why.Split(',')[0]}",
                });
            }
        }

        private void Bell(Vec2 centre)
        {
            Bells++;
            Log.Info($"siege alarm: bell stroke {Bells} at ({centre.x:F0}, {centre.y:F0})");
            Vec3 at = new Vec3(centre.x, centre.y, Mission.Scene.GetGroundHeightAtPosition(new Vec3(centre.x, centre.y, 500f)) + 20f);
            Mission.MakeSound(SoundEvent.GetEventIdFromString("event:/mission/ambient/detail/distant_bells"), at, false, true, -1, -1);
        }

        private static Vec3 RefugeOf(List<Vec3> gates, Vec2 centre)
        {
            if (gates.Count == 0) return Vec3.Invalid;
            // The innermost gate (an outer and an inner gate share a gatehouse), and 15 m on towards the centre.
            Vec3 inner = gates[0];
            for (int i = 1; i < gates.Count; i++) if ((gates[i].AsVec2 - centre).LengthSquared < (inner.AsVec2 - centre).LengthSquared) inner = gates[i];
            Vec2 inward = centre - inner.AsVec2;
            if (inward.LengthSquared < 1f) return inner;
            Vec2 p = inner.AsVec2 + inward.Normalized() * 15f;
            return new Vec3(p.x, p.y, inner.z);
        }

        // ---- men on the walls

        private void Walls(Live l, Vec2 centre, bool want, Vec2 player)
        {
            if (!want)
            {
                // Off the walls: each goes once unseen (or far).
                for (int i = l.Sentries.Count - 1; i >= 0; i--)
                {
                    Agent a = l.Sentries[i].A;
                    if (!a.IsActive()) { l.Sentries.RemoveAt(i); continue; }
                    if (Unseen(a.Position, player))
                    {
                        PopIn.PopLog.FadeOut("wall watch", a, false, false);
                        l.Sentries.RemoveAt(i);
                    }
                }
                return;
            }
            if (l.Posts == null)
            {
                if (l.PostsTask == null)
                {
                    string dir = SiegeLayer.LayerDir(Mission.SceneName);
                    string file = dir == null ? null : System.IO.Path.Combine(dir, l.Id + ".tsv");
                    l.PostsTask = Task.Run(() => ReadPosts(file, centre));   // (the file off the main thread)
                    return;
                }
                if (!l.PostsTask.IsCompleted) return;
                l.Posts = l.PostsTask.Status == TaskStatus.RanToCompletion ? l.PostsTask.Result : new List<(Vec3, Vec2)>();
                if (l.Posts.Count == 0) Log.Info($"siege alarm: {l.Settlement.Name} has no wall-walk posts in its siege layer: no men on its walls");
            }
            // The men on their way: on the post, put on it once he and it are both out of view, or sent again if he stopped short.
            for (int i = l.Sentries.Count - 1; i >= 0; i--)
            {
                Man m = l.Sentries[i];
                if (!m.A.IsActive()) { l.Sentries.RemoveAt(i); continue; }
                if (m.Arrived) continue;
                (Vec3 to, Vec2 face) = l.Posts[m.Post];
                if ((m.A.Position.AsVec2 - to.AsVec2).Length < Arrive) { Stand(m.A, to, face); m.Arrived = true; }
                else if (Unseen(to, player) && Unseen(m.A.Position, player))
                {
                    m.A.TeleportToPosition(to);
                    Stand(m.A, to, face);
                    m.Arrived = true;
                    SentriesPlaced++;
                }
                else if (_t - m.Since > ResendAfter) { m.Since = _t; WalkTo(m.A, to); }
            }
            TroopRoster garrison = l.Settlement.Town?.GarrisonParty?.MemberRoster;
            int healthy = garrison?.TotalHealthyCount ?? 0;
            int n = Math.Min(l.Posts.Count, Math.Max(4, Math.Min(14, healthy / 25)));
            if (healthy == 0 || l.Sentries.Count >= n) return;
            int spawned = 0, walking = 0;
            for (int k = 0; k < n && spawned < SpawnsPerTick && l.Sentries.Count < n; k++)
            {
                if (Taken(l, k)) continue;
                (Vec3 at, Vec2 facing) = l.Posts[k];
                // Nobody appears in view (PartyPresence's rule): a post in view gets a man from a spot of the town out of
                // view, who walks up to it.
                bool there = Unseen(at, player);
                Vec3 from = there ? at : ComeFrom(l, at, player);
                if (!from.IsValid) continue;
                CharacterObject troop = Troop(garrison, k);
                if (troop == null) break;
                Agent a = Sentry(troop, there ? at : CalradiaWorldEngine.Gameplay.Alive.AlivePeople.Ground(Mission, from), facing);
                if (a == null) continue;
                var man = new Man { A = a, Post = k, Arrived = there, Since = _t };
                if (there) Stand(a, at, facing);
                else { WalkTo(a, at); SentriesWalked++; walking++; }
                l.Sentries.Add(man);
                SentriesPosted++;
                spawned++;
            }
            if (spawned > 0)
                Log.Info($"siege alarm: {l.Settlement.Name}: {spawned} more to the walls ({walking} walking up from out of view), " +
                         $"{l.Sentries.Count} of {n} on {l.Posts.Count} posts");
        }

        private static bool Taken(Live l, int post)
        {
            foreach (Man m in l.Sentries) if (m.Post == post) return true;
            return false;
        }

        /// <summary>Out of the player's view, or far enough that nothing seen comes or goes (PartyPresence's rule).</summary>
        private static bool Unseen(Vec3 p, Vec2 player) =>
            !player.IsValid || (p.AsVec2 - player).Length > PopSafe || CalradiaWorldEngine.Gameplay.Alive.AlivePeople.Hidden(p);

        /// <summary>A spot of the settlement's native scene (the spot table) out of view, on the navmesh, within
        /// ComeFromMetres of the post; Vec3.Invalid if none of a few tries is (tried again next tick).</summary>
        private Vec3 ComeFrom(Live l, Vec3 post, Vec2 player)
        {
            var table = CalradiaWorldEngine.Gameplay.Alive.AliveSpots.Table(Mission);
            if (table == null || !table.TryGetValue(l.Id, out var spots) || spots.Count == 0) return Vec3.Invalid;
            int count = spots.Count, start = (int)(_t * 7f) % count;
            for (int k = 0; k < Math.Min(SpotTries, count); k++)
            {
                Vec3 at = spots[(start + k * 13) % count].At;
                if ((at.AsVec2 - post.AsVec2).Length > ComeFromMetres || !Unseen(at, player)) continue;
                var face = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref face, new Vec3(at.x, at.y, at.z + 0.5f), true);
                if (face.IsValid()) return at;
            }
            return Vec3.Invalid;
        }

        private void WalkTo(Agent a, Vec3 to)
        {
            var wp = new TaleWorlds.Engine.WorldPosition(Mission.Scene, to);
            a.SetScriptedPosition(ref wp, false);
        }

        private void Stand(Agent a, Vec3 at, Vec2 facing)
        {
            Vec2 f = facing.LengthSquared > 0.01f ? facing.Normalized() : new Vec2(0f, 1f);
            var wp = new TaleWorlds.Engine.WorldPosition(Mission.Scene, at);
            a.SetScriptedPositionAndDirection(ref wp, (float)Math.Atan2(-f.x, f.y), false);
        }

        /// <summary>Wall-walk posts from the siege layer's authored climbs: each climb's top pair (on the walk), one post per
        /// 6 m, facing out from the centre. Game-free (runs off the main thread).</summary>
        internal static List<(Vec3 At, Vec2 Facing)> ReadPosts(string file, Vec2 centre)
        {
            var posts = new List<(Vec3, Vec2)>();
            if (file == null || !File.Exists(file)) return posts;
            var inv = CultureInfo.InvariantCulture;
            foreach (string line in File.ReadAllLines(file))
            {
                if (!line.StartsWith("climb\t", StringComparison.Ordinal)) continue;
                string[] f = line.Split('\t');
                if (f.Length < 14) continue;
                float F(int i) => float.Parse(f[i], inv);
                var top = new Vec3((F(8) + F(11)) * 0.5f, (F(9) + F(12)) * 0.5f, (F(10) + F(13)) * 0.5f);
                bool near = false;
                foreach ((Vec3 p, Vec2 _) in posts) if ((p - top).LengthSquared < 36f) { near = true; break; }
                if (near) continue;
                Vec2 o = top.AsVec2 - centre;
                posts.Add((top, o.LengthSquared > 1f ? o.Normalized() : new Vec2(0f, 1f)));
            }
            // Spread round the walls: every other post first, so a few men cover the whole ring.
            var spread = new List<(Vec3, Vec2)>(posts.Count);
            for (int i = 0; i < posts.Count; i += 2) spread.Add(posts[i]);
            for (int i = 1; i < posts.Count; i += 2) spread.Add(posts[i]);
            return spread;
        }

        private static CharacterObject Troop(TroopRoster garrison, int k)
        {
            // Every other man an archer (the walls' work); the rest the garrison's troops in turn.
            CharacterObject bow = null;
            int healthy = 0;
            for (int i = 0; i < garrison.Count; i++)
            {
                TroopRosterElement e = garrison.GetElementCopyAtIndex(i);
                if (e.Character == null || e.Character.IsHero || e.Number - e.WoundedNumber <= 0) continue;
                healthy++;
                if (bow == null && e.Character.IsRanged) bow = e.Character;
            }
            if (healthy == 0) return null;
            if (k % 2 == 0 && bow != null) return bow;
            int want = (k / 2) % healthy;
            for (int i = 0; i < garrison.Count; i++)
            {
                TroopRosterElement e = garrison.GetElementCopyAtIndex(i);
                if (e.Character == null || e.Character.IsHero || e.Number - e.WoundedNumber <= 0) continue;
                if (want-- == 0) return e.Character;
            }
            return bow;
        }

        private Agent Sentry(CharacterObject troop, Vec3 at, Vec2 facing)
        {
            try
            {
                var data = new AgentBuildData(troop).Team(WatchTeam()).TroopOrigin(new SimpleAgentOrigin(troop)).InitialPosition(in at)
                    .InitialDirection(in facing).Controller(AgentControllerType.AI).NoHorses(true);
                Agent a = Mission.SpawnAgent(data);
                if (a == null) return null;
                a.SetWatchState(Agent.WatchState.Patrolling);
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"siege alarm: a wall watchman ({troop?.StringId}) not posted: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        /// <summary>The wall watch's team: at war with no one (they watch; the siege's own fights are the siege's).</summary>
        private Team WatchTeam()
        {
            if (_team != null) return _team;
            _team = Mission.Teams.Add(BattleSideEnum.Defender, 0xFF3A4A6Au, 0xFF9AA0B0u, null, false, false, false);
            foreach (Team t in Mission.Teams)
            {
                if (t == _team) continue;
                t.SetIsEnemyOf(_team, false);
                _team.SetIsEnemyOf(t, false);
            }
            return _team;
        }

        protected override void OnEndMission()
        {
            _live.Clear();
            base.OnEndMission();
        }
    }
}
