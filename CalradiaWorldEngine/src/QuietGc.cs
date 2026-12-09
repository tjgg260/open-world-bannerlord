using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>quiet_gc: one full compacting .NET GC at a moment the player already waits (QuietGcRules decides when).
    /// Quiet = a loading screen, the Esc menu (paused), a full-screen panel over the world (inventory, party, character, the world
    /// map), a conversation, a fade's black (a door, a rest), or a rest (T camp / wait) with the player still. Never in a battle or while riding. Logs private
    /// memory before and after.</summary>
    internal static class QuietGc
    {
        private static readonly QuietGcRules Rules = new QuietGcRules();
        private static int _nextLook;

        private static long _heapMb;
        private static int _fadeSince;
        private static bool _fading;

        public static void Tick()
        {
            if (!BattleSettings.QuietGc) return;
            int now = Environment.TickCount;
            if (unchecked(now - _nextLook) >= 0)
            {
                _nextLook = now + 1000;                               // the heap read once a second (cheap, but not per frame)
                _heapMb = GC.GetTotalMemory(false) >> 20;
            }
            bool fading = false;
            try { fading = ScreenFadeController.IsFadeActive; } catch (Exception) { }
            if (fading && !_fading) _fadeSince = now;
            _fading = fading;
            // (the quiet test runs every frame: a door's fade is black for only 0.05 s)
            bool quiet = IsQuiet(now);
            if (quiet) Seen();
            if (!Rules.Due(quiet, now, _heapMb)) return;
            long heap = _heapMb, before;
            using (var p = System.Diagnostics.Process.GetCurrentProcess()) before = p.PrivateMemorySize64 >> 20;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            long after, heapAfter = _heapMb = GC.GetTotalMemory(false) >> 20;
            using (var p = System.Diagnostics.Process.GetCurrentProcess()) after = p.PrivateMemorySize64 >> 20;
            Rules.Done(Environment.TickCount, heapAfter);
            Log.Info($"quiet gc {Rules.Runs}: private {before} -> {after} MB, managed heap {heap} -> {heapAfter} MB, {sw.ElapsedMilliseconds} ms ({WhyText()})");
        }

        // What made the moment quiet: a constant kind, and its detail (a screen's type, a menu id) turned into text only for a log
        // line (the quiet test runs every frame: no string building there).
        private static string Why = "";
        private static object WhyDetail;
        private static int _kindsSeen;   // a bit per kind already logged once ("a quiet moment seen")
        private static string WhyText() => WhyDetail == null ? Why : Why + " " + (WhyDetail is string d ? d : WhyDetail.GetType().Name);


        private static bool IsQuiet(int now)
        {
            bool loading = false;
            try { loading = TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive; } catch (Exception) { }
            if (loading) { Why = "loading screen"; WhyDetail = null; return true; }
            // The world is seamless (no loading screens after the first), so the quiet moments are the player's own pauses
            // (the user, 12-08): the Esc menu (the game paused), a full-screen panel over the world (inventory, party, character,
            // encyclopedia, the world map), a conversation, the black of a door's or a rest's fade, and a rest (T: camp, or a
            // wait in a town or village) with the player still. Never in a battle or while moving. A settlement's visit menu
            // is NOT quiet: walking in, it is unseen (no menus but dialogue) and the player is in the world (run
            // 20261208_181254: five "game menu village" GCs, one a 557 ms frame among the villagers).
            Mission m = Mission.Current;
            if (m != null && (m.Mode == TaleWorlds.Core.MissionMode.Battle || m.Mode == TaleWorlds.Core.MissionMode.Deployment)) return false;
            if (MBCommon.IsPaused) { Why = "paused"; WhyDetail = null; return true; }
            var top = TaleWorlds.ScreenSystem.ScreenManager.TopScreen;
            if (m != null && top != null && !(top is TaleWorlds.MountAndBlade.View.Screens.MissionScreen)) { Why = "panel"; WhyDetail = top; return true; }
            if (m != null && m.Mode == TaleWorlds.Core.MissionMode.Conversation) { Why = "conversation"; WhyDetail = null; return true; }
            // A fade's black: from 0.15 s in (a door's fade-out, InBuildings.FadeOut) to 0.4 s, so the GC lengthens the black, not a half-dark frame.
            if (_fading && QuietGcRules.InFadeBlack(unchecked(now - _fadeSince))) { Why = "fade"; WhyDetail = null; return true; }
            var menu = Campaign.Current?.CurrentMenuContext;
            string id = menu?.GameMenu?.StringId;
            if (!QuietGcRules.IsRestMenu(id, menu?.GameMenu?.IsWaitActive == true, menu != null && Gameplay.Settlements.SettlementPresence.IsHiddenVisitMenu(menu))) return false;
            if (m != null)
            {
                Agent me = m.MainAgent;
                if (me != null && me.IsActive() && me.GetCurrentVelocity().LengthSquared > 0.01f) return false;
            }
            Why = "rest"; WhyDetail = id;
            return true;
        }

        /// <summary>The first time each kind of quiet moment is seen, one line, whether or not a GC is due (proof that the moment is
        /// recognised, though the 5-minute gap or the 150 MB growth may hold the GC back).</summary>
        private static void Seen()
        {
            int bit = Why == "loading screen" ? 1 : Why == "paused" ? 2 : Why == "panel" ? 4 : Why == "conversation" ? 8 : Why == "fade" ? 16 : 32;
            if ((_kindsSeen & bit) != 0) return;
            _kindsSeen |= bit;
            Log.Info($"quiet gc: a quiet moment seen ({WhyText()}), managed heap {_heapMb} MB");
        }
    }
}
