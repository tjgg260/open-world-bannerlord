using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:treeproof -- the proof for physx_park_far_statics (Gameplay/Battle/FarStaticParking; G3 phase 1, 2026-11-09). Run
        /// as a pair: with set:physx_park_far_statics=1 (must pass) and without (the first check must fail: nothing parks). The
        /// stepped world's tree trunks (statics 0.15-1.5 m in half-width, 2-40 m tall), found by a PhysX walk in both arms:
        /// <list type="bullet">
        /// <item>far (1.5 km from the player, no agent within 900 m): every trunk is parked (eDISABLE_SIMULATION), and rays at
        /// them in the stepped world (the fixed-physics rays the arrows' traces use) hit them as often as in the other arm;</item>
        /// <item>the player put 15 m from a trunk: its simulation is back within a second;</item>
        /// <item>three real arrows at the trunk from 12 m: each stops at it (the engine's missile position, MBMissile.GetPosition);</item>
        /// <item>a man killed against the trunk (a melee blow towards it): where his ragdoll ends, against the trunk's axis (the
        /// bone reading checked on him alive first; no bones read is a failure, never a pass);</item>
        /// <item>the lever's own 0-within-R assertion: no parked actor within R of reach in any check so far.</item>
        /// </list>
        /// The far trunks' ray hits, the arrows' travel and the ragdoll are the numbers to compare between the arms.
        /// </summary>
        private IEnumerable<float> TreeProofTest()
        {
            Agent me = _world.MainAgent;
            bool parking = BattleSettings.PhysxParkFarStatics;
            var fsp = Battle.FarStaticParking.Instance;
            Record($"  far statics: parking {(parking ? "on" : "off")}, R {BattleSettings.PhysxParkFarStaticsM:F0} m; lever {(fsp?.On == true ? "running" : "not running")}; player {(me?.HasMount == true ? "mounted" : "on foot")}");
            if (me == null) { Fail("no player agent"); yield break; }
            yield return 12f;   // the start's parking done, checks running

            // a far point with trunks and no agent within 900 m
            Vec2 farAt = Vec2.Zero;
            List<(long Actor, Vec3 Lo, Vec3 Hi)> trunks = null;
            for (int k = 0; k < 8 && trunks == null; k++)
            {
                float ang = k * (float)Math.PI / 4f;
                Vec2 p = me.Position.AsVec2 + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * 1500f;
                float nearest = _world.Agents.Where(a => a.IsActive()).Select(a => a.Position.AsVec2.Distance(p)).DefaultIfEmpty(float.MaxValue).Min();
                if (nearest < 900f) continue;
                var near = Battle.PhysxStats.SteppedStaticsNear(_world, p, 250f).Where(IsTrunk).Take(6).ToList();
                if (near.Count >= 3) { trunks = near; farAt = p; }
            }
            if (trunks == null) { Fail("no place 1.5 km out with 3 trunks and no agent within 900 m"); yield break; }
            int parkedFar = trunks.Count(t => (Battle.PhysxStats.StaticActorFlags(t.Actor) & 8) != 0 && Battle.PhysxStats.StaticActorFlags(t.Actor) >= 0);
            var farRays = trunks.Select(t => TrunkRays(t.Lo, t.Hi)).ToList();
            Record($"  far: {trunks.Count} trunks round ({farAt.x:F0},{farAt.y:F0}), {farAt.Distance(me.Position.AsVec2):F0} m from the player; parked {parkedFar}/{trunks.Count}; " +
                   $"stepped-world rays hitting the trunk: {string.Join(", ", farRays.Select(h => $"{h}/8"))} (in all {farRays.Sum()}/{trunks.Count * 8})");
            Check(parkedFar == trunks.Count, $"far from everyone every trunk is parked ({parkedFar}/{trunks.Count})");
            Check(farRays.Sum() > 0, $"the far trunks still answer stepped-world rays ({farRays.Sum()}/{trunks.Count * 8}; the same count in the other arm is the check)");

            // the player put 15 m from the first trunk
            var t0 = trunks[0];
            Vec3 c = (t0.Lo + t0.Hi) * 0.5f;
            float rad = Math.Min(t0.Hi.x - t0.Lo.x, t0.Hi.y - t0.Lo.y) * 0.5f;
            Vec2 toMe = (me.Position.AsVec2 - c.AsVec2).LengthSquared > 0.01f ? (me.Position.AsVec2 - c.AsVec2).Normalized() : new Vec2(1f, 0f);
            Vec2 standXY = c.AsVec2 + toMe * 15f;
            me.TeleportToPosition(new Vec3(standXY.x, standXY.y, _world.Scene.GetTerrainHeight(standXY, true) + 0.2f));
            double arrived = _world.CurrentTime;
            float back = -1f;
            for (int i = 0; i < 40; i++)
            {
                yield return 0.1f;
                int f = Battle.PhysxStats.StaticActorFlags(t0.Actor);
                if (f >= 0 && (f & 8) == 0) { back = (float)(_world.CurrentTime - arrived); break; }
            }
            Record($"  near: the player 15 m from the trunk at ({c.x:F0},{c.y:F0}) (half-width {rad:F2} m, {t0.Hi.z - t0.Lo.z:F0} m tall); simulation {(back < 0 ? "not back within 4 s" : $"back {back:F1} s after arrival")}; rays {TrunkRays(t0.Lo, t0.Hi)}/8");
            Check(back >= 0f && back <= 1.0f, $"the trunk's simulation is back within a second of the player arriving 15 m away ({(back < 0 ? "not back" : $"{back:F1} s")})");

            // three real arrows at the trunk from 12 m, 1.5 m above the ground, along a line the stepped world's ray finds clear to
            // the trunk (tried round the trunk in 8 directions; the 11-09 shots from the trunk box's foot met the ground ~3 m out)
            float groundC = _world.Scene.GetTerrainHeight(c.AsVec2, true);
            float zAim = Math.Max(t0.Lo.z + 0.5f, Math.Min(groundC + 1.5f, t0.Hi.z - 0.3f));
            var aim = new Vec3(c.x, c.y, zAim);
            Vec2 shotDir = toMe;
            Vec3 shotFrom = Vec3.Zero;
            float clearAt = -1f;
            float baseAng = (float)Math.Atan2(toMe.y, toMe.x);
            for (int k = 0; k < 8 && clearAt < 0f; k++)
            {
                float ang = baseAng + k * (float)Math.PI / 4f;
                var d2 = new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang));
                Vec2 fXY = c.AsVec2 + d2 * 12f;
                var f3 = new Vec3(fXY.x, fXY.y, Math.Max(_world.Scene.GetTerrainHeight(fXY, true) + 1.5f, zAim));
                float toAx = (aim - f3).Length;
                Vec3 dn = (aim - f3).NormalizedCopy();
                if (_world.Scene.RayCastForClosestEntityOrTerrainFixedPhysics(f3, aim + dn * (rad + 1f), out float hd, out WeakGameEntity _, 0.01f) &&
                    hd >= toAx - rad - 0.5f && hd <= toAx + 0.3f) { shotDir = d2; shotFrom = f3; clearAt = hd; }
            }
            if (clearAt < 0f)
            {
                Record("  arrows: no line clear to the trunk from 12 m in 8 directions (the stepped world's ray meets something else first)");
                Check(false, "a clear line to the trunk for the arrows");
            }
            else
            {
                // the player behind the shooting point (15 m out on that side: the trunk stays within reach)
                Vec2 behind = c.AsVec2 + shotDir * 15f;
                me.TeleportToPosition(new Vec3(behind.x, behind.y, _world.Scene.GetTerrainHeight(behind, true) + 0.2f));
                yield return 1f;
                int f8 = Battle.PhysxStats.StaticActorFlags(t0.Actor);
                int stopped = 0;
                var shots = new List<string>();
                for (int k = 0; k < 3; k++)
                {
                    Vec3 from = shotFrom + new Vec3(0f, 0f, 0.1f * (k - 1));
                    Vec3 dir = (aim - from).NormalizedCopy();
                    var stuckBefore = new HashSet<SpawnedItemEntity>(_world.ActiveMissionObjects.FindAllWithType<SpawnedItemEntity>());
                    int before = _world.MissilesList.Count;
                    ShootArrow(me, from, dir);
                    Mission.Missile msl = _world.MissilesList.Count > before ? _world.MissilesList[_world.MissilesList.Count - 1] : null;
                    // the engine's own missile position (MBMissile.GetPosition); the missile's GameEntity does not follow it
                    Vec3 last = from;
                    double tLast = _world.CurrentTime;
                    int reads = 0, frames = 0;
                    for (; frames < 120 && msl != null && _world.MissilesList.Contains(msl); frames++)
                    {
                        Vec3 p = msl.GetPosition();
                        if (p.IsValid && (p - from).Length < 500f) { last = p; tLast = _world.CurrentTime; reads++; }
                        yield return 0f;
                    }
                    double tGone = _world.CurrentTime;
                    float travelled = (last - from).Length;
                    bool flying = msl != null && _world.MissilesList.Contains(msl);
                    // where it stuck: the new stuck-missile item nearest the shot line (its distance along the line from the bow)
                    yield return 0f; yield return 0f;
                    float stuckAt = float.NaN, stuckOff = float.NaN;
                    foreach (var sie in _world.ActiveMissionObjects.FindAllWithType<SpawnedItemEntity>())
                    {
                        if (stuckBefore.Contains(sie) || !sie.IsStuckMissile()) continue;
                        Vec3 q = sie.GameEntity.GlobalPosition - from;
                        float along = Vec3.DotProduct(q, dir), off = (q - dir * along).Length;
                        if (off < 2f && (float.IsNaN(stuckOff) || off < stuckOff)) { stuckAt = along; stuckOff = off; }
                    }
                    // at the trunk: gone from the list; stuck within an arrow's length of the surface the ray found, or (no stuck
                    // item) the gap from its last read to that surface no more than it flies in the time to the frame it was gone
                    float reach = 70f * (float)(tGone - tLast) + 0.5f;
                    bool atTrunk = msl != null && reads > 0 && !flying &&
                                   (!float.IsNaN(stuckAt) ? stuckAt >= clearAt - 1.2f && stuckAt <= clearAt + 0.6f
                                                          : travelled <= clearAt + 0.5f && clearAt - travelled <= reach);
                    if (atTrunk) stopped++;
                    shots.Add(msl == null ? "no missile" :
                              $"{(float.IsNaN(stuckAt) ? "no stuck arrow found" : $"stuck {stuckAt:F1} m ({stuckOff:F2} m off the line)")}, last read {travelled:F1} m, flies {reach:F1} m to the next frame " +
                              $"(surface {clearAt:F1}; {reads} reads in {frames} frames{(flying ? ", still flying" : "")})");
                    yield return 0.5f;
                }
                Record($"  arrows at the trunk from 12 m (direction {Math.Round((Math.Atan2(shotDir.y, shotDir.x) - baseAng) * 180 / Math.PI)} deg from the player's side; the trunk's flags {f8}): {string.Join("; ", shots)}");
                Check(stopped == 3, $"every arrow at the trunk stops at its surface ({stopped}/3)");
            }

            // a man killed against the trunk, on the arrows' line: the trunk's real surface there is the point the clear ray found
            // (the trunk's collision is narrow and off its box's centre: rays from beside the box at its centre can miss it)
            var troop = TaleWorlds.CampaignSystem.CharacterObject.All.FirstOrDefault(ch => !ch.IsHero && ch.StringId.Contains("looter"))
                        ?? TaleWorlds.CampaignSystem.CharacterObject.All.FirstOrDefault(ch => !ch.IsHero);
            Vec3 lineDir = clearAt >= 0f ? (aim - shotFrom).NormalizedCopy() : Vec3.Zero;
            Vec2 dirH = clearAt >= 0f ? new Vec2(lineDir.x, lineDir.y).Normalized() : -toMe;
            Vec2 sXY = clearAt >= 0f ? (shotFrom + lineDir * clearAt).AsVec2 : c.AsVec2;   // the surface point, in the ground plane
            Vec2 vXY = sXY - dirH * 0.9f;
            var vAt = new Vec3(vXY.x, vXY.y, _world.Scene.GetTerrainHeight(vXY, true));
            Vec2 facing = dirH;
            Agent victim = troop == null || clearAt < 0f ? null : _world.SpawnAgent(new AgentBuildData(troop).TroopOrigin(new TaleWorlds.CampaignSystem.AgentOrigins.SimpleAgentOrigin(troop))
                .InitialPosition(in vAt).InitialDirection(in facing).NoHorses(true).Controller(AgentControllerType.None));
            if (victim == null)
            {
                Record($"  ragdoll: {(clearAt < 0f ? "no surface point (no clear line)" : "no troop to spawn")} -- not tested");
                Check(false, "the ragdoll step ran");
            }
            else
            {
                yield return 0.5f;
                // depth of a point past the surface along the push, and its distance off the line
                float Along(Vec3 p) => Vec2.DotProduct(p.AsVec2 - sXY, dirH);
                float Lateral(Vec3 p) { Vec2 d = p.AsVec2 - sXY; float a = Vec2.DotProduct(d, dirH); return (d - dirH * a).Length; }
                // the reading itself first: a live man's bones must come back, round where he stands
                var alive = RagdollPoints(victim, out string aliveNote);
                float aliveSpread = alive.Count > 0 ? alive.Max(p => p.AsVec2.Distance(vAt.AsVec2)) : float.NaN;
                Record($"  ragdoll: {alive.Count} bones read on the live man ({aliveNote}); furthest {aliveSpread:F2} m from where he stands");
                Check(alive.Count > 0 && aliveSpread < 2.5f, $"the bone reading works on the live man ({alive.Count} bones, furthest {aliveSpread:F2} m)");
                Vec3 push = new Vec3(dirH.x, dirH.y, 0f);
                var blow = new Blow(me.Index);
                blow.DamageType = DamageTypes.Blunt;
                blow.BoneIndex = victim.Monster.HeadLookDirectionBoneIndex;
                blow.VictimBodyPart = BoneBodyPartType.Chest;
                blow.BaseMagnitude = 300f;
                blow.GlobalPosition = victim.Position + new Vec3(0f, 0f, 1.2f);
                blow.WeaponRecord.FillAsMeleeBlow(null, null, -1, -1);
                blow.SwingDirection = push;
                blow.Direction = push;
                blow.InflictedDamage = 500;
                blow.DamageCalculated = true;
                blow.BlowFlag |= BlowFlags.KnockBack;
                // the stepped world's dynamics round the man before the blow (the ragdoll's bodies are the new ones after it)
                var dynBefore = new List<Vec3>();
                Battle.PhysxStats.DynamicPositions(_world, dynBefore);
                int nearBefore = dynBefore.Count(p => p.AsVec2.Distance(vAt.AsVec2) < 4f);
                double blowAt = _world.CurrentTime;
                victim.Die(blow);
                // every frame for 3 s: the bones (until the visuals go) and the stepped world's dynamics near the trunk
                List<Vec3> pts = new List<Vec3>();
                string deadNote = "", goneNote = "";
                float bonesT = -1f, dynReach = float.MaxValue, dynDeep = float.MinValue, dynCom = float.NaN;
                int dynFrames = 0, dynMax = 0;
                var dyn = new List<Vec3>();
                while (_world.CurrentTime - blowAt < 3.0)
                {
                    yield return 0f;
                    var now = RagdollPoints(victim, out string note);
                    if (now.Count > 0) { pts = now; deadNote = note; bonesT = (float)(_world.CurrentTime - blowAt); }
                    else if (goneNote == "") goneNote = $"{note} from +{_world.CurrentTime - blowAt:F2} s";
                    dyn.Clear();
                    if (Battle.PhysxStats.DynamicPositions(_world, dyn))
                    {
                        var near = dyn.Where(p => p.AsVec2.Distance(vAt.AsVec2) < 4f).ToList();
                        if (near.Count > nearBefore)
                        {
                            dynFrames++; dynMax = Math.Max(dynMax, near.Count - nearBefore);
                            var body = near.Where(p => p.z >= vAt.z - 0.5f && p.z <= vAt.z + 2.5f).ToList();
                            foreach (var p in body)
                            {
                                dynReach = Math.Min(dynReach, p.AsVec2.Distance(sXY));
                                if (Lateral(p) <= 0.35f) dynDeep = Math.Max(dynDeep, Along(p));
                            }
                            if (body.Count > 0) dynCom = body.Average(p => Along(p));
                        }
                    }
                }
                // the bones (last read): how close to the surface point, the deepest past it in the trunk's shadow (within 0.35 m of
                // the line), and their centre's depth (the torso cannot pass a trunk that collides)
                float reach = pts.Count > 0 ? pts.Min(p => p.AsVec2.Distance(sXY)) : float.NaN;
                float deep = pts.Count > 0 ? pts.Where(p => Lateral(p) <= 0.35f).Select(Along).DefaultIfEmpty(float.MinValue).Max() : float.NaN;
                float com = pts.Count > 0 ? pts.Average(p => Along(p)) : float.NaN;
                Record($"  ragdoll: a {troop.Name} killed 0.9 m before the trunk's surface on the arrows' line, pushed at it: bones last read +{bonesT:F2} s after the blow ({pts.Count}; {deadNote}{(goneNote != "" ? "; then " + goneNote : "")}); " +
                       $"closest bone {reach:F2} m from the surface point; deepest bone in its shadow {(deep == float.MinValue ? "none" : deep.ToString("F2"))} m past it; the bones' centre {com:F2} m past it");
                Record($"  ragdoll bodies (the stepped world's new dynamics within 4 m): seen in {dynFrames} frames, up to {dynMax}; closest {(dynFrames > 0 ? dynReach.ToString("F2") : "-")} m from the surface point, " +
                       $"deepest in its shadow {(dynDeep == float.MinValue ? "none" : dynDeep.ToString("F2"))} m past it; their centre at the last frame {dynCom:F2} m past it");
                // collided: it reached the trunk (a bone or body within 1 m of the surface point), nothing in the trunk's shadow more
                // than 0.5 m past its surface (a forward fall through it would put the head ~0.7 m past), its centre not past it
                bool bonesOk = pts.Count > 0 && bonesT >= 0.5f && reach <= 1.0f && deep <= 0.5f && com <= 0.3f;
                bool bodiesOk = dynFrames > 0 && dynReach <= 1.0f && dynDeep <= 0.5f && !(dynCom > 0.3f);
                Check((pts.Count > 0 || dynFrames > 0) && (pts.Count == 0 || bonesOk) && (dynFrames == 0 || bodiesOk),
                      $"the ragdoll stops at the trunk (bones {pts.Count} at +{bonesT:F2} s, closest {reach:F2} m, deepest {(deep == float.MinValue ? "none" : deep.ToString("F2"))}, centre {com:F2} m past the surface; " +
                      $"bodies {dynFrames} frames, closest {(dynFrames > 0 ? dynReach.ToString("F2") : "-")} m, deepest {(dynDeep == float.MinValue ? "none" : dynDeep.ToString("F2"))}, centre {dynCom:F2} m)");
            }
            // (no horse step: agents collide in the variable-rate world, scene+0x590, which the lever never touches -- its touch
            // guard requires the stepped scene -- and the 11-09 pair showed the scripted ride never moved the horse anyway)

            // the lever's assertion
            fsp = Battle.FarStaticParking.Instance;
            if (fsp != null && fsp.On)
            {
                Record($"  assertion: {fsp.AssertFails} parked actors found within R of reach in {fsp.AssertChecks} checks; {fsp.ParkedCount} parked now");
                Check(fsp.AssertFails == 0, $"no parked actor was ever within R of reach ({fsp.AssertFails} in {fsp.AssertChecks} checks)");
            }
        }

        /// <summary>A stepped-world static shaped like a tree trunk: 0.15-1.5 m in half-width, 2-40 m tall.</summary>
        private static bool IsTrunk((long Actor, Vec3 Lo, Vec3 Hi) t)
        {
            float hx = (t.Hi.x - t.Lo.x) * 0.5f, hy = (t.Hi.y - t.Lo.y) * 0.5f, h = t.Hi.z - t.Lo.z;
            return hx >= 0.15f && hx <= 1.5f && hy >= 0.15f && hy <= 1.5f && h >= 2f && h <= 40f;
        }

        /// <summary>8 level rays at the trunk's axis from 6 m out, 1.5 m above its foot, in the stepped world: how many stop inside
        /// its box.</summary>
        private int TrunkRays(Vec3 lo, Vec3 hi)
        {
            Vec3 c = (lo + hi) * 0.5f;
            float z = Math.Min(lo.z + 1.5f, hi.z - 0.3f), half = Math.Max(hi.x - lo.x, hi.y - lo.y) * 0.5f;
            int hits = 0;
            for (int k = 0; k < 8; k++)
            {
                float a = k * (float)Math.PI / 4f;
                var d = new Vec3((float)Math.Cos(a), (float)Math.Sin(a), 0f);
                Vec3 at = new Vec3(c.x, c.y, z), from = at + d * 6f, to = at - d * 6f;
                if (_world.Scene.RayCastForClosestEntityOrTerrainFixedPhysics(from, to, out float dist, out WeakGameEntity _, 0.01f) && dist >= 6f - half - 0.3f && dist <= 6f + 0.3f) hits++;
            }
            return hits;
        }

        /// <summary>An agent's bones in the world (its skeleton's entitial frames through its visuals' frame); <paramref name="note"/>
        /// says how they were read, or why none were.</summary>
        private static List<Vec3> RagdollPoints(Agent a, out string note)
        {
            var list = new List<Vec3>();
            note = "";
            try
            {
                MBAgentVisuals v = a.AgentVisuals;
                if (v == null) { note = "no visuals"; return list; }
                if (!v.IsValid()) { note = "visuals not valid"; return list; }
                MatrixFrame g = v.GetGlobalFrame();
                Skeleton sk = v.GetSkeleton();
                string from = "visuals' skeleton";
                if (sk == null) { sk = v.GetEntity()?.Skeleton; from = "the visuals entity's skeleton"; }
                if (sk == null) { note = "no skeleton on the visuals or their entity"; return list; }
                int n = sk.GetBoneCount();
                if (n <= 0) { note = "skeleton with 0 bones"; return list; }
                sk.ForceUpdateBoneFrames();
                for (sbyte i = 0; i < n && i < 120; i++) list.Add(g.TransformToParent(sk.GetBoneEntitialFrameWithIndex(i).origin));
                int read = list.Count;
                list.RemoveAll(p => !p.IsValid || p.Length > 1e6f);
                note = $"{from}, {n} bones{(list.Count < read ? $", {read - list.Count} not valid" : "")}";
            }
            catch (Exception e) { note = $"{e.GetType().Name}: {e.Message}"; }
            return list;
        }
    }
}
