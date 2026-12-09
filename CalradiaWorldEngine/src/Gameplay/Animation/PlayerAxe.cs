using System;
using System.Reflection;
using HarmonyLib;
using SandBox.Objects.AnimationPoints;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Animation
{
    /// <summary>
    /// The player's axe at a lumberjack spot (anim_player_axe, R-144; WoodChop and Felling, R-137). Native's swing
    /// (act_npc_villager_lumberjack, clip anim_npc_villager_lumberjack) is mapped only in as_human_hideout_bandit, which the town
    /// and village sets inherit from; the player's as_human_warrior and as_human_female_warrior lack it. So native's AnimationPoint
    /// (SandBox, decompiled: Tick sets LoopStartActionCode on channel 0 every tick; AfterMissionStart disables the point for players
    /// when the player's set has no clip for it) gives the player no swing, and both features stop at "You can't get a swing going
    /// here". Our act_cwe_player_lumberjack maps the same native clip into as_human_warrior (ModuleData/action_sets.xml; the female set is based on it); Fit
    /// points a spot's loop at it while the player uses it. Native clip, native point, native axe prop: only the action name is ours.
    /// With the switch off, or our action missing from the player's set, nothing changes (native's action, the old fallback message).
    /// </summary>
    public static class PlayerAxe
    {
        public const string NativeLoop = "act_npc_villager_lumberjack";
        public const string OurLoop = "act_cwe_player_lumberjack";

        private static MethodInfo _setCodes;
        private static bool _setCodesLooked;

        /// <summary>The action the player's chop loop is, for the features' own "is the swing going" check.</summary>
        public static string LoopFor(Agent player) => Ours(player) ? OurLoop : NativeLoop;

        /// <summary>Our action, if the switch is on and the player's set has its clip (read at call time: called once per use).</summary>
        public static bool Ours(Agent player)
        {
            if (!BattleSettings.AnimPlayerAxe || player == null) return false;
            var act = ActionIndexCache.Create(OurLoop);   // (at use, never a static field: memory action-cache-static-trap)
            return act.Index >= 0 && MBActionSet.CheckActionAnimationClipExists(player.ActionSet, in act);
        }

        /// <summary>Points the spot's loop at our action for the player (before UseGameObject), and lifts the player block native's
        /// AfterMissionStart may have set for the missing clip. Returns whether it did; Log names why not.</summary>
        public static bool Fit(AnimationPoint p, Agent player)
        {
            if (p == null || !Ours(player)) return false;
            if (p.LoopStartAction == OurLoop) return true;
            if (!_setCodesLooked)
            {
                _setCodesLooked = true;
                _setCodes = AccessTools.Method(typeof(AnimationPoint), "SetActionCodes");
                if (_setCodes == null) Log.Info("player axe: AnimationPoint.SetActionCodes not found; native loop kept");
            }
            if (_setCodes == null) return false;
            string was = p.LoopStartAction;
            try
            {
                p.LoopStartAction = OurLoop;
                _setCodes.Invoke(p, null);   // (re-reads the four action names; also the hand items, unchanged)
                p.IsDisabledForPlayers = false;
                return true;
            }
            catch (Exception e)
            {
                p.LoopStartAction = was;
                try { _setCodes.Invoke(p, null); } catch (Exception) { }
                Log.Info($"player axe: could not fit the point ({e.GetType().Name}); native loop kept");
                return false;
            }
        }

        /// <summary>Gives the spot native's loop back (a WoodChop block that a villager may use after the player).</summary>
        public static void Unfit(AnimationPoint p)
        {
            if (p == null || p.LoopStartAction != OurLoop || _setCodes == null) return;
            try
            {
                p.LoopStartAction = NativeLoop;
                _setCodes.Invoke(p, null);
            }
            catch (Exception) { }
        }
    }
}
