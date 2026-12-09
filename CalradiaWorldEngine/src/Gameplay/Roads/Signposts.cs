using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Roads
{
    /// <summary>
    /// Signposts (ROADS_DESIGN.md 7.4, R6d; battle_settings.txt <c>roads_signposts</c>): at every road junction of three or
    /// more roads and at every settlement gate, a post a few metres off the road. Look at it for the native prompt
    /// ("Signpost -- [F] Read"); reading it lists each road leaving the junction with where it leads -- the first
    /// settlement along it and the first town or castle, with road kilometres ("NE: Ortysia 2.4 km").
    /// <para>Posts are spawned within 250 m of the player and removed past 350 m (at most 40 live, 2 a second). The post is
    /// a stand-in (ROADS_DESIGN 6: bd_pole_3m with shop_sign boards turned to the branches) carrying
    /// <see cref="CweSignpost"/>, an IFocusable script: the native focus ray (MissionMainAgentInteractionComponent) takes
    /// any focusable script, and InteractionHub hands the use key to <see cref="SignpostHandler"/>.</para>
    /// <para>Also logs Roads and Paths level changes (7.6): the speed bonus reads the live level, so nothing else changes
    /// at runtime yet.</para>
    /// </summary>
    public class Signposts : MissionLogic
    {
        public const string PostPrefab = "bd_pole_3m", BoardPrefab = "shop_sign__a";
        public const string OakPost = "cwe_signpost_post", OakArm = "cwe_signpost_arm";   // signpost_carpentry (R-127 asset 8)
        public const float OakArmTop = 2.5f;
        private const float ShowRadius = 250f, HideRadius = 350f, Offset = 4f;
        private const int MaxLive = 40, PerTick = 2;

        public sealed class Branch
        {
            public Vec2 Direction;
            public string First, FirstName, Fortification, FortificationName;
            public float FirstKm, FortificationKm;
            public int Tier;
        }

        public sealed class Post
        {
            public RoadNetwork.Node Node;
            public Vec2 At;
            public List<Branch> Branches;
            public GameEntity Entity;
        }

        private readonly Dictionary<int, Post> _live = new Dictionary<int, Post>();
        private readonly Dictionary<int, List<Branch>> _branchCache = new Dictionary<int, List<Branch>>();
        private float _timer;
        private bool _prefabsChecked, _prefabsOk, _levelHooked;

        public static Signposts Instance => Mission.Current?.GetMissionBehavior<Signposts>();
        public IReadOnlyDictionary<int, Post> Live => _live;
        public int Spawned { get; private set; }
        public int Reads { get; private set; }
        public string LastRead { get; private set; }

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            InteractionHub.Register(new SignpostHandler());
        }

        public override void AfterStart()
        {
            if (_levelHooked || Campaign.Current == null) return;
            _levelHooked = true;
            CampaignEvents.OnBuildingLevelChangedEvent.AddNonSerializedListener(this, OnBuildingLevelChanged);
        }

        public override void OnRemoveBehavior()
        {
            try { CampaignEvents.OnBuildingLevelChangedEvent.ClearListeners(this); } catch (Exception) { }
            foreach (Post p in _live.Values) Remove(p);
            _live.Clear();
            base.OnRemoveBehavior();
        }

        private void OnBuildingLevelChanged(Town town, TaleWorlds.CampaignSystem.Settlements.Buildings.Building building, int change)
        {
            if (building?.BuildingType != TaleWorlds.CampaignSystem.Settlements.Buildings.DefaultBuildingTypes.SettlementRoadsAndPaths &&
                building?.BuildingType != TaleWorlds.CampaignSystem.Settlements.Buildings.DefaultBuildingTypes.CastleRoadsAndPaths) return;
            RoadNetwork net = RoadNetwork.Current;
            int tracks = net?.Segments.Count(s => s.Keeper == town.Settlement.StringId) ?? 0;
            Log.Info($"roads: {town.Name}'s Roads and Paths now level {building.CurrentLevel} ({(change >= 0 ? "+" : "")}{change}): its {tracks} village tracks " +
                     $"+{Math.Max(0, building.CurrentLevel - 1) * 2} % on top of a track's 6 %");
        }

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.RoadsSignposts) return;
            UseKeyFallback();
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            try
            {
                Agent me = Mission.MainAgent;
                RoadNetwork net = RoadNetwork.Current;
                if (me == null || !me.IsActive() || net == null || Interiors.Interiors.IsInside) return;
                if (!_prefabsChecked)
                {
                    _prefabsChecked = true;
                    _prefabsOk = GameEntity.PrefabExists(PostPrefab);
                    Log.Info($"roads: signposts -- post {PostPrefab} {(_prefabsOk ? "found" : "MISSING")}, board {BoardPrefab} {(GameEntity.PrefabExists(BoardPrefab) ? "found" : "missing")}");
                }
                if (!_prefabsOk) return;
                Vec2 at = me.Position.AsVec2;
                // pop_view_props (D122): a post past HideRadius goes only unseen (or once it is under 4 px anyway).
                Party.PartyPresence presence = BattleSettings.PopViewProps ? Party.PartyPresence.Instance : null;
                float tiny = presence != null ? Logic.PopView.TinyMetres(Logic.PopWaitRules.SignpostMetres, presence.CameraVerticalFov) : 0f;
                foreach (Post p in _live.Values.Where(p => (p.At - at).Length > HideRadius).ToList())
                {
                    if (presence != null && p.Entity != null && (p.At - at).Length <= tiny && !presence.Hidden(p.Entity.GlobalPosition, Logic.PopWaitRules.SignpostMetres)) continue;
                    Remove(p);
                    _live.Remove(p.Node.Id);
                }
                int made = 0;
                foreach (RoadNetwork.Node n in net.NodesNear(at, ShowRadius).OrderBy(n => (n.Pos - at).LengthSquared))
                {
                    if (made >= PerTick || _live.Count >= MaxLive) break;
                    if (_live.ContainsKey(n.Id) || !IsSignpostNode(n)) continue;
                    Post p = Make(net, n);
                    if (p == null) continue;
                    _live[n.Id] = p;
                    made++;
                }
            }
            catch (Exception e)
            {
                Log.Info($"roads: signposts failed: {e.GetType().Name}: {e.Message}");
                _timer = 10f;
            }
        }

        /// <summary>Junctions of three or more roads, and settlement gates (not ports).</summary>
        public static bool IsSignpostNode(RoadNetwork.Node n) =>
            n.Pos.IsValid && n.Segments.Count > 0 && (n.Kind == "junction" && n.Segments.Count >= 3 || n.Settlement != null && SettlementOf(n.Settlement) != null);

        /// <summary>The settlement a gate node names ("town_EW2", or a port's "town_EW2_port"), or null.</summary>
        public static Settlement SettlementOf(string id)
        {
            if (id == null) return null;
            Settlement s = Settlement.Find(id);
            if (s == null && id.EndsWith("_port")) s = Settlement.Find(id.Substring(0, id.Length - 5));
            return s;
        }

        private Post Make(RoadNetwork net, RoadNetwork.Node n)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var p = new Post { Node = n, Branches = BranchesOf(net, n) };
            if (p.Branches.Count == 0) return null;
            // Beside the road: off the first branch's line, to its right; a gate's post 15 m out along its road.
            Vec2 main = p.Branches[0].Direction;
            Vec2 at = n.Pos + (n.Settlement != null ? main * 15f : Vec2.Zero) + main.RightVec() * Offset;
            float z = Mission.Scene.GetTerrainHeight(at, true);
            // pop_view_props (D122): made only where the player cannot see it appear (tried again next second).
            if (BattleSettings.PopViewProps && Party.PartyPresence.Instance != null && !Party.PartyPresence.Instance.Hidden(new Vec3(at.x, at.y, z), Logic.PopWaitRules.SignpostMetres)) return null;
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            p.At = at;
            var frame = MatrixFrame.Identity;
            frame.origin = new Vec3(at.x, at.y, z - 0.2f);
            // signpost_carpentry: our own post and boards (RuntimeAssets, carpentry.py); the native pieces if they do not load.
            CalradiaWorldEngine.Gameplay.World.CustomAssets ca = BattleSettings.SignpostCarpentry ? Mission.GetMissionBehavior<CalradiaWorldEngine.Gameplay.World.CustomAssets>() : null;
            GameEntity post = null;
            if (ca != null)
            {
                var of = MatrixFrame.Identity;
                of.origin = new Vec3(at.x, at.y, z);   // (the oak post is earth-fast: its own 0.9 m is below z = 0)
                post = ca.SpawnAt(OakPost, of);
            }
            bool oak = post != null;
            if (post == null) post = GameEntity.Instantiate(Mission.Scene, PostPrefab, frame);
            if (post == null) return null;
            // The boards: one per branch (up to three), 2.1-2.7 m up, each turned along its road.
            for (int i = 0; i < Math.Min(3, p.Branches.Count); i++)
            {
                Vec2 d = p.Branches[i].Direction;
                var bf = MatrixFrame.Identity;
                bf.rotation.RotateAboutUp(MathF.Atan2(-d.x, d.y));
                bf.origin = new Vec3(at.x + d.x * 0.3f, at.y + d.y * 0.3f, z + 2.7f - i * 0.3f);
                GameEntity board = null;
                if (oak)
                {
                    // (the arm points +y from the post's own axis: tenoned through it, 2.5 m up and 0.3 m apart)
                    bf.origin = new Vec3(at.x, at.y, z + OakArmTop - i * 0.3f);
                    board = ca.SpawnAt(OakArm, bf);
                }
                else board = GameEntity.Instantiate(Mission.Scene, BoardPrefab, bf);
                if (board != null) post.AddChild(board, true);
            }
            post.CreateAndAddScriptComponent(nameof(CweSignpost), true);
            CweSignpost script = post.GetFirstScriptOfType<CweSignpost>();
            if (script != null) script.NodeId = n.Id;
            else Log.Info($"roads: signpost at node {n.Id}: the {nameof(CweSignpost)} script did not attach (read by walking up to it instead)");
            p.Entity = post;
            Spawned++;
            if (PopIn.PopLog.On) PopIn.PopLog.Entity("signpost", true, post, Logic.PopWaitRules.SignpostMetres, 0f);
            // D058 (a 242 ms and a 705 ms Signposts frame on 11-23, not seen since in 148 runs): a slow post names its part.
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            double searchMs = (t1 - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency, makeMs = (t2 - t1) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (searchMs + makeMs > 20.0) Log.Info($"roads: signpost at node {n.Id} took {searchMs + makeMs:F0} ms (branches {searchMs:F0} ms, the post {(oak ? "oak" : "native")} {makeMs:F0} ms)");
            return p;
        }

        private static void Remove(Post p)
        {
            if (PopIn.PopLog.On && p.Entity != null) PopIn.PopLog.Entity("signpost", false, p.Entity, Logic.PopWaitRules.SignpostMetres, 0f);
            try { p.Entity?.Remove(0); } catch (Exception) { }
            p.Entity = null;
        }

        /// <summary>Each road leaving a node, with the first settlement and the first fortification along it (Dijkstra
        /// from the far end of that road, not back through the node), best tier first, at most three.</summary>
        public List<Branch> BranchesOf(RoadNetwork net, RoadNetwork.Node n)
        {
            if (_branchCache.TryGetValue(n.Id, out var cached)) return cached;
            var list = new List<Branch>();
            Settlement here = SettlementOf(n.Settlement);
            foreach (int si in n.Segments.OrderBy(si => net.Segments[si].Tier).ThenByDescending(si => net.Segments[si].Length))
            {
                RoadNetwork.Segment s = net.Segments[si];
                if (s.IsFerry) continue;
                bool fromHere = s.From == n.Id;
                Vec2 a = fromHere ? s.Points[0] : s.Points[s.Points.Length - 1];
                Vec2 b = s.Points[fromHere ? Math.Min(s.Points.Length - 1, 6) : Math.Max(0, s.Points.Length - 7)];
                var br = new Branch { Direction = (b - a).Normalized(), Tier = s.Tier };
                Walk(net, n.Id, fromHere ? s.To : s.From, s.Length, here, br);
                if (br.First == null) continue;
                // (Two roads to the same places: the better one only.)
                if (list.Any(o => o.First == br.First && o.Fortification == br.Fortification)) continue;
                list.Add(br);
                if (list.Count == 3) break;
            }
            _branchCache[n.Id] = list;
            return list;
        }

        private static void Walk(RoadNetwork net, int from, int start, float startLength, Settlement here, Branch br)
        {
            var dist = new Dictionary<int, float> { [start] = startLength };
            var open = new SortedSet<(float D, int N)> { (startLength, start) };
            var done = new HashSet<int> { from };
            while (open.Count > 0 && (br.First == null || br.Fortification == null))
            {
                var top = open.Min;
                open.Remove(top);
                if (!done.Add(top.N)) continue;
                if (top.D > 60000f) break;
                Settlement s = SettlementOf(net.Nodes[top.N].Settlement);
                if (s != null && s != here)
                {
                    if (br.First == null) { br.First = s.StringId; br.FirstName = s.Name.ToString(); br.FirstKm = top.D / 1000f; }
                    if (br.Fortification == null && (s.IsTown || s.IsCastle)) { br.Fortification = s.StringId; br.FortificationName = s.Name.ToString(); br.FortificationKm = top.D / 1000f; }
                }
                foreach (int si in net.Nodes[top.N].Segments)
                {
                    RoadNetwork.Segment seg = net.Segments[si];
                    if (seg.IsFerry) continue;
                    int other = seg.From == top.N ? seg.To : seg.From;
                    if (done.Contains(other)) continue;
                    float d = top.D + seg.Length;
                    if (dist.TryGetValue(other, out float old) && old <= d) continue;
                    if (dist.ContainsKey(other)) open.Remove((old, other));
                    dist[other] = d;
                    open.Add((d, other));
                }
            }
        }

        /// <summary>The sign's lines: "NE: Ortysia 2.4 km (Lycaron castle 6.1 km)".</summary>
        public static List<string> Lines(Post p)
        {
            var lines = new List<string>();
            foreach (Branch b in p.Branches)
            {
                string line = $"{Compass(b.Direction)}: {b.FirstName} {b.FirstKm:F1} km";
                if (b.Fortification != null && b.Fortification != b.First) line += $" ({b.FortificationName} {b.FortificationKm:F1} km)";
                lines.Add(line);
            }
            return lines;
        }

        public bool Read(int nodeId)
        {
            if (!_live.TryGetValue(nodeId, out Post p)) return false;
            if (BattleSettings.Bearings && Weather.Darkness.IsDark && !(Night.Torches.Instance?.PlayerLit == true || Night.Torches.PartyLit))
            {
                InformationManager.DisplayMessage(new InformationMessage("It is too dark to read the signpost. A torch would help."));
                Log.Info($"roads: signpost at node {nodeId} too dark to read");
                return true;
            }
            List<string> lines = Lines(p);
            InformationManager.DisplayMessage(new InformationMessage("The signpost reads:"));
            foreach (string l in lines) InformationManager.DisplayMessage(new InformationMessage("  " + l));
            Reads++;
            // R-8 (map_signpost_fix): a read signpost is a fix on the traveller map (the pencilled leg ends here; dead reckoning starts again).
            if (BattleSettings.MapSignpostFix) WorldMap.TravelFamiliarityBehavior.Instance?.Fix(p.At, "signpost", null);
            LastRead = string.Join("; ", lines);
            Log.Info($"roads: signpost at node {nodeId} ({p.Node.Kind}) read -- {LastRead}");
            return true;
        }

        /// <summary>The live post the player stands within reach of (the use key's fallback when the post has no focus).</summary>
        public Post NearPlayer(float reach)
        {
            Agent me = Mission.MainAgent;
            if (me == null) return null;
            Vec2 at = me.Position.AsVec2;
            return _live.Values.Where(p => (p.At - at).Length <= reach).OrderBy(p => (p.At - at).LengthSquared).FirstOrDefault();
        }

        private static string Compass(Vec2 v)
        {
            string[] names = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            float a = (MathF.Atan2(v.x, v.y) * 180f / MathF.PI + 360f + 22.5f) % 360f;
            return names[(int)(a / 45f) % 8];
        }

        private void UseKeyFallback()
        {
            // The use key with nothing focused, standing at a post (a post whose script did not attach, or a ray that
            // misses the thin pole from the saddle): read the nearest.
            if (_live.Count == 0 || Mission.InputManager == null) return;
            if (InteractionHub.Instance?.Focused != null || !Mission.InputManager.IsGameKeyPressed(13)) return;
            if (Mission.Mode == MissionMode.Battle || Mission.Mode == MissionMode.Conversation) return;
            Post p = NearPlayer(3.5f);
            if (p != null) Read(p.Node.Id);
        }
    }

    /// <summary>The signpost's focus script (a plain IFocusable: the native focus ray takes it, InteractionHub acts on it).</summary>
    public class CweSignpost : ScriptComponentBehavior, IFocusable
    {
        public int NodeId = -1;

        public FocusableObjectType FocusableObjectType => FocusableObjectType.None;
        public bool IsFocusable => NodeId >= 0;
        public void OnFocusGain(Agent userAgent) { }
        public void OnFocusLose(Agent userAgent) { }
        public TextObject GetInfoTextForBeingNotInteractable(Agent userAgent) => TextObject.GetEmpty();
        // (v1.5.6: the agent asking for the text joined the call; a signpost reads the same to anyone)
        public TextObject GetDescriptionText(WeakGameEntity gameEntity, Agent requesterAgent) => new TextObject("{=cwe_signpost}Signpost");
    }

    /// <summary>"Read" on a signpost.</summary>
    public class SignpostHandler : IInteractionHandler
    {
        public string Id => "signpost";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = new TextObject("{=cwe_signpost_read}Read");
            Mission m = Mission.Current;
            return target is CweSignpost s && s.NodeId >= 0 && m != null && m.Mode != MissionMode.Battle && m.Mode != MissionMode.Conversation &&
                   Signposts.Instance != null && Signposts.Instance.Live.ContainsKey(s.NodeId);
        }

        public bool Interact(Agent player, IFocusable target) => target is CweSignpost s && Signposts.Instance != null && Signposts.Instance.Read(s.NodeId);
    }
}
