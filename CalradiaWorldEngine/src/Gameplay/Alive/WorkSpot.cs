using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>The player taking a native AnimationPoint (the chopping block, the felling point): turned to its facing, which
    /// native waits for and never sets itself (<see cref="WorkSpotRules"/>).</summary>
    internal static class WorkSpot
    {
        /// <summary>The point's facing for this user (its user frame), 2D and unit; Vec2.Invalid when it has none.</summary>
        public static Vec2 Facing(UsableMissionObject point, Agent user)
        {
            try
            {
                WorldFrame f = point.GetUserFrameForAgent(user);
                Vec2 d = f.Rotation.f.AsVec2;
                if (d.LengthSquared > 1e-6f) return d.Normalized();
            }
            catch (Exception) { }
            try
            {
                Vec2 d = point.GameEntity.GetGlobalFrame().rotation.f.AsVec2;
                if (d.LengthSquared > 1e-6f) return d.Normalized();
            }
            catch (Exception) { }
            return Vec2.Invalid;
        }

        /// <summary>The axe hand's height (m) in the body's own frame, from the skeleton; NaN when it cannot be read.</summary>
        public static float HandHeight(Agent a)
        {
            try
            {
                MBAgentVisuals v = a.AgentVisuals;
                if (v == null || !v.IsValid()) return float.NaN;
                Skeleton sk = v.GetSkeleton();
                if (sk == null) return float.NaN;
                sbyte bone = a.Monster.MainHandItemBoneIndex;
                if (bone < 0 || bone >= sk.GetBoneCount()) return float.NaN;
                return sk.GetBoneEntitialFrameWithIndex(bone).origin.z;
            }
            catch (Exception) { return float.NaN; }
        }

        /// <summary>Whether a chop's blow lands this tick: each downswing of the hand with alive_chop_hand_blows
        /// (<see cref="WoodChopRules.SwingTracker"/>), else (or when the hand is still) the clip passing its hit point. Logs the
        /// go's source once, with the clip's length.</summary>
        /// <param name="hand">Count the hand's downswings (woodchop: alive_chop_hand_blows; felling: always, its clip rule lands one
        /// blow a 100 s pass, vc15 run 20261202_090545).</param>
        public static bool Blow(Agent me, ref float prevProgress, WoodChopRules.SwingTracker swing, float t, string who, bool hand)
        {
            float prog = me.GetCurrentActionProgress(0);
            bool byClip = WoodChopRules.BlowCrossed(prevProgress, prog, BattleSettings.AliveWoodchopHitAt);
            prevProgress = prog;
            if (!hand) return byClip;
            WoodChopRules.SwingTracker.From was = swing.Source;
            bool byHand = swing.Step(HandHeight(me), t);
            if (swing.Source != was)
            {
                float clip = -1f;
                try { ActionIndexCache act = me.GetCurrentAction(0); clip = MBActionSet.GetActionAnimationDuration(me.ActionSet, in act); } catch (Exception) { }
                Log.Info($"{who}: blows from {(swing.Source == WoodChopRules.SwingTracker.From.Hand ? (was == WoodChopRules.SwingTracker.From.Clip ? "the hand's swing (taking over from the clip's hit point)" : "the hand's swing") : "the clip's hit point (the hand did not move yet)")}: the hand moved {swing.Range:F2} m; the clip is {clip:F1} s");
            }
            return swing.Source == WoodChopRules.SwingTracker.From.Hand ? byHand
                 : swing.Source == WoodChopRules.SwingTracker.From.Clip && byClip;
        }

        /// <summary>Turns the agent's body and look to d (no turn when d is invalid).</summary>
        public static void Face(Agent agent, Vec2 d)
        {
            if (!d.IsValid || agent == null || !agent.IsActive()) return;
            agent.SetMovementDirection(in d);
            agent.LookDirection = new Vec3(d.x, d.y, 0f);
        }
    }
}
