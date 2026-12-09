using System;
using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay
{
    /// <summary>
    /// fade_mount_after_rider (HOTFIX row 33; default 0 = 0.1 exactly). Native's Agent.FadeOut(hideInstantly, hideMount) fades the
    /// mount with <c>MountAgent.FadeOut(hideMount, hideMount: false)</c> -- hideMount passed as the MOUNT's hideInstantly -- so
    /// FadeOut(false, true) fades the rider over time but removes his horse at once. While the rider fades he stays active, his
    /// MountAgent pointing at a horse the engine has dropped; native's cached-values update (Agent.ParallelUpdateCachedAndFormation
    /// ValuesForAIAgent on a timer for an AI agent in a formation, ForceUpdateCachedAndFormationValues from the Formation setter) then
    /// reads <c>MountAgent.WalkingSpeedLimitOfMountable</c> (MBAPI 133) through it: EXCEPTION 0xC0000005 at Native+0x6E6D4D (v1.5.7),
    /// run 20261114_192032, 0.8 s after PartyPresence.Dismiss faded 76 unseen men (g3_battles/CRASH_6E6D4D.md). The same on 1.5.6.
    /// <para>A slow fade of a rider on a live horse fades the rider alone and keeps the horse under him; <see cref="Tick"/>
    /// (PartyPresence's tick) sends the horse at once, as native would have, when the rider has left the mission. Only in the open
    /// world (PartyPresence present); FadeOut(true, true) -- both at once -- and men on foot go on to native unchanged.
    /// Level 1 (the release's choice: the path that crashed): PartyPresence's five fades through <see cref="Out"/>, read per call.
    /// Level 2 (later): also a prefix on Agent.FadeOut, patched in OpenWorldBattles.AfterStart, for every caller -- our ~140 other
    /// FadeOut(false, true) sites and native's. <see cref="DeadMount"/> (level 1+): our party formation set skips a rider whose
    /// horse has already gone (native reads the horse there).</para>
    /// </summary>
    internal static class SafeFade
    {
        private static readonly object _gate = new object();
        private static readonly List<(Agent Rider, Agent Mount)> _pending = new List<(Agent, Agent)>();
        private static Mission _for;
        internal static readonly bool WorldStatePending = WorldStatics.Register("SafeFade._pending", _pending);
        internal static readonly bool WorldStateFor = WorldStatics.Register("SafeFade._for", () => _for = null, () => _for != null ? 1 : 0);
        private static bool _tried;

        /// <summary>Tests and logs.</summary>
        public static int Deferred, MountsFaded, FormationSkips;
        public static string Status = "not applied";

        /// <summary>Level 1 (PartyPresence's five fades: Fade, Dismiss, the column's leavers, the two prisoner sites -- the late-join
        /// path that crashed): Agent.FadeOut(hideInstantly, hideMount) with the horse kept under a slowly fading rider. The level is
        /// read per call, so a set: word turns it on or off for a run.</summary>
        public static void Out(Agent a, bool hideInstantly, bool hideMount) => Out(a, hideInstantly, hideMount, false);

        /// <summary>The same; unseen: nobody sees him (PartyPresence.Hidden). With fade_unseen_together (HOTFIX row 45) an unseen man
        /// and his horse leave at once, both in one call: Agent.FadeOut(true, true), native's own instant removal of rider and mount.
        /// Why: native removes an unseen agent at once even on a slow FadeOut, so level 1's rider-alone fade (FadeOut(false, false),
        /// the horse kept for <see cref="Tick"/>) removed a mounted rider in the same millisecond while his horse stayed, and the
        /// engine's parallel agent tick then touched a removed agent: EXCEPTION 0xC0000005 at Native+0x32978B, runs 20261115_163047,
        /// 20261116_002928, 20261116_010459 (its crash trail: 27 riders spawned and faded unseen in 7 ms, each removed at once, the
        /// crash 39 ms later). A man in view keeps level 1's slow fade and kept horse (row 33).</summary>
        public static void Out(Agent a, bool hideInstantly, bool hideMount, bool unseen)
        {
            if (a == null) return;
            if (unseen && !hideInstantly && hideMount && BattleSettings.FadeUnseenTogether)
            {
                a.FadeOut(true, true);
                Together++;
                return;
            }
            if (hideInstantly || !hideMount || BattleSettings.FadeMountAfterRiderLevel < 1 || !Keep(a)) a.FadeOut(hideInstantly, hideMount);
        }

        /// <summary>Unseen men removed with their horses at once (fade_unseen_together; tests and logs).</summary>
        public static int Together;

        /// <summary>siege_fades_safe: men our sieges send off the field (the assault's end, the walkers standing down, the pull-back,
        /// the rout, the lord's hall) go through here instead of native's Agent.FadeOut(false, true), which drops a rider's horse at
        /// once under the fading rider: Native+0x6E6D4D, run 20261203_172627, 12 ms after CampaignAssault.Finish. The choice is
        /// Logic.LeaveRule.Choose; off, native's call exactly as in 0.2. Main thread only (our sieges' ticks).</summary>
        public static void Leave(Agent a)
        {
            if (a == null) return;
            if (!BattleSettings.SiegeFadesSafe) { a.FadeOut(false, true); return; }
            Agent mount = null;
            bool liveMount, unseen;
            Party.PartyPresence presence = null;
            try
            {
                mount = a.MountAgent;
                liveMount = mount != null && mount.IsActive();
                presence = liveMount ? Party.PartyPresence.Instance : null;
                unseen = presence == null || presence.Hidden(a.Position);
            }
            catch (Exception) { liveMount = true; unseen = true; }
            switch (Logic.LeaveRule.Choose(true, liveMount, unseen, presence != null))
            {
                case Logic.LeaveRule.How.Together:
                    a.FadeOut(true, true);
                    SiegeTogether++;
                    break;
                case Logic.LeaveRule.How.KeepHorse:
                    if (Keep(a)) SiegeKept++;
                    else { a.FadeOut(true, true); SiegeTogether++; }
                    break;
                default:
                    a.FadeOut(false, true);
                    break;
            }
        }

        /// <summary>siege_fades_safe: riders sent off with their horse at once / with their horse kept under them (logs).</summary>
        public static int SiegeTogether, SiegeKept;

        /// <summary>The rider on a live horse fades alone (native's own call, hideMount false) and his horse waits for <see cref="Tick"/>.
        /// False (nothing done): no live horse, or not the open world.</summary>
        private static bool Keep(Agent rider)
        {
            Agent mount = rider.MountAgent;
            if (mount == null || !mount.IsActive()) return false;
            if (Party.PartyPresence.Instance == null) return false;   // (no tick here to send the horse after him: native as it was)
            rider.FadeOut(false, false);
            lock (_gate)
            {
                if (!ReferenceEquals(_for, Mission.Current)) { _pending.Clear(); _for = Mission.Current; }
                _pending.Add((rider, mount));
                Deferred++;
            }
            return true;
        }

        /// <summary>OpenWorldBattles.AfterStart, level 2 only (every caller, ours and native's -- not for the release): the prefix on
        /// Agent.FadeOut(bool, bool). Read at the mission's start: a set: word after it does not add or remove the patch.</summary>
        public static void Apply()
        {
            if (_tried || BattleSettings.FadeMountAfterRiderLevel < 2) return;
            _tried = true;
            try
            {
                var target = AccessTools.Method(typeof(Agent), nameof(Agent.FadeOut), new[] { typeof(bool), typeof(bool) });
                if (target == null) { Status = "Agent.FadeOut(bool, bool) not found"; Log.Info("fade mount after rider: " + Status); return; }
                new Harmony("calradiaworldengine.fademountafterrider").Patch(target,
                    prefix: new HarmonyMethod(typeof(SafeFade), nameof(FadeOutPrefix)) { priority = Priority.First });
                Status = "level 2: every FadeOut caller -- a slowly fading rider keeps his horse; it goes once he has";
            }
            catch (Exception e) { Status = $"patch failed: {e.GetType().Name}: {e.Message}"; }
            Log.Info("fade mount after rider: " + Status);
        }

        private static bool FadeOutPrefix(Agent __instance, bool hideInstantly, bool hideMount)
        {
            try
            {
                if (hideInstantly || !hideMount || __instance == null) return true;
                return !Keep(__instance);   // (Keep's own FadeOut(false, false) re-enters here with hideMount false: native runs)
            }
            catch (Exception) { return true; }
        }

        /// <summary>Every tick (PartyPresence): a kept horse goes once its rider has left the mission.</summary>
        public static void Tick()
        {
            if (_pending.Count == 0) return;
            List<Agent> send = null;
            lock (_gate)
            {
                if (!ReferenceEquals(_for, Mission.Current)) { _pending.Clear(); _for = null; return; }
                for (int i = _pending.Count - 1; i >= 0; i--)
                {
                    (Agent rider, Agent mount) = _pending[i];
                    bool riderGone;
                    try { riderGone = !rider.IsActive(); }
                    catch (Exception) { riderGone = true; }
                    if (!riderGone) continue;
                    _pending.RemoveAt(i);
                    (send ??= new List<Agent>()).Add(mount);
                }
            }
            if (send == null) return;
            foreach (Agent mount in send)
            {
                try
                {
                    if (mount.IsActive())
                    {
                        mount.FadeOut(true, false);
                        MountsFaded++;
                    }
                }
                catch (Exception) { }
            }
        }

        /// <summary>A rider whose horse has already left the mission: a Formation set of ours leaves him be (switch on).</summary>
        public static bool DeadMount(Agent a)
        {
            if (!BattleSettings.FadeMountAfterRider || a == null) return false;
            try
            {
                Agent m = a.MountAgent;
                if (m == null || m.IsActive()) return false;
            }
            catch (Exception) { }
            FormationSkips++;
            return true;
        }

        public static string Report() =>
            $"fade_mount_after_rider={BattleSettings.FadeMountAfterRiderLevel} (prefix: {Status}): {Deferred} riders faded with their horse kept under them, " +
            $"{MountsFaded} horses faded after their rider, {_pending.Count} waiting; {FormationSkips} formation sets skipped for a rider on a removed horse; " +
            $"siege_fades_safe={(BattleSettings.SiegeFadesSafe ? 1 : 0)}: {SiegeTogether} siege riders out with their horse at once, {SiegeKept} with it kept; " +
            $"riderless horses alive now {RiderlessHorses()} (both arms: a kept horse never sent off would show here)";

        /// <summary>Tests (the report, every 30 s): live horses with no rider in the mission -- the deferred send-off's own risk is a
        /// horse left standing after its rider; compared on vs off. Natural ones too (a rider fallen or dismounted).</summary>
        public static int RiderlessHorses()
        {
            int n = 0;
            try
            {
                Mission m = Mission.Current;
                if (m == null) return 0;
                foreach (Agent a in m.Agents)
                    if (a.IsActive() && a.IsMount && a.RiderAgent == null) n++;
            }
            catch (Exception) { return -1; }
            return n;
        }
    }
}
