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
        /// play:moversail -- the proof for physx_park_movers (Gameplay/Battle/MoverBodies; G3 2026-11-08). Run as a pair: with
        /// set:physx_park_movers=1 (must pass) and without (the first check must fail: nothing parks). A cwe_wild windmill fan
        /// (native WindMill, with a static body) and the floating buckets (WaveFloater):
        /// <list type="bullet">
        /// <item>far from the player: rays through the turning sail in the stepped world (fixed-physics rays) miss while parked
        /// (and the agents' world is reported too);</item>
        /// <item>the mounted player put 40 m from the windmill: the sail's body answers rays again within a second;</item>
        /// <item>three real arrows at the sail's hub from 15 m: each stops at the sail, none flies through;</item>
        /// <item>a horse driven through a mover within its reach (a sail's low tip or a bucket in shallow water): its closest
        /// approach, to compare between the arms. Said plainly when no mover is within a horse's reach.</item>
        /// </list>
        /// </summary>
        private IEnumerable<float> MoverSailTest()
        {
            Agent me = _world.MainAgent;
            bool parking = BattleSettings.PhysxParkMovers;
            Record($"  mover bodies: parking {(parking ? "on" : "off")}, R {BattleSettings.PhysxParkMoversM:F0} m; player {(me?.HasMount == true ? "mounted" : "on foot")}");
            if (me == null) { Fail("no player agent"); yield break; }
            yield return 12f;   // every mover ticks (and registers) and the first parking checks run
            var movers = FindMovers();
            GameEntity fan = movers.Where(m => m.Class == "WindMill").OrderBy(m => (m.E.GlobalPosition - me.Position).LengthSquared).Select(m => m.E).FirstOrDefault();
            if (fan == null) { Fail($"no windmill with a body found ({movers.Count} movers)"); yield break; }
            Vec3 lo = fan.GlobalBoxMin, hi = fan.GlobalBoxMax, c = (lo + hi) * 0.5f;
            float ground = _world.Scene.GetTerrainHeight(c.AsVec2, true);
            Record($"  windmill fan '{fan.Name}' at ({c.x:F0},{c.y:F0},{c.z:F0}), {(c - me.Position).Length:F0} m from the player; box {hi.x - lo.x:F1} x {hi.y - lo.y:F1} x {hi.z - lo.z:F1} m, " +
                   $"lowest point {lo.z - ground:F1} m above the ground; {movers.Count} movers with bodies in the scene ({movers.Count(m => m.Class == "WindMill")} WindMill, {movers.Count(m => m.Class == "WaveFloater")} WaveFloater)");
            var mb = Battle.MoverBodies.Instance;
            bool parkedNow = mb != null && mb.On && mb.Movers.Any(m => m.Parked && SameEntity(m.Entity, fan));
            (int fixedHits, int agentHits, Vec2 bestDir) = RaysAt(fan, c, lo, hi);
            Record($"  far: rays through the sail hit it {fixedHits}/40 in the stepped world, {agentHits}/40 in the agents' world; MoverBodies says {(parkedNow ? "parked" : "not parked")}");
            Check(parkedNow && fixedHits == 0, $"far from everyone the sail's stepped-world body is parked (MoverBodies {(parkedNow ? "parked" : "not parked")}, stepped-world ray hits {fixedHits}/40)");

            // the mounted player put 40 m from the windmill, on the ground
            Vec2 d = bestDir.LengthSquared > 0.01f ? bestDir.Normalized() : new Vec2(1f, 0f);
            Vec2 standXY = c.AsVec2 - d * 40f;
            var stand = new Vec3(standXY.x, standXY.y, _world.Scene.GetTerrainHeight(standXY, true) + 0.2f);
            me.TeleportToPosition(stand);
            double arrived = _world.CurrentTime;
            float back = -1f;
            for (int i = 0; i < 40; i++)
            {
                yield return 0.1f;
                if (RaysAt(fan, c, lo, hi).Fixed > 0) { back = (float)(_world.CurrentTime - arrived); break; }
            }
            var after = RaysAt(fan, c, lo, hi);
            Record($"  near (player {(fan.GlobalPosition - me.Position).Length:F0} m away): stepped-world rays hit {after.Fixed}/40, agents' world {after.Agent}/40; body answered {(back < 0 ? "never within 4 s" : $"{back:F1} s after arrival")}");
            Check(back >= 0f && back <= 1.0f, $"the sail's body is back within a second of the player arriving 40 m away ({(back < 0 ? "not back" : $"{back:F1} s")})");

            // three real arrows at the hub from 15 m
            int stopped = 0;
            var shots = new List<string>();
            for (int k = 0; k < 3; k++)
            {
                Vec3 from = new Vec3(c.x - d.x * 15f, c.y - d.y * 15f, c.z);
                Vec3 dir = (c - from).NormalizedCopy();
                int before = _world.MissilesList.Count;
                ShootArrow(me, from, dir);
                Mission.Missile msl = _world.MissilesList.Count > before ? _world.MissilesList[_world.MissilesList.Count - 1] : null;
                Vec3 last = from;
                for (int f = 0; f < 120 && msl != null && _world.MissilesList.Contains(msl); f++)
                {
                    object ent = msl.Entity;   // (a GameEntity or a WeakGameEntity, depending on the game version)
                    if (ent is GameEntity ge) last = ge.GlobalPosition;
                    else if (ent is WeakGameEntity we && we.IsValid) last = we.GlobalPosition;
                    yield return 0f;
                }
                float travelled = (last - from).Length, toHub = (c - from).Length;
                bool atSail = travelled < toHub + 2f;
                if (atSail) stopped++;
                shots.Add($"{travelled:F1} m of {toHub:F1} to the hub");
                yield return 0.5f;
            }
            Record($"  arrows at the hub from 15 m: {string.Join("; ", shots)}");
            Check(stopped == 3, $"every arrow at the turning sail stops at it ({stopped}/3)");

            // a horse through a mover within its reach, if there is one
            var reachable = movers.Select(mv => (mv.E, mv.Class, Low: mv.E.GlobalBoxMin.z - _world.Scene.GetTerrainHeight(((mv.E.GlobalBoxMin + mv.E.GlobalBoxMax) * 0.5f).AsVec2, true)))
                                  .Where(x => x.Low < 2.2f).OrderBy(x => (x.E.GlobalPosition - me.Position).LengthSquared).ToList();
            if (reachable.Count == 0)
            {
                float fanLow = lo.z - ground;
                float bucketLow = movers.Where(m => m.Class == "WaveFloater").Select(m => m.E.GlobalBoxMin.z - _world.Scene.GetTerrainHeight(m.E.GlobalPosition.AsVec2, true)).DefaultIfEmpty(float.NaN).Min();
                Record($"  horse: no mover within a horse's reach (the fan's lowest point {fanLow:F1} m above the ground; the nearest bucket {bucketLow:F1} m above the ground under it) -- not tested");
                yield break;
            }
            GameEntity target = reachable[0].E;
            Vec3 tc = (target.GlobalBoxMin + target.GlobalBoxMax) * 0.5f;
            Vec2 side = (tc.AsVec2 - me.Position.AsVec2).Normalized();
            Vec2 startXY = tc.AsVec2 - side * 8f, endXY = tc.AsVec2 + side * 6f;
            me.TeleportToPosition(new Vec3(startXY.x, startXY.y, _world.Scene.GetTerrainHeight(startXY, true) + 0.2f));
            yield return 1.5f;   // (the body comes back: the player is within R)
            me.Controller = AgentControllerType.AI;
            var wp = new WorldPosition(_world.Scene, new Vec3(endXY.x, endXY.y, _world.Scene.GetTerrainHeight(endXY, true)));
            me.SetScriptedPosition(ref wp, false);
            float closest = float.MaxValue;
            for (int i = 0; i < 60; i++)
            {
                yield return 0.1f;
                closest = Math.Min(closest, (me.Position.AsVec2 - tc.AsVec2).Length);
            }
            me.DisableScriptedMovement();
            me.Controller = AgentControllerType.Player;
            float half = Math.Min(target.GlobalBoxMax.x - target.GlobalBoxMin.x, target.GlobalBoxMax.y - target.GlobalBoxMin.y) * 0.5f;
            Record($"  horse: driven through '{target.Name}' ({reachable[0].Class}, lowest point {reachable[0].Low:F1} m above the ground, half-width {half:F1} m): " +
                   $"closest approach {closest:F1} m to its centre, ended {(me.Position.AsVec2 - endXY).Length:F1} m short of the far side");
        }

        private List<(GameEntity E, string Class)> FindMovers()
        {
            var list = new List<(GameEntity, string)>();
            var roots = new List<GameEntity>();
            _world.Scene.GetEntities(ref roots);
            var stack = new Stack<GameEntity>(roots);
            var seen = new HashSet<UIntPtr>();
            while (stack.Count > 0)
            {
                GameEntity e = stack.Pop();
                if (e == null || !seen.Add(e.Pointer)) continue;
                foreach (ScriptComponentBehavior s in e.GetScriptComponents())
                {
                    string n = s?.GetType().Name;
                    if ((n == "WindMill" || n == "WaveFloater") && e.HasPhysicsBody()) { list.Add((e, n)); break; }
                }
                foreach (GameEntity ch in e.GetChildren()) stack.Push(ch);
            }
            return list;
        }

        private static bool SameEntity(GameEntity a, GameEntity b) => a != null && b != null && a.Pointer == b.Pointer;

        /// <summary>40 rays through the box from 25 m out (8 directions x 5 points): hits on the entity in the stepped world
        /// (fixed-physics rays) and in the agents' world, and the direction with the most stepped-world hits.</summary>
        private (int Fixed, int Agent, Vec2 BestDir) RaysAt(GameEntity e, Vec3 c, Vec3 lo, Vec3 hi)
        {
            int fx = 0, ag = 0, best = -1;
            Vec2 bestDir = Vec2.Zero;
            Vec3 half = (hi - lo) * 0.5f;
            for (int k = 0; k < 8; k++)
            {
                float a = k * (float)Math.PI / 4f;
                var dir = new Vec2((float)Math.Cos(a), (float)Math.Sin(a));
                int here = 0;
                for (int p = 0; p < 5; p++)
                {
                    Vec3 aim = c + new Vec3(0f, 0f, (p - 2) * half.z * 0.3f) + new Vec3(-dir.y, dir.x, 0f) * ((p % 2 == 0 ? 1 : -1) * Math.Min(half.x, half.y) * 0.2f * (p == 2 ? 0 : 1));
                    Vec3 from = aim - new Vec3(dir.x, dir.y, 0f) * 25f, to = aim + new Vec3(dir.x, dir.y, 0f) * 25f;
                    if (_world.Scene.RayCastForClosestEntityOrTerrainFixedPhysics(from, to, out float _, out WeakGameEntity h1, 0.05f) && IsOf(h1, e)) { fx++; here++; }
                    if (_world.Scene.RayCastForClosestEntityOrTerrain(from, to, out float _, out WeakGameEntity h2, 0.05f, BodyFlags.None) && IsOf(h2, e)) ag++;
                }
                if (here > best) { best = here; bestDir = dir; }
            }
            return (fx, ag, bestDir);
        }

        /// <summary>The hit is the entity or one of its children (by name and place: wrappers differ).</summary>
        private static bool IsOf(WeakGameEntity hit, GameEntity e)
        {
            for (WeakGameEntity w = hit; w.IsValid; w = w.Parent)
                if (w.Name == e.Name && (w.GlobalPosition - e.GlobalPosition).LengthSquared < 0.25f) return true;
            return false;
        }
    }
}
