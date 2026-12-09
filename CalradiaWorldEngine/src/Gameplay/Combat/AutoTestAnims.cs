using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// "play:anims" (AutoTestPlay): our combat clips (CombatAnims) against native's.
    /// <list type="number">
    /// <item>native's own clips the new ones are timed against (the shield bash, the kick, the unarmed and shield walks,
    /// the staggers): length, root motion and clip name in the player's action set, recorded;</item>
    /// <item>before the editor import (our action XMLs not yet in ModuleData) the test says so and passes: nothing of ours
    /// is played, and nothing changes;</item>
    /// <item>after it: each clip is in the warrior set at the length it was made, plays on a soldier by the player (the
    /// punch on channel 1, the dodges on channel 0, progress runs), the dodge's root motion moves him, and the limp set
    /// goes on and comes off again.</item>
    /// </list>
    /// </summary>
    public sealed class AutoTestAnims
    {
        private readonly Mission _world;
        private readonly Action<bool, string> _check;
        private readonly Action<string> _record;
        private readonly Action _goHome;

        private static readonly string[] Native =
        {
            "act_shield_bash", "act_kick_right_leg", "act_walk_forward_unarmed", "act_walk_forward_1h_with_shield", "act_stagger_left", "act_stagger_right",
        };

        public AutoTestAnims(Mission world, Action<bool, string> check, Action<string> record, Action goHome)
        {
            _world = world;
            _check = check;
            _record = record;
            _goHome = goHome;
        }

        public IEnumerable<float> Run()
        {
            _goHome();
            yield return 2f;
            Agent me = Agent.Main;
            _check(me != null && me.IsActive(), "the player is in the world");
            if (me == null) yield break;
            MBActionSet set = me.ActionSet;
            _record($"  player's action set {set.GetName()} (skeleton {set.GetSkeletonName()})");
            int timed = 0;
            foreach (string n in Native)
            {
                ActionIndexCache act = ActionIndexCache.Create(n);
                if (act.Index < 0 || !MBActionSet.CheckActionAnimationClipExists(set, in act)) { _record($"  native {n}: no clip in this set"); continue; }
                float len = MBActionSet.GetActionAnimationDuration(set, in act);
                Vec3 move = MBActionSet.GetActionDisplacementVector(set, in act);
                _record($"  native {n}: clip #{MBActionSet.GetAnimationIndexOfAction(set, in act)}, {len:F2} s ({len * 30f:F0} frames at 30), root motion ({move.x:F2},{move.y:F2},{move.z:F2}), flags {MBActionSet.GetActionAnimationFlags(set, in act)}");
                if (len > 0f) timed++;
            }
            _check(timed >= 4, $"native reference clips timed ({timed} of {Native.Length})");

            bool installed = CombatAnims.Made.All(m => CombatAnims.Known(m.Action));
            if (!installed)
            {
                _record("  our clips: action types not installed yet (CalradiaWorldEngine/AnimData -> ModuleData after the editor import)");
                _check(!CombatAnims.Play(me, CombatAnims.ShieldPunch) && !CombatAnims.SetLimp(me, true), "before the import nothing of ours plays (pending the editor import)");
                yield break;
            }

            // A soldier 3 m ahead of the player, facing him (paused AI, immortal).
            Vec2 look = me.LookDirection.AsVec2.Normalized();
            Vec2 at2 = me.Position.AsVec2 + look * 3f;
            var wp = new WorldPosition(_world.Scene, new Vec3(at2.x, at2.y, me.Position.z + 1f));
            Vec3 at = new Vec3(at2.x, at2.y, wp.GetGroundZ());
            CharacterObject c = Hero.MainHero.Culture.BasicTroop?.UpgradeTargets?.FirstOrDefault() ?? Hero.MainHero.Culture.BasicTroop;
            Vec2 face = -look;
            Agent man = _world.SpawnAgent(new AgentBuildData(c).Team(_world.PlayerTeam).InitialPosition(in at).InitialDirection(in face).NoHorses(true)
                .TroopOrigin(new SimpleAgentOrigin(c)).Controller(AgentControllerType.AI));
            man.SetMortalityState(Agent.MortalityState.Immortal);
            man.SetIsAIPaused(true);
            yield return 1f;

            foreach (var m in CombatAnims.Made)
            {
                bool has = CombatAnims.Has(man, m.Action);
                float len = CombatAnims.Duration(man, m.Action);
                _check(has && Math.Abs(len - m.Seconds) < 0.05f, $"{m.Action}: in {man.ActionSet.GetName()}, {len:F2} s (made {m.Seconds:F2} s)");
            }

            foreach (string name in new[] { CombatAnims.ShieldPunch, CombatAnims.DodgeRight, CombatAnims.DodgeLeft })
            {
                Vec3 before = man.Position;
                bool played = CombatAnims.Play(man, name);
                yield return 0.2f;
                float p = CombatAnims.Progress(man, name);
                _check(played && p > 0f, $"{name} plays (progress {p:F2} after 0.2 s)");
                yield return 1.0f;
                Vec3 moved = man.Position - before;
                Vec2 right = new Vec2(face.y, -face.x);
                _record($"  {name}: moved {moved.AsVec2.DotProduct(right):F2} m to his right, {moved.AsVec2.DotProduct(face):F2} m forward");
                if (name != CombatAnims.ShieldPunch)
                {
                    float side = moved.AsVec2.DotProduct(right) * (name == CombatAnims.DodgeRight ? 1f : -1f);
                    _check(side > 0.4f, $"{name}: the root motion moves him ({side:F2} m to the side; made 0.85 m)");
                }
                yield return 0.5f;
            }

            string own = man.ActionSet.GetName();
            bool on = CombatAnims.SetLimp(man, true);
            yield return 0.3f;
            string limp = man.ActionSet.GetName();
            bool off = CombatAnims.SetLimp(man, false);
            yield return 0.3f;
            _check(on && limp == CombatAnims.LimpSet && off && man.ActionSet.GetName() == own, $"the limp set on ({limp}) and off again ({man.ActionSet.GetName()})");
            man.FadeOut(true, false);
        }
    }
}
