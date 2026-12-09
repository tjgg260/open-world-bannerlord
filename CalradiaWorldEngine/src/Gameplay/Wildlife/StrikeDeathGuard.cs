using System;
using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// A beast killed during its strike (battle_settings wildlife_strike_guard, default 0: off, kept behind the switch).
    /// WildlifeLogic.Bite plays a horse strike clip (WildlifeLogic.PlayStrike) on a boar or a wolf. Written for run
    /// 20261107_153352's crash at Native+0x5EEBDC, first put down to the boar's dying 1 ms into its strike. The crash dumps
    /// (that run and 20261107_171202) show it was the test's own blow instead: an arrow's missile blow naming missile index -1,
    /// which native's blow handler looks up in the missile pool. play:strikekill (this guard held off) says whether a
    /// mid-strike death needs it at all; run 20261107_204720 had no crash in 20 kills, but no strike clip showed then.
    /// <list type="bullet">
    /// <item>Every death of ours and native's comes here. Native's real blow (Agent.HandleBlow, a sword or an arrow) ends in
    /// Agent.Die, as do the hunters' and the tests' shots; Agent.MakeDead is the other way in.</item>
    /// <item>For a beast (not a man) dying in an act_horse_strike_* action, the strike is ended first: action channels 0 and 1
    /// go to none.</item>
    /// <item>At 1 the death then waits a frame (released by WildlifeLogic's next tick, never in the same mission time), so
    /// native ticks the beast once with no strike before it dies. At 2 the death goes straight through after the clear.
    /// At 0 the guard is off. The switch is read at every death.</item>
    /// </list>
    /// A man's death, or a beast's out of a strike, costs one switch read and two action reads.
    /// </summary>
    public static class StrikeDeathGuard
    {
        private sealed class Pending
        {
            public Agent Agent;
            public float At;
            public Action Death;
            public string What;
        }

        private static readonly List<Pending> Queue = new List<Pending>();
        private static readonly object Gate = new object();
        [ThreadStatic] private static bool _releasing;

        /// <summary>Tests: strikes ended at a death, deaths held a frame, held deaths let through, and the last one said.</summary>
        public static int Cleared { get; private set; }
        public static int Deferred { get; private set; }
        public static int Released { get; private set; }
        public static string Last { get; private set; } = "";

        /// <summary>GameplayHost.ApplyPatches. Always patched (the switch is read live, so a test can hold it off).</summary>
        public static void Apply(Harmony h)
        {
            if (h == null) return;
            var die = AccessTools.Method(typeof(Agent), nameof(Agent.Die));
            var dead = AccessTools.Method(typeof(Agent), nameof(Agent.MakeDead));
            if (die != null) h.Patch(die, prefix: new HarmonyMethod(typeof(StrikeDeathGuard), nameof(DiePrefix)) { priority = Priority.First });
            if (dead != null) h.Patch(dead, prefix: new HarmonyMethod(typeof(StrikeDeathGuard), nameof(MakeDeadPrefix)) { priority = Priority.First });
            Log.Info($"strike death guard: Agent.Die {(die != null ? "patched" : "NOT FOUND")}, Agent.MakeDead {(dead != null ? "patched" : "NOT FOUND")}; " +
                     $"a beast dying mid-strike has its strike ended first (wildlife_strike_guard={BattleSettings.WildlifeStrikeGuard})");
        }

        private static bool DiePrefix(Agent __instance, Blow b, Agent.KillInfo overrideKillInfo)
        {
            Agent a = __instance;
            return Guard(a, () => a.Die(b, overrideKillInfo), "Die");
        }

        private static bool MakeDeadPrefix(Agent __instance, bool isKilled, ActionIndexCache actionIndex, int corpsesToFadeIndex)
        {
            Agent a = __instance;
            return Guard(a, () => a.MakeDead(isKilled, actionIndex, corpsesToFadeIndex), "MakeDead");
        }

        /// <summary>True: let the death through now. False: held a frame (the strike ended), released by <see cref="Release"/>.</summary>
        private static bool Guard(Agent a, Action death, string how)
        {
            if (_releasing || a == null) return true;
            int mode = BattleSettings.WildlifeStrikeGuard;
            if (mode == 0) return true;
            try
            {
                if (a.IsHuman || !a.IsActive()) return true;
                if (!Striking(a, out string action, out float progress)) return true;
                lock (Gate)
                {
                    foreach (Pending p in Queue) if (p.Agent == a) return false;   // a second blow before the held death: the first stands
                }
                End(a);
                bool still = Striking(a, out string after, out _);
                Cleared++;
                string what = $"{a.Name} dying by {how} mid-strike ({action} at {progress:F2}): the strike ended ({(still ? "STILL " + after : "now " + after)})";
                if (mode == 2 || Mission.Current == null)
                {
                    Last = what + "; the death goes through";
                    Log.Info("strike death guard: " + Last);
                    return true;
                }
                lock (Gate) Queue.Add(new Pending { Agent = a, At = Mission.Current.CurrentTime, Death = death, What = what });
                Deferred++;
                Last = what + "; the death waits a frame";
                Log.Info("strike death guard: " + Last);
                return false;
            }
            catch (Exception e)
            {
                Log.Info($"strike death guard: a death not guarded ({e.GetType().Name}: {e.Message})");
                return true;
            }
        }

        /// <summary>Whether a beast's death is held this frame (WildlifeLogic's attackers leave it be).</summary>
        public static bool IsHeld(Agent a)
        {
            if (a == null) return false;
            lock (Gate)
            {
                foreach (Pending p in Queue) if (p.Agent == a) return true;
            }
            return false;
        }

        /// <summary>WildlifeLogic.OnMissionTick, first thing: the deaths held from an earlier mission time go through now.</summary>
        public static void Release()
        {
            if (Queue.Count == 0) return;   // (every frame: no lock when nothing is held)
            List<Pending> due = null;
            lock (Gate)
            {
                if (Queue.Count == 0) return;
                float now = Mission.Current?.CurrentTime ?? float.MaxValue;
                for (int i = Queue.Count - 1; i >= 0; i--)
                {
                    if (Queue[i].At >= now) continue;
                    (due ?? (due = new List<Pending>())).Add(Queue[i]);
                    Queue.RemoveAt(i);
                }
            }
            if (due == null) return;
            foreach (Pending p in due)
            {
                try
                {
                    if (!p.Agent.IsActive()) continue;   // (faded meanwhile: gone, not dead)
                    if (Striking(p.Agent, out string action, out _)) { End(p.Agent); Log.Info($"strike death guard: {p.Agent.Name} struck again while held ({action}): ended again"); }
                    _releasing = true;
                    try { p.Death(); }
                    finally { _releasing = false; }
                    Released++;
                }
                catch (Exception e)
                {
                    Log.Info($"strike death guard: a held death failed ({p.What}): {e.GetType().Name}: {e.Message}");
                }
            }
        }

        /// <summary>The mission ends: nothing held carries over.</summary>
        public static void Reset()
        {
            lock (Gate) Queue.Clear();
        }

        /// <summary>A beast in native's horse strike (WildlifeLogic.Bite's act_horse_strike_front, or another of the family).</summary>
        public static bool Striking(Agent a, out string action, out float progress)
        {
            action = "";
            progress = 0f;
            for (int ch = 0; ch < 2; ch++)
            {
                string name = a.GetCurrentAction(ch).GetName() ?? "";
                if (!name.StartsWith("act_horse_strike", StringComparison.Ordinal) && !name.StartsWith("act_mount_strike", StringComparison.Ordinal)) continue;
                action = name;
                progress = a.GetCurrentActionProgress(ch);
                return true;
            }
            action = a.GetCurrentAction(0).GetName() ?? "";
            return false;
        }

        private static void End(Agent a)
        {
            a.SetActionChannel(0, ActionIndexCache.act_none, true);
            a.SetActionChannel(1, ActionIndexCache.act_none, true);
        }
    }
}
