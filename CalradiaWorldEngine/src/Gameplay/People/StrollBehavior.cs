using System;
using SandBox.Missions.AgentBehaviors;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.People
{
    /// <summary>
    /// A stroll for the outdoor cast with no place of its own (townsfolk, the garrison's off-duty soldiers) while native's
    /// walking finds no free point: natively the scene has a common place for nearly everyone, here the thinned index
    /// (UsablePoints.CommonPlaces) runs out and the rest stood at their spawn spots in bunches (playtest 2026-10-21,
    /// Epicrotea: three townsfolk, four soldiers, a man holding a rug). A native AgentBehavior in the daily group, so
    /// native's own Think weighs it against walking: always when walking has nothing, a third as often as walking when it
    /// has. Legs of 8-35 m on the navmesh within 60 m of the person's spot, a pause of 4-12 s between them.
    /// </summary>
    /// <summary>An errand a person is sent on (curfew guards to the gate): in his daily group, chosen by native's Think when the
    /// errand is set (availability 100) and given up for his usual behaviours after a while or a pause at the place.</summary>
    public sealed class ErrandBehavior : AgentBehavior
    {
        public Vec3 Target = Vec3.Invalid;
        public float Until;
        private bool _set;
        private float _reachedAt = -1f;

        public ErrandBehavior(AgentBehaviorGroup behaviorGroup) : base(behaviorGroup) { CheckTime = 4f; }

        public override float GetAvailability(bool isSimulation) => Target.IsValid ? 100f : 0f;

        protected override void OnActivate()
        {
            Navigator.ClearTarget();
            _set = false;
            _reachedAt = -1f;
        }

        protected override void OnDeactivate()
        {
            Navigator.ClearTarget();
        }

        public override void Tick(float dt, bool isSimulation)
        {
            if (isSimulation || !Target.IsValid || OwnerAgent == null || !OwnerAgent.IsActive()) return;
            float now = Mission.CurrentTime;
            bool there = (OwnerAgent.Position.AsVec2 - Target.AsVec2).Length < 2f;
            if (there && _reachedAt < 0f) _reachedAt = now;
            if (now > Until || (_reachedAt >= 0f && now - _reachedAt > 14f))
            {
                // (Not removed here: the group is iterating its behaviours. With no target the availability is 0, and the group
                // thinks again at once: his usual behaviour takes over.)
                Target = Vec3.Invalid;
                BehaviorGroup.ForceThink(0.2f);
                return;
            }
            if (!_set)
            {
                _set = true;
                var wp = new WorldPosition(Mission.Scene, Target);
                Navigator.SetTargetFrame(wp, (Target.AsVec2 - OwnerAgent.Position.AsVec2).RotationInRadians, 1f, -10f, Agent.AIScriptedFrameFlags.DoNotRun);
            }
        }

        public override string GetDebugInfo() => "Errand";
    }

    public sealed class StrollBehavior : AgentBehavior
    {
        private const float Leg = 35f, MinLeg = 8f, Tether = 60f, Reached = 1.5f, StuckAfter = 10f;

        public Vec3 Home = Vec3.Invalid;
        private Vec3 _target = Vec3.Invalid;
        private float _waitUntil;
        private Vec3 _lastAt;
        private float _lastMoved;

        public StrollBehavior(AgentBehaviorGroup behaviorGroup) : base(behaviorGroup)
        {
            CheckTime = 20f + MBRandom.RandomFloat * 20f;
        }

        /// <summary>Strolls begun (all visits).</summary>
        public static int Legs { get; private set; }

        public override float GetAvailability(bool isSimulation)
        {
            if (isSimulation) return 0f;   // native's opening placement puts people on points, not on the way somewhere
            WalkingBehavior walking = BehaviorGroup.GetBehavior<WalkingBehavior>();
            return walking == null || walking.GetAvailability(false) <= 0f ? 1f : 0.35f;
        }

        protected override void OnActivate()
        {
            Navigator.ClearTarget();
            _target = Vec3.Invalid;
            _waitUntil = Mission.CurrentTime + 1f + MBRandom.RandomFloat * 3f;
        }

        protected override void OnDeactivate()
        {
            Navigator.ClearTarget();
            _target = Vec3.Invalid;
        }

        public override void Tick(float dt, bool isSimulation)
        {
            if (isSimulation || OwnerAgent == null || !OwnerAgent.IsActive()) return;
            float now = Mission.CurrentTime;
            Vec3 at = OwnerAgent.Position;
            if (_target.IsValid)
            {
                if ((at - _lastAt).LengthSquared > 0.25f) { _lastAt = at; _lastMoved = now; }
                bool there = (at.AsVec2 - _target.AsVec2).LengthSquared < Reached * Reached;
                if (!there && now - _lastMoved < StuckAfter) return;
                _target = Vec3.Invalid;
                Navigator.ClearTarget();
                _waitUntil = now + 4f + MBRandom.RandomFloat * 8f;
                return;
            }
            if (now < _waitUntil) return;
            if (!Pick(at, out Vec3 to)) { _waitUntil = now + 2f; return; }
            _target = to;
            _lastAt = at;
            _lastMoved = now;
            var wp = new WorldPosition(Mission.Scene, to);
            Navigator.SetTargetFrame(wp, (to.AsVec2 - at.AsVec2).RotationInRadians, 1f, -10f, Agent.AIScriptedFrameFlags.DoNotRun);
            Legs++;
        }

        /// <summary>A point on the navmesh a leg's length away, the path there not much longer than the line (no strolls
        /// round a block, none onto a roof or a wall walk), kept within Tether of home.</summary>
        private bool Pick(Vec3 at, out Vec3 to)
        {
            Scene scene = Mission.Scene;
            Vec2 from = at.AsVec2;
            bool far = Home.IsValid && (from - Home.AsVec2).LengthSquared > Tether * Tether;
            for (int i = 0; i < 4; i++)
            {
                float ang = MBRandom.RandomFloat * MathF.PI * 2f, len = MinLeg + MBRandom.RandomFloat * (Leg - MinLeg);
                Vec2 p = from + new Vec2(MathF.Cos(ang), MathF.Sin(ang)) * len;
                // Too far from his spot: the leg heads back towards it.
                if (far) p = from + (Home.AsVec2 - from).Normalized() * len;
                if (Home.IsValid && (p - Home.AsVec2).LengthSquared > Tether * Tether && !far) continue;
                if (!Ambush.Hiding.OnNavmesh(scene, p, out Vec3 q) || Math.Abs(q.z - at.z) > 4f) continue;
                var a = new WorldPosition(scene, at);
                var b = new WorldPosition(scene, q);
                if (!scene.GetPathDistanceBetweenPositions(ref a, ref b, 0.3f, out float d) || d <= 0f || d > (q.AsVec2 - from).Length * 1.8f + 5f) continue;
                to = q;
                return true;
            }
            to = Vec3.Invalid;
            return false;
        }

        public override string GetDebugInfo() => _target.IsValid ? "Stroll (walking)" : "Stroll (pause)";
    }
}
