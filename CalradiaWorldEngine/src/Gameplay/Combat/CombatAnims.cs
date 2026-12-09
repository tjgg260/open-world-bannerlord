using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// Our own combat clips by name (tools/design/COMBAT.md 3.1; the clips are made by tools/anim/make_clips.py and come into
    /// the game through the Modding Kit editor's import, tools/assets/EDITOR_IMPORT_GUIDE.md "Animations"):
    /// <list type="bullet">
    /// <item><b>act_cwe_shield_punch</b>: a punch with the shield's boss, 1.0 s, the blow lands at 13/30
    /// (<see cref="ShieldPunchHit"/>); played on channel 1 like native's own weapon actions; the blow itself is ours (a
    /// synthetic blow when <see cref="Progress"/> passes the hit frame).</item>
    /// <item><b>act_cwe_dodge_sidestep_right / _left</b>: a sidestep of 0.85 m in 0.8 s, whole body, on channel 0 (as
    /// native's full-body actions: sitting, using a machine).</item>
    /// <item><b>as_human_warrior_cwe_limp</b> (and the female set): native's warrior set with the forward walks played by
    /// the limp cycle; a hurt man gets it through <see cref="SetLimp"/> (Agent.SetActionSet, as Mission.SpawnAgent sets a
    /// set), and his own set back when he heals.</item>
    /// </list>
    /// Everything here is safe before the import: a name the action types don't know, or a clip the set doesn't have,
    /// leaves the agent alone and returns false.
    /// </summary>
    public static class CombatAnims
    {
        public static string ShieldPunch => ClipNames.Get("shield_punch", "act_cwe_shield_punch");   // (names: ModuleData/cwe_combat_clips.txt)
        public static string DodgeRight => ClipNames.Get("dodge_right", "act_cwe_dodge_sidestep_right");
        public static string DodgeLeft => ClipNames.Get("dodge_left", "act_cwe_dodge_sidestep_left");
        public static string LimpWalk => ClipNames.Get("limp_walk", "act_cwe_limp_walk_forward");
        public static string LimpSet => ClipNames.Get("limp_set", "as_human_warrior_cwe_limp");
        public static string LimpSetFemale => ClipNames.Get("limp_set_female", "as_human_female_warrior_cwe_limp");

        /// <summary>The shield punch's hit frame as progress (frame 13 of 30).</summary>
        public const float ShieldPunchHit = 13f / 30f;

        /// <summary>The clips as made (make_clips.py: frames at 30 fps, root motion): what play:anims checks the import against.</summary>
        public static readonly (string Action, float Seconds, float Right, float Forward)[] Made =
        {
            (ShieldPunch, 1.0f, 0f, 0.28f),
            (DodgeRight, 0.8f, 0.85f, -0.08f),
            (DodgeLeft, 0.8f, -0.85f, -0.08f),
            (LimpWalk, 1.4f, 0f, 1.3f),
            ("act_cwe_jog_forward", 0.7f, 0f, 2.8f),
            ("act_cwe_sprint_forward", 0.6f, 0f, 3.9f),
            ("act_cwe_strafe_run_right", 0.5f, 1.5f, 0f),
            ("act_cwe_strafe_run_left", 0.5f, -1.5f, 0f),
            ("act_cwe_run_start", 16f / 30f, 0f, 1.25f),
            ("act_cwe_run_stop", 0.6f, 0f, 0.78f),
            ("act_cwe_turn_in_place_left", 0.8f, 0f, 0f),
            ("act_cwe_turn_in_place_right", 0.8f, 0f, 0f),
            ("act_cwe_limp_walk_forward_right", 1.4f, 0f, 1.3f),
            ("act_cwe_limp_walk_severe", 1.8f, 0f, 1.0f),
            ("act_cwe_limp_walk_severe_right", 1.8f, 0f, 1.0f),
            ("act_cwe_limp_run", 0.9f, 0f, 2.0f),
            ("act_cwe_limp_run_right", 0.9f, 0f, 2.0f),
            ("act_cwe_walk_to_jog", 25f / 30f, 0f, 2.21f),
            ("act_cwe_jog_to_walk", 25f / 30f, 0f, 2.21f),
            ("act_cwe_jog_to_sprint", 19f / 30f, 0f, 3.33f),
            ("act_cwe_sprint_to_jog", 19f / 30f, 0f, 3.32f),
            ("act_cwe_sprint_stop", 0.8f, 0f, 1.55f),
            ("act_cwe_jog_lean_left", 0.7f, 0f, 2.8f),
            ("act_cwe_jog_lean_right", 0.7f, 0f, 2.8f),
            ("act_cwe_sprint_lean_left", 0.6f, 0f, 3.9f),
            ("act_cwe_sprint_lean_right", 0.6f, 0f, 3.9f),
        };

        private static readonly Dictionary<string, ActionIndexCache> Cache = new Dictionary<string, ActionIndexCache>();
        private static readonly Dictionary<Agent, MBActionSet> OwnSet = new Dictionary<Agent, MBActionSet>();
        internal static readonly bool WorldStateOwnSet = WorldStatics.Register("CombatAnims.OwnSet", OwnSet);

        /// <summary>The action code for a name (made once); act_none's index (-1) when the action types don't have it.</summary>
        public static ActionIndexCache Action(string name)
        {
            if (!Cache.TryGetValue(name, out ActionIndexCache a))
            {
                a = ActionIndexCache.Create(name);
                Cache[name] = a;
            }
            return a;
        }

        /// <summary>An action resolved at first use and kept once it is found (index >= 0). For static action fields: a
        /// static initialiser that runs at load reads -1 for every name, and it also runs native ActionIndexCache's own
        /// initialiser early, which leaves act_inventory_idle and every other native action at -1 for the session (the
        /// sideways bind pose in character creation and the inventory, HOTFIX row 51).</summary>
        public static ActionIndexCache Late(ref ActionIndexCache? cache, string name)
        {
            if (cache is ActionIndexCache known) return known;
            ActionIndexCache act = ActionIndexCache.Create(name);
            if (act.Index >= 0) cache = act;
            return act;
        }

        /// <summary>Whether the action types know the name (our action_types.xml is installed).</summary>
        public static bool Known(string name) => Action(name).Index >= 0;

        /// <summary>Whether the agent's action set plays a clip for the action (our action_sets.xml and the imported clips).</summary>
        public static bool Has(Agent a, string name)
        {
            if (a == null || !a.IsActive() || !Known(name)) return false;
            MBActionSet set = a.ActionSet;
            ActionIndexCache act = Action(name);
            return set.IsValid && MBActionSet.CheckActionAnimationClipExists(set, in act);
        }

        /// <summary>Whether this action may be played on the agent: a valid index, and a clip for it in his own set (horses,
        /// and sets that don't inherit as_human_warrior, lack most human actions). Every SetActionChannel of ours asks it.</summary>
        public static bool CanPlay(Agent a, in ActionIndexCache act)
        {
            if (a == null || !a.IsActive() || act.Index < 0) return false;
            try
            {
                MBActionSet set = a.ActionSet;
                return set.IsValid && MBActionSet.CheckActionAnimationClipExists(set, in act);
            }
            catch (Exception) { return false; }
        }

        /// <summary>The clip's length in seconds in the agent's set (0 if it has none).</summary>
        public static float Duration(Agent a, string name)
        {
            if (!Has(a, name)) return 0f;
            ActionIndexCache act = Action(name);
            return MBActionSet.GetActionAnimationDuration(a.ActionSet, in act);
        }

        /// <summary>Plays one of our actions: the shield punch on channel 1, the dodges on channel 0. False (and nothing
        /// done) if the agent's set has no clip for it.</summary>
        public static bool Play(Agent a, string name, float speed = 1f)
        {
            if (!Has(a, name)) return false;
            ActionIndexCache act = Action(name);
            int channel = name == ShieldPunch ? 1 : 0;
            return a.SetActionChannel(channel, in act, ignorePriority: true, actionSpeed: speed);
        }

        public static bool IsPlaying(Agent a, string name) =>
            a != null && a.IsActive() && Known(name) && (a.GetCurrentAction(0) == Action(name) || a.GetCurrentAction(1) == Action(name));

        /// <summary>How far the agent is through one of our actions (0..1), or -1 if it isn't playing.</summary>
        public static float Progress(Agent a, string name)
        {
            if (!IsPlaying(a, name)) return -1f;
            return a.GetCurrentActionProgress(a.GetCurrentAction(0) == Action(name) ? 0 : 1);
        }

        /// <summary>What a man's action set should carry, by priority: a limp (which leg, how bad), else the sprint or a
        /// lean into a turn (or both), else our movement clips (jog, strafes, turns), else his own set. Each feature sets its
        /// wish (<see cref="SetLimp"/>, <see cref="SetSprint"/>, <see cref="SetLean"/>, <see cref="SetMove"/>) and the one
        /// set that wins is applied, so no feature undoes another's. The sets are tools/anim/make_action_xml.py's.</summary>
        [Flags]
        public enum Wish { None = 0, Limp = 1, Sprint = 2, Move = 4, LimpRight = 8, LimpSevere = 16, LeanLeft = 32, LeanRight = 64 }

        private static readonly Dictionary<Agent, Wish> Wishes = new Dictionary<Agent, Wish>();
        private static readonly Dictionary<Agent, string> Applied = new Dictionary<Agent, string>();
        internal static readonly bool WorldStateWishes = WorldStatics.Register("CombatAnims.Wishes", Wishes);
        internal static readonly bool WorldStateApplied = WorldStatics.Register("CombatAnims.Applied", Applied);

        public const string MoveSet = "as_human_warrior_cwe_move", MoveSetFemale = "as_human_female_warrior_cwe_move";
        public const string SprintSet = "as_human_warrior_cwe_sprint", SprintSetFemale = "as_human_female_warrior_cwe_sprint";
        public const string JogForward = "act_cwe_jog_forward", SprintForward = "act_cwe_sprint_forward";

        /// <summary>The limp set on (a hurt man's forward walk is the limp cycle, his run a hobble; severe: both the severe
        /// limp) or off. right: the right leg is the hurt one. False if the set isn't installed or he isn't a human on foot.</summary>
        public static bool SetLimp(Agent a, bool on, bool right = false, bool severe = false)
        {
            if (a == null) return false;
            Wishes.TryGetValue(a, out Wish w);
            w &= ~(Wish.LimpRight | Wish.LimpSevere);
            if (on && right) w |= Wish.LimpRight;
            if (on && severe) w |= Wish.LimpSevere;
            Wishes[a] = w;
            return SetWish(a, Wish.Limp, on);
        }

        /// <summary>The sprint cycle on his forward run (Movement's sprint, with move_anims).</summary>
        public static bool SetSprint(Agent a, bool on) => SetWish(a, Wish.Sprint, on);

        /// <summary>Our movement clips (jog, strafes, turn in place) on his set (move_anims).</summary>
        public static bool SetMove(Agent a, bool on) => SetWish(a, Wish.Move, on);

        /// <summary>Leaning into a turn at a run: -1 a turn to his left, +1 to his right, 0 upright (MovementFeel's
        /// move_lean).</summary>
        public static bool SetLean(Agent a, int side)
        {
            if (a == null) return false;
            Wishes.TryGetValue(a, out Wish w);
            Wishes[a] = w & ~(Wish.LeanLeft | Wish.LeanRight);
            return side == 0 ? SetWish(a, Wish.LeanLeft, false) : SetWish(a, side < 0 ? Wish.LeanLeft : Wish.LeanRight, true);
        }

        public static bool IsLimping(Agent a) => a != null && Applied.TryGetValue(a, out string s) && s.Contains("_cwe_limp");

        private static string Sex(Agent a) => a.IsFemale ? "as_human_female_warrior_cwe_" : "as_human_warrior_cwe_";

        /// <summary>The set (id) that a wish would put on him, if it is installed (its key clip in it); null for his own.</summary>
        private static string SetFor(Agent a, Wish w)
        {
            string sex = Sex(a);
            if ((w & Wish.Limp) != 0)
            {
                bool right = (w & Wish.LimpRight) != 0, severe = (w & Wish.LimpSevere) != 0;
                string suffix = (severe ? "limp_severe" : "limp") + (right ? "_right" : "");
                string key = (severe ? "act_cwe_limp_walk_severe" : "act_cwe_limp_walk_forward") + (right ? "_right" : "");
                if (Installed(sex + suffix, key)) return sex + suffix;
            }
            string lean = (w & Wish.LeanLeft) != 0 ? "left" : (w & Wish.LeanRight) != 0 ? "right" : null;
            bool sprint = (w & Wish.Sprint) != 0;
            if (lean != null && Installed(sex + (sprint ? "sprint_lean_" : "lean_") + lean, (sprint ? "act_cwe_sprint_lean_" : "act_cwe_jog_lean_") + lean))
                return sex + (sprint ? "sprint_lean_" : "lean_") + lean;
            if (sprint && Installed(sex + "sprint", SprintForward)) return sex + "sprint";
            if ((w & (Wish.Move | Wish.Sprint | Wish.LeanLeft | Wish.LeanRight)) != 0 && Installed(sex + "move", JogForward)) return sex + "move";
            return null;
        }

        private static readonly Dictionary<string, bool> InstalledCache = new Dictionary<string, bool>();

        /// <summary>Whether a set is in the game with its key clip (asked of the engine once per set per mission: a limp
        /// refresh asked it for every hurt man before, at battle hit rates).</summary>
        public static bool Installed(string setId, string keyAction)
        {
            string key = setId + "|" + keyAction;
            if (InstalledCache.TryGetValue(key, out bool known)) return known;
            MBActionSet set = MBActionSet.GetActionSet(setId);
            bool ok = set.IsValid && Known(keyAction) && MBActionSet.CheckActionAnimationClipExists(set, Action(keyAction));
            InstalledCache[key] = ok;
            return ok;
        }

        private static bool SetWish(Agent a, Wish what, bool on)
        {
            if (a == null || !a.IsActive() || !a.IsHuman || a.Monster == null) return false;
            Wishes.TryGetValue(a, out Wish w);
            Wish next = on ? w | what : w & ~what;
            Wishes[a] = next;
            string want = SetFor(a, next);
            if (on && want == null) return false;   // not installed: nothing changes
            Applied.TryGetValue(a, out string have);
            if (want == have) return true;
            MBActionSet target;
            if (want != null)
            {
                if (have == null) OwnSet[a] = a.ActionSet;
                target = MBActionSet.GetActionSet(want);
            }
            else
            {
                if (!OwnSet.TryGetValue(a, out target)) return true;
                OwnSet.Remove(a);
            }
            try
            {
                AnimationSystemData data = a.Monster.FillAnimationSystemData(target, a.Character?.GetStepSize() ?? 1f, false);
                a.SetActionSet(ref data);
                if (want != null) Applied[a] = want; else Applied.Remove(a);
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"CombatAnims: set {want ?? "own"} on {a.Name}: {e.Message}");
                return false;
            }
        }

        /// <summary>An agent gone (CombatMechanics.OnAgentRemoved, Movement): nothing kept for it.</summary>
        public static void Drop(Agent a)
        {
            OwnSet.Remove(a);
            Wishes.Remove(a);
            Applied.Remove(a);
        }

        /// <summary>Mission end: no sets kept for agents that are gone.</summary>
        public static void Forget()
        {
            InstalledCache.Clear();
            OwnSet.Clear();
            Wishes.Clear();
            Applied.Clear();
        }
    }
}
