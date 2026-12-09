using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Camp
{
    /// <summary>
    /// A held host's camp as a host pitched it (battle_settings party_camp; tools/design/ARMY_MOVEMENT.md). Who halts and when is still
    /// <see cref="AiCampsBehavior"/>. What this adds to the old six tents where the party stood:
    /// <list type="bullet">
    /// <item><b>Where.</b> Beside the way, not on it: the first of a few spots round the party where the tent lines mostly find clear ground.
    /// Clear means under 12 degrees, walkable navmesh, not on a road, not in a settlement, and a ray down meets the ground and no building, rock
    /// or wall. A tree only has a body with flora_bodies on, so without it a tent can still stand in one: nothing else lists where trees are.</item>
    /// <item><b>What.</b> Lines of the lord's culture's tents along a street, one tent to 12 men up to party_camp_tents, the lord's at its head; fires down the
    /// street, one to 40 men up to party_camp_fires, with a pot and bedrolls; a picket line for the pack train. Every prop is registered with
    /// ProbeTiles.Place, as the old camp's, so the lighting bakes round it.</item>
    /// <item><b>Who.</b> The party's own men, no new agents: one in 20 (at least 2) stand sentry round the camp, facing out, a torch after dark
    /// (night_torches_ai); the rest walk to the fires and sit.</item>
    /// <item><b>Nothing pops.</b> Props go in a few a frame, each only while its spot is out of the camera's view (PartyPresence.Hidden), and at dawn they go the same
    /// way, or after three minutes. A player who stares at the spot all evening sees the men gather and the tents come when he looks away.</item>
    /// </list>
    /// </summary>
    public partial class AiCamps
    {
        private const float SiteEvery = 1f, StrikeGiveUp = 180f, TentRadius = 3.5f, TentPitch = 9f, RoadClear = 5f, MaxSlope = 12f, RayDown = 15f, FireGap = 14f;
        private const int SitePerFrame = 4;
        private static readonly Vec2[] Corners = { new Vec2(0f, 0f), new Vec2(1f, 1f), new Vec2(-1f, -1f) };

        /// <summary>Where one party's camp stands tonight.</summary>
        public sealed class Site
        {
            public string Id;
            public MobileParty Party;
            public Vec2 Centre, Along, Picket;
            public float Reach;
            public int Tents, Refused, Bedrolls;
            public double ChosenMs;
            public bool Striking;
            public float StrikeSince;
            public readonly List<Vec2> Fires = new List<Vec2>();
            public readonly List<(string Prefab, MatrixFrame Frame)> ToPlace = new List<(string, MatrixFrame)>();
            public readonly List<(GameEntity Entity, Vec3 At)> Placed = new List<(GameEntity, Vec3)>();
            public readonly HashSet<Agent> Posed = new HashSet<Agent>();
            /// <summary>R-143 camp_medic_tent: the surgeon's tent is planned; its wounded to lay, and laid (AiCamps.Wounded.cs).</summary>
            public bool Medic;
            public readonly List<(CharacterObject Who, MatrixFrame Frame)> WoundedToLay = new List<(CharacterObject, MatrixFrame)>();
            public readonly List<(TaleWorlds.MountAndBlade.View.AgentVisuals Visuals, Vec3 At)> Wounded = new List<(TaleWorlds.MountAndBlade.View.AgentVisuals, Vec3)>();
            /// <summary>party_visit_camps: a camp outside a settlement the party is in, or an army's muster (AiCamps.Visits); a rest by the
            /// road (no tents, no fires) until the stay runs long.</summary>
            public bool Visit, Rest;
            /// <summary>An army's camp: each party's first place among all the army's men shown, in the order leader first.</summary>
            public readonly Dictionary<MobileParty, int> Offsets = new Dictionary<MobileParty, int>();
            public readonly List<MobileParty> Order = new List<MobileParty>();
            public int Total;

            public static int SentriesOf(int count) => Math.Max(2, count / 20);

            /// <summary>A man's place by his party: an army's camp numbers all its men together (PartyPresence.SlotOf).</summary>
            public Vec2 SlotFor(MobileParty p, int i, int count) => p != null && Total > 0 && Offsets.TryGetValue(p, out int o) ? Slot(o + i, Total) : Slot(i, count);

            /// <summary>A man's place: sentries first, round the camp; the rest about the fires.</summary>
            public Vec2 Slot(int i, int count)
            {
                int sentries = SentriesOf(count);
                if (i < sentries)
                {
                    float a = i * MathF.TwoPI / sentries;
                    return Centre + new Vec2(MathF.Cos(a), MathF.Sin(a)) * Reach;
                }
                if (Fires.Count == 0) return Centre;
                Vec2 f = Fires[i % Fires.Count];
                float ang = i * 1.3f, r = 2.2f + 0.9f * ((i / Fires.Count) / 8);
                return f + new Vec2(MathF.Cos(ang), MathF.Sin(ang)) * r;
            }

            /// <summary>He has reached his place: the camp has him sitting or on watch, and the march leaves him be.</summary>
            public bool Settled(Agent a) => Posed.Contains(a);

            public Vec2 PicketPoint(int slot) => Picket + Along.RightVec() * ((slot - 5) * 2.6f);
        }

        private readonly Dictionary<string, Site> _sites = new Dictionary<string, Site>();
        private float _now;

        // ---- tests and logs
        public static int SitesPitched { get; private set; }
        public static int SitesStruck { get; private set; }
        internal Site SiteRaw(MobileParty p) => p != null && _sites.TryGetValue(p.StringId, out Site s) ? s : null;

        /// <summary>The camp a party's men have their places in (none while it is being struck).</summary>
        public Site SiteOf(MobileParty p) => p != null && _sites.TryGetValue(p.StringId, out Site s) && !s.Striking ? s : null;

        private void UpdateSites()
        {
            Agent me = Mission.MainAgent;
            Party.PartyPresence presence = Party.PartyPresence.Instance;
            bool nights = BattleSettings.PartyCamp && BattleSettings.CampAi;   // (party_visit_camps alone: visits and musters only, the old camp has the nights)
            if (BattleSettings.PartyCamp && _camps.Count > 0)
            {
                foreach (Camp c in _camps.Values) Pack(c);
                _camps.Clear();
            }
            if (me == null || presence == null || (!nights && !VisitsOn)) { PackSites(); return; }
            Vec2 here = me.Position.AsVec2;
            var held = nights ? new HashSet<string>(AiCampsBehavior.HeldIds) : new HashSet<string>();
            bool unseen = BattleSettings.PopViewProps;
            float packAt = unseen ? Logic.PopWaitRules.PackMetres(presence.CameraVerticalFov) : KeepMetres;
            foreach (string id in _sites.Keys.ToList())
            {
                Site s = _sites[id];
                // pop_view_props (D122): past KeepMetres a camp is struck a prop at a time, each unseen; packed at once only where
                // a tent is under 4 px. Off: packed at once at 520 m, in view or not.
                Logic.PopWaitRules.CampFar far = Logic.PopWaitRules.Far((s.Centre - here).Length, KeepMetres, packAt);
                if (far == Logic.PopWaitRules.CampFar.PackNow || (!unseen && far != Logic.PopWaitRules.CampFar.Keep))
                {
                    PackSite(s);
                    _sites.Remove(id);
                    continue;
                }
                if (far == Logic.PopWaitRules.CampFar.StrikeUnseen && !s.Striking) BeginStrike(s);
                bool wanted = s.Visit ? VisitWanted(s) : held.Contains(id);
                if (!s.Striking && !wanted) BeginStrike(s);
                if (s.Striking)
                {
                    if (StrikeSome(s, presence)) { _sites.Remove(id); SitesStruck++; Log.Info($"ai camps: {s.Party?.Name}'s camp is struck"); }
                    continue;
                }
                if (s.Visit && (s = KeepVisit(s, presence)) == null) continue;
                LiveSite(s, presence);
            }
            if (VisitsOn) UpdateVisits(presence, here);
            foreach (string id in held)
            {
                if (_sites.ContainsKey(id)) continue;
                MobileParty p = MobileParty.All.FirstOrDefault(x => x.StringId == id);
                if (p == null || CampHost(p) != null) continue;   // (a muster or a visit has its own camp)
                List<Agent> men = presence.MenOf(p).ToList();
                if (men.Count < 4) continue;
                Vec2 c0 = Vec2.Zero;
                foreach (Agent a in men) c0 += a.Position.AsVec2;
                c0 = c0 * (1f / men.Count);
                if ((c0 - here).Length > ShowMetres) continue;
                Site site = Pitch(p, c0, p.MemberRoster.TotalHealthyCount);
                _sites[id] = site;
                SitesPitched++;
                Log.Info($"ai camps: {p.Name} pitches at ({site.Centre.x:F0},{site.Centre.y:F0}), {(site.Centre - c0).Length:F0} m off its halt: {site.Tents} tents ({site.Refused} spots refused), " +
                         $"{site.Fires.Count} fires, {site.Bedrolls} bedrolls, {Site.SentriesOf(men.Count)} sentries of {men.Count} men shown; the site chosen in {site.ChosenMs:F1} ms; {site.ToPlace.Count} props to come");
            }
        }

        // ---------------------------------------------------------------- the lay-out

        private Site Pitch(MobileParty p, Vec2 halt, int healthy, Vec2? way = null)
        {
            long t0 = Stopwatch.GetTimestamp();
            Vec2 along = way.HasValue && way.Value.LengthSquared > 0.01f ? way.Value.Normalized() : p.Bearing.LengthSquared > 0.01f ? p.Bearing.Normalized() : new Vec2(0f, 1f);
            Vec2 right = along.RightVec();
            string[] tents = PlayerCamp.TentsOf(p.LeaderHero?.Culture?.StringId ?? p.Party.Culture?.StringId);
            int wanted = Math.Min(BattleSettings.PartyCampTents, Math.Max(2, (healthy + 11) / 12));
            Vec2[] tries =
            {
                halt + right * 45f, halt - right * 45f, halt + right * 70f, halt - right * 70f,
                halt + right * 45f + along * 40f, halt - right * 45f + along * 40f, halt,
            };
            Vec2 best = halt;
            List<(Vec2 At, float Yaw)> bestSpots = new List<(Vec2, float)>();
            foreach (Vec2 c in tries)
            {
                List<(Vec2 At, float Yaw)> clear = TentSpots(c, along, wanted).Where(x => Clear(x.At, TentRadius, c)).ToList();
                if (clear.Count > bestSpots.Count) { best = c; bestSpots = clear; }
                if (clear.Count * 5 >= wanted * 4) break;
            }
            var site = new Site { Id = p.StringId, Party = p, Centre = best, Along = along };
            site.Refused = wanted - bestSpots.Count;
            int rows = (wanted + 1) / 2;
            site.Reach = Math.Max(22f, (rows / 2f) * TentPitch + 14f);
            site.Picket = best - along * (site.Reach - 6f);
            var rng = new Random((int)(best.x * 7 + best.y * 13));
            foreach ((Vec2 at, float yaw) in bestSpots)
            {
                if (tents.Length == 0) break;
                if (Plan(site, tents[rng.Next(tents.Length)], at, yaw)) site.Tents++;
            }
            int fires = Math.Min(BattleSettings.PartyCampFires, Math.Max(1, (healthy + 39) / 40));
            for (int i = 0; i < fires; i++)
            {
                Vec2 f = best + along * ((i - (fires - 1) / 2f) * FireGap);
                site.Fires.Add(f);
                Plan(site, "burning_campfire", f, 0f);   // (not _big: its light is a LightCycle child, as PlayerCamp found)
                if (i == 0) Plan(site, "cooking_pot", f + new Vec2(1.2f, 0.4f), 0f);
                for (int b = 0; b < 4; b++)
                {
                    float a = b * MathF.PI / 2f + 0.4f + i;
                    if (Plan(site, "bed_ground_" + (char)('b' + b), f + new Vec2(MathF.Cos(a), MathF.Sin(a)) * 3.4f, a)) site.Bedrolls++;
                }
            }
            PlanMedic(site, p, best, along);   // R-143 camp_medic_tent (off: nothing)
            site.ChosenMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            return site;
        }

        /// <summary>The lines: two of tents along a street, a second pair past 12, doors to the street, the lord's across its head.</summary>
        private static List<(Vec2 At, float Yaw)> TentSpots(Vec2 centre, Vec2 along, int count)
        {
            var spots = new List<(Vec2, float)>();
            Vec2 right = along.RightVec();
            int rows = Math.Max(1, (count - 1) / 2);
            if (count > 12) rows = (count - 1) / 4 + 1;
            spots.Add((centre + along * ((rows / 2f + 0.8f) * TentPitch), MathF.Atan2(-along.y, -along.x)));
            for (int i = 1; i < count; i++)
            {
                int k = i - 1, perSide = count > 12 ? 4 : 2;
                int row = k / perSide, slot = k % perSide;
                float sign = slot % 2 == 0 ? 1f : -1f, out_ = slot >= 2 ? 2f : 1f;
                Vec2 at = centre + along * ((row - (rows - 1) / 2f) * TentPitch) + right * (sign * out_ * TentPitch);
                Vec2 toStreet = (right * -sign);
                spots.Add((at, MathF.Atan2(toStreet.y, toStreet.x)));
            }
            return spots;
        }

        /// <summary>Ground a tent can stand on (see the class's summary).</summary>
        private bool Clear(Vec2 at, float radius, Vec2 centre)
        {
            Scene scene = Mission.Scene;
            if (SlopeAt(at) > MaxSlope) return false;
            Roads.RoadNetwork net = Roads.RoadNetwork.Current;
            if (net != null && net.NearestRoad(at, RoadClear + radius, out _, out _, out _)) return false;
            if (Society.LawLogic.SettlementHere(at) != null) return false;
            foreach (Vec2 c in Corners)
            {
                Vec2 q = at + c * (radius * 0.7f);
                float h = scene.GetTerrainHeight(q, true);
                var face = PathFaceRecord.NullFaceRecord;
                scene.GetNavMeshFaceIndex(ref face, new Vec3(q.x, q.y, h + 0.3f), true);
                if (!face.IsValid()) return false;
                if (scene.RayCastForClosestEntityOrTerrain(new Vec3(q.x, q.y, h + RayDown), new Vec3(q.x, q.y, h - 1f), out float dist, 0.01f, BodyFlags.None) && dist < RayDown - 0.6f) return false;
            }
            return true;
        }

        private static float SlopeAt(Vec2 at)
        {
            Scene s = Mission.Current.Scene;
            float h = s.GetTerrainHeight(at, true);
            float dx = s.GetTerrainHeight(at + new Vec2(2f, 0f), true) - h, dy = s.GetTerrainHeight(at + new Vec2(0f, 2f), true) - h;
            return MathF.Atan(MathF.Sqrt(dx * dx + dy * dy) / 2f) * 180f / MathF.PI;
        }

        private static bool Plan(Site site, string prefab, Vec2 at, float yaw)
        {
            if (!GameEntity.PrefabExists(prefab)) return false;
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp(yaw);
            f.origin = new Vec3(at.x, at.y, Mission.Current.Scene.GetTerrainHeight(at, true));
            site.ToPlace.Add((prefab, f));
            return true;
        }

        // ---------------------------------------------------------------- props in and out

        /// <summary>Every frame while camps stand: a few props in, each only out of the camera's view.</summary>
        private void PlaceSome()
        {
            Party.PartyPresence presence = Party.PartyPresence.Instance;
            if (presence == null) return;
            int budget = SitePerFrame;
            foreach (Site s in _sites.Values)
            {
                if (s.Striking) continue;
                for (int i = s.ToPlace.Count - 1; i >= 0 && budget > 0; i--)
                {
                    (string prefab, MatrixFrame frame) = s.ToPlace[i];
                    if (!(BattleSettings.PopViewProps ? presence.Hidden(frame.origin, Logic.PopWaitRules.CampPropMetres) : presence.Hidden(frame.origin))) continue;
                    s.ToPlace.RemoveAt(i);
                    budget--;
                    try
                    {
                        GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, frame, true);
                        if (e != null) { s.Placed.Add((e, frame.origin)); World.ProbeTiles.Place(e, prefab); if (PopIn.PopLog.On) PopIn.PopLog.Entity("camp", true, e, 3f, 0f); }
                    }
                    catch (Exception ex) { Log.Info($"ai camps: {prefab} not placed: {ex.Message}"); }
                }
                if (s.WoundedToLay.Count > 0) budget = LaySome(s, presence, budget);
                if (budget <= 0) return;
            }
        }

        private void BeginStrike(Site s)
        {
            s.Striking = true;
            s.StrikeSince = _now;
            s.ToPlace.Clear();
            foreach (Agent a in s.Posed)
            {
                if (!a.IsActive()) continue;
                a.SetActionChannel(0, ActionIndexCache.act_none, true);   // up from the fire
                Night.Torches.Instance?.Douse(a);
                a.DisableScriptedMovement();
            }
            s.Posed.Clear();
        }

        /// <summary>Props go unseen, a few at a time; after three minutes the rest go anyway (pop_view_props: each still waits until
        /// unseen, for 15 minutes at most). True when none are left.</summary>
        private static bool StrikeSome(Site s, Party.PartyPresence presence)
        {
            bool props = BattleSettings.PopViewProps;
            float waited = Mission.Current != null && Instance != null ? Instance._now - s.StrikeSince : 0f;
            bool late = !props && waited > StrikeGiveUp;
            int budget = SitePerFrame * 4;
            for (int i = s.Placed.Count - 1; i >= 0 && budget > 0; i--)
            {
                if (props)
                {
                    if (!Logic.PopWaitRules.MayChange(presence.Hidden(s.Placed[i].At, Logic.PopWaitRules.CampPropMetres), waited, Logic.PopWaitRules.CampCapSeconds)) continue;
                }
                else if (!late && !presence.Hidden(s.Placed[i].At)) continue;
                RemoveProp(s.Placed[i].Entity);
                s.Placed.RemoveAt(i);
                budget--;
            }
            bool lifted = s.Wounded.Count == 0 && s.WoundedToLay.Count == 0 || LiftSome(s, presence, late);
            return s.Placed.Count == 0 && lifted;
        }

        private static void RemoveProp(GameEntity e)
        {
            World.ProbeTiles.Unplace(e);
            if (PopIn.PopLog.On) PopIn.PopLog.Entity("camp", false, e, 3f, 0f);
            try { e.Remove(0); } catch (Exception) { }
        }

        private static void PackSite(Site s)
        {
            foreach (Agent a in s.Posed)
            {
                if (!a.IsActive()) continue;
                a.SetActionChannel(0, ActionIndexCache.act_none, true);
                a.DisableScriptedMovement();
            }
            s.Posed.Clear();
            s.ToPlace.Clear();
            LiftAll(s);
            foreach ((GameEntity e, Vec3 _) in s.Placed) RemoveProp(e);
            s.Placed.Clear();
        }

        private void PackSites()
        {
            foreach (Site s in _sites.Values) PackSite(s);
            _sites.Clear();
        }

        // ---------------------------------------------------------------- the men

        /// <summary>Once a second: those who have reached their places sit, or stand their watch facing out, with a torch after dark.</summary>
        private static void LiveSite(Site s, Party.PartyPresence presence)
        {
            bool dark = Weather.Darkness.IsDark, torches = BattleSettings.NightTorchesAi && BattleSettings.Torches && Night.Torches.Instance != null;
            foreach (MobileParty member in s.Order.Count > 0 ? s.Order : new List<MobileParty> { s.Party })
            foreach ((Agent a, int own, int partyCount) in presence.MenWithPlaces(member))
            {
                int offset = s.Total > 0 && s.Offsets.TryGetValue(member, out int o) ? o : 0, i = own + offset, count = s.Total > 0 ? s.Total : partyCount;
                bool sentry = i < Site.SentriesOf(count);
                if (sentry && torches && s.Posed.Contains(a))
                {
                    if (dark) Night.Torches.Instance.Light(a); else Night.Torches.Instance.Douse(a);
                }
                if (s.Posed.Contains(a)) continue;
                Vec2 slot = s.Slot(i, count);
                if ((a.Position.AsVec2 - slot).Length > (sentry ? 3f : 1.8f)) continue;
                if (sentry)
                {
                    Vec2 outward = slot - s.Centre;
                    var wp = new WorldPosition(Mission.Current.Scene, a.Position);
                    a.SetScriptedPositionAndDirection(ref wp, MathF.Atan2(-outward.x, outward.y), false);
                }
                else
                {
                    var act = ActionIndexCache.Create("act_sit_idle_on_floor_" + (1 + a.Index % 3));
                    if (BattleSettings.CampLife && MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) a.SetActionChannel(0, in act, true);
                }
                s.Posed.Add(a);
            }
        }
    }
}
