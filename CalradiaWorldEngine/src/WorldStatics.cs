using System;
using System.Collections.Generic;
using System.Text;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Per-world static state. A static field outlives the world it was filled in: after a load (or a quit to the menu
    /// and a new game) it still holds the last world's agents, entities, formations, teams and missions. Their managed
    /// objects are alive, their native side is not, and the first call that reaches native memory through one of them
    /// reads freed memory. HOTFIX_0_1_1 row 36 was that: Alive.AlivePeople.Extras, asked IsActive() in the next world
    /// (runs 20261115_011531, 20261115_014325, 20261115_042559); row 35 (MountLimit.ByAgent) was the same class.
    /// <list type="bullet">
    /// <item><b>The rule.</b> Every static field that holds an Agent, a GameEntity, a Formation, a Team, a Mission or a
    /// MissionObject -- alone or in a collection -- registers on the line after its declaration:
    /// <c>internal static readonly bool WorldStateX = WorldStatics.Register("Class.Field", Field);</c> for a
    /// collection, or with a clear and a count of what is held for anything else. A static field initializer runs with
    /// its type's other statics, so the field is registered before it can have been filled. tools/tests has the source
    /// scan that fails on an unregistered field (the unit-tests lane); the first argument is "Class.Field" for it.</item>
    /// <item><b>When the clears run</b> (world_statics_clear, default 0): as a world ends (Gameplay/World/WorldExit,
    /// once, whichever of OnEndMissionInternal and OnRemoveBehavior comes first), and again as the next world is about to
    /// open (LivingWorld, before its mission exists). The second run is the one that cannot be missed: whatever the
    /// statics hold then is stale by definition, and no behaviour of the new world has run. The first frees the last
    /// world's objects earlier and covers whatever reads a static between two worlds.</item>
    /// <item><b>What a clear may be.</b> Clear() for a collection, null for a single field, a class's own reset. It must be
    /// safe to call twice and with the world gone: managed work only, no call on what the field held.</item>
    /// <item>Not for caches that check their own key (a Scene or Mission field compared with the current one before
    /// use): those validate themselves. tools/design/WORLD_STATICS.md lists both kinds.</item>
    /// </list>
    /// Each run logs one line: how many fields were cleared and which of them held something, with how much. With the
    /// switch at 0 nothing is cleared (registrations still happen: one list entry a field).
    /// </summary>
    internal static class WorldStatics
    {
        private struct Entry
        {
            public string Name;
            public Func<int> Held;
            public Action Clear;
        }

        private static readonly List<Entry> Entries = new List<Entry>();
        private static readonly object Gate = new object();

        /// <summary>Tests: how many fields have registered so far (a type registers when it is first used).</summary>
        public static int Registered { get { lock (Gate) return Entries.Count; } }
        /// <summary>Tests: how many times the clears ran, and the last run's report.</summary>
        public static int Runs { get; private set; }
        public static string LastRun { get; private set; } = "";

        /// <summary>Registers a collection: its Count is what it holds, Clear() lets go of it. Returns true, so that a
        /// static field initializer can make the call.</summary>
        public static bool Register<T>(string name, ICollection<T> held)
        {
            if (name == null || held == null) return false;
            return Add(name, () => held.Count, held.Clear);
        }

        /// <summary>Registers a field by its clear (null for a single field, a class's own reset) and, when it can say, a
        /// count of what it holds.</summary>
        public static bool Register(string name, Action clear, Func<int> held = null)
        {
            if (name == null || clear == null) return false;
            return Add(name, held, clear);
        }

        private static bool Add(string name, Func<int> held, Action clear)
        {
            lock (Gate) Entries.Add(new Entry { Name = name, Held = held, Clear = clear });
            return true;
        }

        /// <summary>A world mission is about to open: nothing of it exists yet.</summary>
        public static void WorldOpening() => Run("is about to open");

        /// <summary>The world mission ends.</summary>
        public static void WorldEnded() => Run("ended");

        private static void Run(string when)
        {
            if (!BattleSettings.WorldStaticsClear) return;
            Entry[] list;
            lock (Gate) list = Entries.ToArray();
            int failed = 0, dropped = 0;
            string firstFailure = null;
            var held = new StringBuilder();
            for (int i = 0; i < list.Length; i++)
            {
                try
                {
                    int n = list[i].Held != null ? list[i].Held() : 0;
                    list[i].Clear();
                    if (n > 0)
                    {
                        dropped++;
                        if (held.Length > 0) held.Append(", ");
                        held.Append(list[i].Name).Append(' ').Append(n);
                    }
                }
                catch (Exception e)
                {
                    failed++;
                    if (firstFailure == null) firstFailure = $"{list[i].Name}: {e.GetType().Name}: {e.Message}";
                }
            }
            Runs++;
            LastRun = $"{list.Length} per-world statics cleared as the world {when}; {dropped} held something" +
                      (dropped > 0 ? $": {held}" : "") + (failed > 0 ? $"; {failed} FAILED, the first {firstFailure}" : "");
            Log.Info("world statics: " + LastRun + " (world_statics_clear)");
        }
    }
}
