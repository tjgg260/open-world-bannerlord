using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges.Breach
{
    /// <summary>
    /// Destructible walls everywhere (tools/re/SIEGE_WISHLIST.md 3; SIEGE_WISHLIST_PLAN.md W1, W3, W4):
    /// <list type="bullet">
    /// <item>W1 (siege_breachable_walls): the campaign's wall hit points break the layer's native breachable sections at
    ///   the assault's start for any number of sections -- native (SiegeMissionPreparationHandler.FindRightMostWall) only
    ///   maps one, or two beside a ram. Sections are taken in order round the walls from the outer gate, clockwise.</item>
    /// <item>W3 (siege_wall_damage): stones wear walls down mid-battle. Each native breachable section has a hit-point pool
    ///   (siege_wall_hit_points, default 600: six mangonel stones); any other wall piece gets one the first time a stone
    ///   hits it. At 0 a native section breaks as native does (OnChooseUsedWallSegment(true)); any other piece breaks at
    ///   runtime: the piece hidden, the culture's native "_broken" wall in its place (the "a" straight of its culture and
    ///   level, scaled to the piece's length), a generated rubble-ramp face group across the gap (outside ground, the
    ///   crest, inside ground), the wall walk's faces over the gap switched off, and a breached wall segment (a copy of
    ///   one of the layer's, its IsBreachedWall set) added to the nearest lane's defence points -- the lane refreshes as
    ///   a breach and TacticBreachWalls sends men through. A connected attach re-floods the whole map's navmesh for
    ///   seconds, so the ramps of the likeliest breaches (the wall pieces by each lane's walls, siege_wall_prebuilt, 8)
    ///   are imported together, switched off, as the assault begins; a wall that falls there only switches its ramp on.
    ///   A piece elsewhere imports its ramp when it falls (a hitch, logged). The break's time is logged.
    ///   Corners, towers and gates are not wall pieces here and do not break.</item>
    /// <item>W4: the attackers' mangonels and trebuchets aim at walls: a target (<see cref="WallTarget"/>, tagged
    ///   attackMe as native's forced targets are) at each lane's wall and each wall pool, and their threat seekers reset.</item>
    /// </list>
    /// Everything is put back when the layer unloads (the hidden pieces shown, the rubble removed, the faces restored).
    /// </summary>
    public static class WallBreaches
    {
        public sealed class Pool
        {
            public WallSegment Native;
            public GameEntity Piece;
            public Vec3 Centre;
            public float Hp, Max;
            public bool Breached;
            public int Hits;
            public string Note = "";
        }

        private sealed class Runtime
        {
            public GameEntity Piece, Rubble, Marker;
            public BreachNav Ramp;
            public List<int> WalkFaces = new List<int>();
        }

        private static readonly List<Pool> Pools = new List<Pool>();
        private static readonly List<Runtime> Breaches = new List<Runtime>();
        private static readonly List<GameEntity> Targets = new List<GameEntity>();
        internal static readonly bool WorldStateTargets = WorldStatics.Register("WallBreaches.Targets", Targets);
        private static SiegeLayer _layer;

        /// <summary>A wall piece's rubble ramp: the probe's geometry and the faces from outside, over the crest, inside.</summary>
        private sealed class RampPlan
        {
            public BreachSpot S;
            public List<Vec3[]> Quads;
            public Vec3 Outside, Crest, Inside;
            public float Width, Length, InsideOverlap;
            public string Broken;   // W2: the builder's broken variant for this piece (null: chosen at the break)
            public bool Baked;
        }

        /// <summary>Ramps imported ahead (switched off) for the likeliest breaches.</summary>
        private static readonly Dictionary<GameEntity, (RampPlan Plan, BreachNav Nav)> Prebuilt = new Dictionary<GameEntity, (RampPlan, BreachNav)>();
        internal static readonly bool WorldStatePrebuilt = WorldStatics.Register("WallBreaches.Prebuilt", Prebuilt);
        public static int PrebuiltRamps => Prebuilt.Count;

        public static IReadOnlyList<Pool> All => Pools;
        public static int RuntimeBreaches => Breaches.Count;
        public static int StoneHits { get; private set; }
        public static double WorstBreachMs { get; private set; }

        // ---- W1 ------------------------------------------------------------------------------------------------------

        /// <summary>SiegeAssault.Prepare with siege_breachable_walls: the campaign's sections onto the layer's breachable
        /// sections round the walls. Returns the broken ones.</summary>
        public static List<WallSegment> MapHitPoints(Mission mission, SiegeLayer layer, List<WallSegment> breakable, float[] hitPoints, out string note)
        {
            var broken = new List<WallSegment>();
            Vec2 c = layer.Centre;
            CastleGate outer = mission.ActiveMissionObjects.FindAllWithType<CastleGate>().OrderBy(g => -(g.GameEntity.GlobalPosition.AsVec2 - c).Length).FirstOrDefault();
            double a0 = outer != null ? Bearing(c, outer.GameEntity.GlobalPosition.AsVec2) : 0.0;
            var ordered = breakable.OrderBy(w => Mod(a0 - Bearing(c, w.GameEntity.GlobalPosition.AsVec2), 2 * Math.PI)).ToList();
            for (int i = 0; i < ordered.Count; i++)
            {
                bool isBroken = i < hitPoints.Length && Math.Abs(hitPoints[i]) < 1e-5f;
                ordered[i].OnChooseUsedWallSegment(isBroken);
                if (isBroken) broken.Add(ordered[i]);
            }
            note = $"walls mapped round from the gate: {ordered.Count} breachable sections, {hitPoints.Length} campaign sections, {broken.Count} broken";
            return broken;
        }

        private static double Bearing(Vec2 c, Vec2 p) => Math.Atan2(p.y - c.y, p.x - c.x);
        private static double Mod(double a, double m) => ((a % m) + m) % m;

        // ---- W3 / W4: the assault ------------------------------------------------------------------------------------

        /// <summary>SiegeAssault.Begin, after deployment: pools for the native sections still standing, wall targets for the
        /// attackers' engines.</summary>
        public static string BeforeFight(Mission mission, SiegeLayer layer, Team attackers)
        {
            _layer = layer;
            Pools.Clear();
            if (!BattleSettings.SiegeWallDamage) return "wall damage: off";
            foreach (WallSegment ws in layer.Objects.OfType<WallSegment>())
            {
                if (ws.IsBreachedWall || !ws.GameEntity.GetChildren().Any(c => c.HasTag("broken_child"))) continue;
                Pools.Add(new Pool { Native = ws, Centre = ws.GameEntity.GlobalPosition, Hp = BattleSettings.SiegeWallHitPoints, Max = BattleSettings.SiegeWallHitPoints });
            }
            int targets = 0;
            var lanes = TeamAISiegeComponent.SiegeLanes;
            if (lanes != null)
            {
                foreach (SiegeLane lane in lanes)
                {
                    foreach (WallSegment w in lane.DefensePoints.OfType<WallSegment>().Where(w => !w.IsBreachedWall).Take(2))
                    {
                        if (AddTarget(mission, w.GameEntity.GlobalPosition)) targets++;
                    }
                }
            }
            string ramps = PrebuildRamps(mission, layer);
            foreach (Pool p in Pools) if (AddTarget(mission, p.Centre)) targets++;
            int reset = ResetThreatSeekers(mission, attackers);
            return $"wall damage: {Pools.Count} wall pools at {BattleSettings.SiegeWallHitPoints:F0} hit points ({ramps}), {targets} wall targets, {reset} engines aiming anew";
        }

        private static bool AddTarget(Mission mission, Vec3 at)
        {
            if (Targets.Any(t => (t.GlobalPosition - at).Length < 4f)) return false;
            try
            {
                GameEntity e = GameEntity.CreateEmpty(mission.Scene, false);
                MatrixFrame f = MatrixFrame.Identity;
                f.origin = at;
                e.SetGlobalFrame(f);
                e.AddTag("attackMe");
                e.CreateAndAddScriptComponent(nameof(WallTarget), true);
                if (e.GetFirstScriptOfType<WallTarget>() == null)
                {
                    e.Remove(0);
                    Log.Info("breach: the engine could not make a WallTarget script (custom script components not registered?)");
                    return false;
                }
                Targets.Add(e);
                return true;
            }
            catch (Exception ex)
            {
                Log.Info($"breach: wall target failed: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        private static int ResetThreatSeekers(Mission mission, Team attackers)
        {
            int n = 0;
            foreach (RangedSiegeWeapon w in mission.ActiveMissionObjects.FindAllWithType<RangedSiegeWeapon>())
            {
                if (w.Side != attackers.Side) continue;
                object ai = typeof(UsableMachine).GetProperty("Ai", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(w);
                if (ai is RangedSiegeWeaponAi r)
                {
                    r.ResetThreatSeeker();
                    n++;
                }
            }
            return n;
        }

        /// <summary>Mission.MissileHitCallback postfix: a stone (a physics missile) of the attackers hitting near a wall
        /// pool, or a wall piece of the besieged settlement, wears it down.</summary>
        public static void Patch(Harmony h)
        {
            try
            {
                MethodInfo m = AccessTools.Method(typeof(Mission), "MissileHitCallback");
                h.Patch(m, postfix: new HarmonyMethod(typeof(WallBreaches).GetMethod(nameof(HitPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                Log.Info("breach: Mission.MissileHitCallback postfixed (siege_wall_damage)");
            }
            catch (Exception e)
            {
                Log.Info($"breach: FAILED to patch Mission.MissileHitCallback: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void HitPostfix(Mission __instance, ref AttackCollisionData collisionData, Vec3 missilePosition, Agent attacker, GameEntity hitEntity)
        {
            try
            {
                if (!BattleSettings.SiegeWallDamage || _layer == null || SiegeAssault.Current == null || !collisionData.MissileHasPhysics) return;
                if (attacker != null && attacker.Team != SiegeAssault.Current.Attackers) return;
                if ((missilePosition.AsVec2 - _layer.Centre).Length > _layer.Outer + 20f) return;
                Hit(__instance, missilePosition, hitEntity, BattleSettings.SiegeWallStoneDamage);
            }
            catch (Exception e)
            {
                Log.Info($"breach: stone hit failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>A stone's hit at a point (tests call it): the pool there loses the damage; at 0 it breaks.</summary>
        public static Pool Hit(Mission mission, Vec3 at, GameEntity hitEntity, float damage)
        {
            StoneHits++;
            Pool p = Pools.Where(x => !x.Breached).OrderBy(x => (x.Centre - at).LengthSquared).FirstOrDefault();
            if (p == null || (p.Centre - at).Length > 9f)
            {
                GameEntity piece = WallPiece(mission, hitEntity, at);
                if (piece == null) return null;
                p = Pools.FirstOrDefault(x => x.Piece == piece);
                if (p == null)
                {
                    Pools.Add(p = new Pool { Piece = piece, Centre = PieceCentre(piece), Hp = BattleSettings.SiegeWallHitPoints, Max = BattleSettings.SiegeWallHitPoints });
                    AddTarget(mission, p.Centre);
                }
                if (p.Breached) return p;
            }
            p.Hits++;
            p.Hp -= damage;
            if (p.Hp > 0f) return p;
            Break(mission, p, at);
            return p;
        }

        /// <summary>The besieged settlement's wall piece a stone hit (its own entity or the nearest one): a streamed
        /// settlement piece whose prefab is a castle wall (not a tower, gate or corner).</summary>
        private static GameEntity WallPiece(Mission mission, GameEntity hit, Vec3 at)
        {
            bool IsWall(GameEntity e) => IsWallPiece(e);
            if (_layer == null) return null;
            var stretches = WallProbe.StretchesOf(_layer);
            for (GameEntity e = hit; e != null; e = e.Parent)
            {
                WallProbe.Stretch st = stretches.FirstOrDefault(x => x.Entity == e);
                if (st != null) return st.Entity;
            }
            return WallProbe.NearestStretch(_layer, at.AsVec2, 9f)?.Entity;
        }

        /// <summary>Where a wall piece stands: its root's origin (a prefab root carries no box of its own: its box centre
        /// was the world's origin, and no piece was ever near a lane, run 2026-10-17), or its box when it has one.</summary>
        private static Vec3 PieceCentre(GameEntity e)
        {
            WallProbe.Stretch st = _layer == null ? null : WallProbe.StretchesOf(_layer).FirstOrDefault(x => x.Entity == e);
            if (st != null) return st.Centre;
            Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
            Vec3 c = lo * 0.5f + hi * 0.5f;
            Vec3 o = e.GlobalPosition;
            return (c - o).Length < 15f && (hi - lo).Length > 1f ? c : o;
        }

        /// <summary>A piece's length along the wall: its box's long side, or 10 m (a straight wall piece) without one.</summary>
        private static float PieceLength(GameEntity e)
        {
            WallProbe.Stretch st = _layer == null ? null : WallProbe.StretchesOf(_layer).FirstOrDefault(x => x.Entity == e);
            if (st != null) return st.Length;
            Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
            float len = Math.Max(hi.x - lo.x, hi.y - lo.y);
            return len > 2f && len < 30f ? len : 10f;
        }

        /// <summary>No breach next to a ladder: its foot, its top and its wall would go with the wall (the engine went down
        /// when a wall broke under a generated ladder, siege run 11, 2026-10-18). Native disables the engines facing a
        /// breach too (SiegeMissionPreparationHandler).</summary>
        public const float LadderGap = 10f;

        private static bool NearLadder(SiegeLayer layer, Vec3 at, float gap) =>
            layer != null && layer.Objects.OfType<SiegeLadder>().Any(l => !l.IsDisabled && (l.GameEntity.GlobalPosition.AsVec2 - at.AsVec2).Length < gap);

        /// <summary>The pool's wall breaks.</summary>
        public static void Break(Mission mission, Pool p, Vec3 at)
        {
            if (p.Breached) return;
            p.Breached = true;
            var sw = Stopwatch.StartNew();
            int ladders = 0;
            if (_layer != null)
            {
                foreach (SiegeLadder l in _layer.Objects.OfType<SiegeLadder>().Where(l => !l.IsDisabled && (l.GameEntity.GlobalPosition.AsVec2 - p.Centre.AsVec2).Length < LadderGap).ToList())
                {
                    l.SetDisabledSynched();
                    ladders++;
                }
                if (ladders > 0) SiegeAssault.Current?.Ladders?.Enforce("a breach beside the ladder");
            }
            try
            {
                if (p.Native != null)
                {
                    p.Native.OnChooseUsedWallSegment(true);
                    p.Note = "native section broken";
                }
                else p.Note = RuntimeBreak(mission, p, at);
            }
            catch (Exception e)
            {
                p.Note = $"breaking failed: {e.GetType().Name}: {e.Message}";
            }
            double ms = sw.Elapsed.TotalMilliseconds;
            WorstBreachMs = Math.Max(WorstBreachMs, ms);
            string text = $"wall breached at ({p.Centre.x:F0},{p.Centre.y:F0}) after {p.Hits} stones: {p.Note}{(ladders > 0 ? $"; {ladders} ladders beside it disabled" : "")} ({ms:F0} ms)";
            Log.Info("breach: " + text);
            InformationManager.DisplayMessage(new InformationMessage("The wall is breached!"));
        }

        private static readonly Regex CultureLevel = new Regex(@"^([a-z]+)_castle_wall.*_l(\d)", RegexOptions.IgnoreCase);

        private static string RuntimeBreak(Mission mission, Pool p, Vec3 at)
        {
            if (_layer == null) return "no layer";
            GameEntity piece = p.Piece;
            var r = new Runtime { Piece = piece };
            bool ahead = Prebuilt.TryGetValue(piece, out var pre);
            RampPlan plan = ahead ? pre.Plan : RampOf(mission, piece, p.Centre);
            if (plan == null) return "no wall geometry here";
            BreachSpot s = plan.S;
            MatrixFrame pf = piece.GetGlobalFrame();
            // The along-wall axis: the piece's horizontal axis most across the inward direction.
            Vec2 sx = pf.rotation.s.AsVec2.Normalized(), fx = pf.rotation.f.AsVec2.Normalized();
            bool sAlong = Math.Abs(sx.DotProduct(s.Inward)) < Math.Abs(fx.DotProduct(s.Inward));
            float length = plan.Length;
            // The culture's broken wall in the piece's place.
            Match m = CultureLevel.Match(piece.GetPrefabName() ?? piece.Name ?? "");
            string culture = m.Success ? m.Groups[1].Value.ToLowerInvariant() : "empire";
            int level = m.Success ? int.Parse(m.Groups[2].Value) : 3;
            foreach (string prefab in new[] { plan.Broken, $"{culture}_castle_wall_a_l{level}_broken", $"{culture}_castle_wall_d_l{level}_broken", $"{culture}_castle_wall_a_l3_broken", "empire_castle_wall_a_l3_broken" })
            {
                if (string.IsNullOrEmpty(prefab)) continue;
                try
                {
                    r.Rubble = GameEntity.Instantiate(mission.Scene, prefab, pf, false);
                }
                catch (Exception) { r.Rubble = null; }
                if (r.Rubble == null) continue;
                Vec3 blo = r.Rubble.GlobalBoxMin, bhi = r.Rubble.GlobalBoxMax;
                float blen = Math.Max(1f, Math.Max(bhi.x - blo.x, bhi.y - blo.y));
                float scale = Math.Max(0.6f, Math.Min(1.6f, length / blen));
                MatrixFrame rf = pf;
                if (sAlong) rf.rotation.s *= scale;
                else rf.rotation.f *= scale;
                r.Rubble.SetGlobalFrame(rf);
                break;
            }
            piece.SetVisibilityExcludeParents(false);
            piece.SetPhysicsState(false, true);
            // The rubble ramp's navmesh: imported ahead (switched on now), or now (a connected attach: a hitch).
            var in3 = new Vec3(s.Inward.x, s.Inward.y, 0f);
            Vec3 outside = plan.Outside, crest = plan.Crest, inside = plan.Inside;
            float width = plan.Width;
            if (ahead && pre.Nav != null && pre.Nav.Id > 0)
            {
                r.Ramp = pre.Nav;
                Prebuilt.Remove(piece);
            }
            else r.Ramp = BreachNav.Import(mission, "rubble", plan.Quads);
            // On only if it leads somewhere: a ramp whose ends did not join the world's faces stays off (an island of faces
            // nobody can reach is no way through, and agents asked to path onto it have nowhere to go).
            // The world's faces under the ramp go off first, as native breaches turn their under-debris faces off: two
            // faces over the same ground at once sent the engine down within seconds of the ramp's use (siege runs 5, 6 and
            // 9, 2026-10-18: overlapping alternative faces are the stack overflow the sieges session met in the ladder
            // queue's navmesh walk). Then the ramp on; if no path crosses it, both are put back.
            string joinedAtStart = "no ramp faces";
            if (r.Ramp != null && r.Ramp.Id > 0)
            {
                int under = r.Ramp.CoverUnder(mission);
                r.Ramp.SetEnabled(mission, true);
                var inPad = new Vec3(s.Inward.x, s.Inward.y, 0f);
                joinedAtStart = BreachNav.Joined(mission, plan.Outside - inPad * 2f, plan.Inside + inPad * 2f) + $"; {under} world faces under it off";
                if (!joinedAtStart.StartsWith("joined")) r.Ramp.SetEnabled(mission, false);   // (its world faces come back on)
            }
            // The wall walk's faces over the gap off (one by one: they are the world's static id 0).
            Vec2 along = new Vec2(-s.Inward.y, s.Inward.x);
            for (float d = -width / 2f; d <= width / 2f; d += 0.75f)
            {
                Vec2 q = s.Walk.AsVec2 + along * d;
                var rec = PathFaceRecord.NullFaceRecord;
                mission.Scene.GetNavMeshFaceIndex(ref rec, new Vec3(q.x, q.y, s.Walk.z + 0.3f), false);
                if (rec.FaceIndex < 0 || r.WalkFaces.Contains(rec.FaceIndex)) continue;
                var fc = Vec3.Zero;
                mission.Scene.GetNavMeshCenterPosition(rec.FaceIndex, ref fc);
                if (Math.Abs(fc.z - s.Walk.z) > 1.5f) continue;
                r.WalkFaces.Add(rec.FaceIndex);
            }
            // Off without island updates, then one update with the last (each update can re-flood the world's islands).
            for (int i = 0; i < r.WalkFaces.Count; i++) mission.Scene.SetAbilityOfFaceWithIndex(r.WalkFaces[i], false, i == r.WalkFaces.Count - 1);
            // The lane: a breached wall segment at the crest.
            string side = WallProbe.SideOf(mission, _layer, s.Foot);
            r.Marker = BreachedMarker(mission, crest, s.Inward, side);
            Breaches.Add(r);
            string joined = joinedAtStart.StartsWith("joined") ? joinedAtStart : joinedAtStart + ", ramp left OFF";
            return $"runtime breach of {piece.GetPrefabName() ?? piece.Name} ({length:F0} m, {culture} l{level}; {(plan.Baked ? $"the builder's plan, {plan.Broken}" : "probed")}): rubble {(r.Rubble != null ? "placed" : "MISSING")}, " +
                   $"ramp {(ahead ? "imported ahead, switched on" : "imported now (connected attach)")}, " +
                   $"ramp {r.Ramp?.Id ?? -1} ({joined}), {r.WalkFaces.Count} wall-walk faces off, lane {side}{(r.Marker != null ? " breached" : " (no marker)")}";
        }

        private static Vec3 Ground(Mission mission, Vec3 p) => new Vec3(p.x, p.y, mission.Scene.GetTerrainHeight(p.AsVec2, true));

        /// <summary>A wall piece's rubble ramp, from the probe at its middle: outside ground, a crest on the wall line 1.8 m up,
        /// inside ground; as wide as the piece allows (3-6 m). Null where the probe finds no wall walk.</summary>
        private static string LastRampMiss = "";

        private static RampPlan RampOf(Mission mission, GameEntity piece, Vec3 centre)
        {
            RampPlan baked = BakedRamp(piece);
            if (baked != null) return baked;
            BreachSpot s = WallProbe.Probe(mission, _layer, centre.AsVec2);
            if (!s.Walk.IsValid) { LastRampMiss = s.Reason; return null; }
            float length = Math.Max(4f, PieceLength(piece));
            var in3 = new Vec3(s.Inward.x, s.Inward.y, 0f);
            var plan = new RampPlan { S = s, Length = length, Width = Math.Min(6f, Math.Max(3f, length - 1.5f)) };
            // The ramp lies only over the wall's own footprint, from its outer face to its inner face: the world's ground
            // faces run up to the wall on both sides, and a ramp laid over them overlapped them (switched on, the game
            // went down within seconds: siege runs 5 and 6, 2026-10-18; ladders alone ran 300 s). It starts at the ground
            // at the outer face and ends at the ground at the inner face, so its ends meet the world's faces edge to edge.
            WallProbe.Stretch st = WallProbe.NearestStretch(_layer, centre.AsVec2, 9f);
            float thick = st != null ? st.HalfThick * 2f : 3f;
            Vec3 outerLine = new Vec3(s.Edge.x, s.Edge.y, 0f);
            Vec3 innerLine = outerLine + in3 * thick;
            plan.Outside = WallProbe.GroundAt(mission.Scene, (outerLine - in3 * 0.3f).AsVec2, s.Foot.z);
            plan.Outside = new Vec3(outerLine.x, outerLine.y, plan.Outside.z);
            // Inside ground: the navmesh well below the walk, just past the inner face.
            Vec3 inside = Vec3.Invalid;
            float found = -1f;
            foreach (float d in new[] { 0.3f, 0.8f, 1.5f, 2.5f, 4f, 6f })
            {
                inside = WallProbe.GroundBelow(mission.Scene, (innerLine + in3 * d).AsVec2, s.Walk.z);
                if (inside.IsValid) { found = d; break; }
            }
            if (!inside.IsValid) { LastRampMiss = $"no ground within 6 m inside the inner face ({thick:F1} m thick, walk z {s.Walk.z:F1})"; return null; }
            // Within 1.5 m the ramp ends at the inner face; farther in (stairs, a lean-to against the wall), where the ground is.
            plan.Inside = found <= 1.5f ? new Vec3(innerLine.x, innerLine.y, inside.z) : inside;
            plan.InsideOverlap = found <= 1.5f ? 0f : found;
            Vec3 line = (outerLine + innerLine) * 0.5f;
            plan.Crest = new Vec3(line.x, line.y, Math.Max(plan.Outside.z, plan.Inside.z) + 1.8f);
            plan.Quads = new List<Vec3[]>();
            plan.Quads.AddRange(BreachNav.Strip(plan.Outside, plan.Crest, plan.Width, 1.5f));
            plan.Quads.AddRange(BreachNav.Strip(plan.Crest, plan.Inside, plan.Width, 1.5f));
            return plan;
        }

        /// <summary>W2 (siege_wall_baked_breaches): the builder's plan for this piece ('breach' lines of the layer: its broken
        /// variant, the ground past its outer and inner faces and its wall walk, read off the native scene's navmesh), as
        /// the probe's plan would be -- a ramp over the wall's footprint from the outside ground over a crest 1.8 m above the
        /// higher end to the inside ground. Null when the switch is off or the layer has no line for the piece.</summary>
        private static RampPlan BakedRamp(GameEntity piece)
        {
            if (!BattleSettings.SiegeWallBakedBreaches || _layer == null || piece == null) return null;
            SiegeLayer.BakedBreach b = _layer.BreachOf(piece.GetPrefabName() ?? piece.Name, piece.GlobalPosition);
            if (b == null) return null;
            float length = Math.Max(4f, PieceLength(piece));
            var s = new BreachSpot
            {
                Ok = true, SettlementId = _layer.Id, At = b.Walk.AsVec2, Walk = b.Walk, Inward = b.Inward,
                Edge = new Vec3(b.Outside.x, b.Outside.y, b.Walk.z), Foot = b.Outside, Height = b.Walk.z - b.Outside.z,
            };
            var plan = new RampPlan
            {
                S = s, Length = length, Width = Math.Min(6f, Math.Max(3f, length - 1.5f)), Outside = b.Outside, Inside = b.Inside,
                Broken = b.Broken, Baked = true,
            };
            Vec3 line = (b.Outside + b.Inside) * 0.5f;
            plan.Crest = new Vec3(line.x, line.y, Math.Max(b.Outside.z, b.Inside.z) + 1.8f);
            plan.Quads = new List<Vec3[]>();
            plan.Quads.AddRange(BreachNav.Strip(plan.Outside, plan.Crest, plan.Width, 1.5f));
            plan.Quads.AddRange(BreachNav.Strip(plan.Crest, plan.Inside, plan.Width, 1.5f));
            return plan;
        }

        /// <summary>The likeliest breaches' ramps in one import (switched off), with their wall pools: the wall pieces
        /// within 25 m of each lane's walls, nearest first, siege_wall_prebuilt in all; native breachable sections excluded.</summary>
        private static string PrebuildRamps(Mission mission, SiegeLayer layer)
        {
            Prebuilt.Clear();
            int want = BattleSettings.SiegeWallPrebuilt;
            var lanes = TeamAISiegeComponent.SiegeLanes;
            if (want <= 0 || lanes == null) return "no ramps ahead";
            var laneWalls = lanes.SelectMany(l => l.DefensePoints.OfType<WallSegment>()).Select(w => w.GameEntity.GlobalPosition).ToList();
            var pieces = WallProbe.StretchesOf(layer)
                .Select(st => (e: st.Entity, c: st.Centre))
                .Where(x => !Pools.Any(p => p.Native != null && (p.Centre - x.c).Length < 9f))
                .Where(x => !NearLadder(layer, x.c, LadderGap))
                .Select(x => (x.e, x.c, d: laneWalls.Count == 0 ? 0f : laneWalls.Min(w => (w - x.c).Length)))
                .Where(x => x.d < 25f).OrderBy(x => x.d).Take(want).ToList();
            var plans = new List<(GameEntity Piece, Vec3 Centre, RampPlan Plan)>();
            foreach (var (e, c, _) in pieces)
            {
                RampPlan plan = RampOf(mission, e, c);
                if (plan != null) plans.Add((e, c, plan));
            }
            if (plans.Count == 0)
            {
                var walls = WallProbe.StretchesOf(layer);
                float nearest = walls.Count == 0 || laneWalls.Count == 0 ? -1f : walls.Min(w => laneWalls.Min(l => (l - w.Centre).Length));
                return $"no ramps ahead: {walls.Count} wall stretches, {laneWalls.Count} lane walls, nearest stretch {nearest:F0} m, {pieces.Count} candidates, " +
                       $"{pieces.Count - plans.Count} without wall geometry (last: {LastRampMiss})";
            }
            List<BreachNav> navs = BreachNav.ImportGroups(mission, "rubble", plans.Select(x => (IList<Vec3[]>)x.Plan.Quads).ToList());
            for (int i = 0; i < plans.Count; i++)
            {
                BreachNav nav = i < navs.Count ? navs[i] : null;
                nav?.SetEnabled(mission, false);
                Prebuilt[plans[i].Piece] = (plans[i].Plan, nav);
                if (!Pools.Any(p => p.Piece == plans[i].Piece))
                    Pools.Add(new Pool { Piece = plans[i].Piece, Centre = plans[i].Centre, Hp = BattleSettings.SiegeWallHitPoints, Max = BattleSettings.SiegeWallHitPoints });
            }
            return $"{plans.Count} ramps imported ahead in one batch ({navs.FirstOrDefault()?.ImportMs ?? 0} ms; inner ends over the ground {string.Join("/", plans.Select(x => x.Plan.InsideOverlap.ToString("F1")))} m)";
        }

        private static bool IsWallPiece(GameEntity e)
        {
            string n = (e.GetPrefabName() ?? e.Name ?? "").ToLowerInvariant();
            return n.Contains("castle_wall") && !n.Contains("tower") && !n.Contains("gate") && !n.Contains("corner") && !n.Contains("broken");
        }

        private static readonly FieldInfo BreachedField = typeof(WallSegment).GetField("<IsBreachedWall>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MiddleField = typeof(WallSegment).GetField("<MiddleFrame>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>A breached wall segment for the lane: a copy of a plain one of the layer at the crest, IsBreachedWall
        /// set, added to its lane's defence points.</summary>
        private static GameEntity BreachedMarker(Mission mission, Vec3 crest, Vec2 inward, string side)
        {
            WallSegment src = _layer.Objects.OfType<WallSegment>().FirstOrDefault(w => !w.GameEntity.GetChildren().Any(c => c.HasTag("solid_child") || c.HasTag("broken_child")));
            if (src == null) return null;
            GameEntity e = GameEntity.CopyFrom(mission.Scene, GameEntity.CreateFromWeakEntity(src.GameEntity), true, false);
            foreach (string t in e.Tags.ToList()) e.RemoveTag(t);
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp((float)Math.Atan2(inward.y, inward.x) - (float)Math.PI / 2f);
            f.origin = crest;
            e.SetGlobalFrame(f);
            var ws = e.GetFirstScriptOfType<WallSegment>();
            if (ws != null) ws.SideTag = side;
            _layer.Roots.Add(e);
            e.CallScriptCallbacks(true);
            ws = e.GetFirstScriptOfType<WallSegment>();
            if (ws == null) return e;
            _layer.Objects.Add(ws);
            BreachedField?.SetValue(ws, true);
            MiddleField?.SetValue(ws, new WorldFrame(f.rotation, f.origin.ToWorldPosition()));
            FormationAI.BehaviorSide bs = side == "left" ? FormationAI.BehaviorSide.Left : side == "right" ? FormationAI.BehaviorSide.Right : FormationAI.BehaviorSide.Middle;
            SiegeLane lane = TeamAISiegeComponent.SiegeLanes?.FirstOrDefault(l => l.LaneSide == bs);
            if (lane != null && !lane.DefensePoints.Contains(ws)) lane.DefensePoints.Add(ws);
            return e;
        }

        /// <summary>SiegeLayer.Unload: the walls as they were.</summary>
        public static void OnUnload(Mission mission, SiegeLayer layer)
        {
            if (layer != _layer) return;
            foreach (Runtime r in Breaches)
            {
                try
                {
                    r.Piece.SetVisibilityExcludeParents(true);
                    r.Piece.SetPhysicsState(true, true);
                }
                catch (Exception) { }
                try { r.Rubble?.Remove(0); } catch (Exception) { }
                r.Ramp?.Remove(mission);
                var back = r.WalkFaces;   // (the ramp's world faces come back with the ramp's removal)
                for (int i = 0; i < back.Count; i++)
                {
                    try { mission.Scene.SetAbilityOfFaceWithIndex(back[i], true, i == back.Count - 1); } catch (Exception) { }
                }
            }
            Breaches.Clear();
            foreach (var kv in Prebuilt) kv.Value.Nav?.Remove(mission);
            Prebuilt.Clear();
            foreach (GameEntity t in Targets)
            {
                try { t.Remove(0); } catch (Exception) { }
            }
            Targets.Clear();
            Pools.Clear();
            _layer = null;
        }

        public static string Report() =>
            $"walls: {Pools.Count} pools ({Pools.Count(p => p.Breached)} breached, {StoneHits} stone hits), {Breaches.Count} runtime breaches, worst breach {WorstBreachMs:F0} ms; " +
            string.Join("; ", Pools.Where(p => p.Breached).Select(p => p.Note));
    }

    /// <summary>W4: a wall the attackers' siege engines may shoot at (a forced target: tagged attackMe). It belongs to
    /// the defenders, so their own engines never aim at it; a stone that lands near it wears the wall down
    /// (<see cref="WallBreaches"/>).</summary>
    public class WallTarget : SynchedMissionObject, ITargetable
    {
        public TargetFlags GetTargetFlags() => TargetFlags.IsStructure;

        public float GetTargetValue(List<Vec3> referencePositions) => 10f;

        public WeakGameEntity GetTargetEntity() => GameEntity;

        public Vec3 GetTargetingOffset() => new Vec3(0f, 0f, 1.5f);

        public BattleSideEnum GetSide() => BattleSideEnum.Defender;

        public Vec3 GetTargetGlobalVelocity() => Vec3.Zero;

        public bool IsDestructable() => !WallBreaches.All.Any(p => p.Breached && (p.Centre - GameEntity.GlobalPosition).Length < 6f);

        public WeakGameEntity Entity() => GameEntity;

        public (Vec3, Vec3) ComputeGlobalPhysicsBoundingBoxMinMax()
        {
            Vec3 p = GameEntity.GlobalPosition;
            return (p - new Vec3(3f, 3f, 0f), p + new Vec3(3f, 3f, 6f));
        }
    }
}
