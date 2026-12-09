using System;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// world_civilians_team (default 0, G3 11-13; HOTFIX_0_1_1 row 25, from npc-audit): one mission-wide team for the world's people,
    /// at peace with every team, so no fight's men take them for targets. In 0.1 about twenty spawners (Townsfolk, AlivePeople, Hunters,
    /// ports, ferries, ...) put their people on Mission.PlayerTeam, so every enemy of the player's took them as targets; in npc-audit's
    /// logged run a third to two thirds of 526 enemy men went after townsfolk. Native keeps such people off every side.
    /// <para>The team is a real one on side None (Mission.Teams.Add(BattleSideEnum.None)): native's SetRelations makes a None team no
    /// one's opponent, its agent-removal count skips side None, and IsEnemyOf works on it (Team.Invalid throws there). It is made at
    /// peace with every team that exists, both ways, and OpenWorldBattles.AfterAddTeam keeps it so for teams added later
    /// (CombatTier2's yield team is made the same way and ships). Made on first use, so a spawner that runs before OpenWorldBattles'
    /// own teams are set up still gets it.</para>
    /// <para>Spawners call <see cref="Or"/> with the team they use today: with the switch off it returns that team unchanged, so off is
    /// exactly 0.1.</para>
    /// </summary>
    public static class CiviliansTeam
    {
        private static Team _team;
        private static Mission _for;
        internal static readonly bool WorldStateTeam = WorldStatics.Register("CiviliansTeam._team", () => _team = null, () => _team != null ? 1 : 0);
        internal static readonly bool WorldStateFor = WorldStatics.Register("CiviliansTeam._for", () => _for = null, () => _for != null ? 1 : 0);
        public static int Made, Given;

        public static bool On => BattleSettings.WorldCiviliansTeam;

        /// <summary>The civilians' team (made on first use, on the main thread), or <paramref name="fallback"/> with the switch off or no
        /// mission.</summary>
        public static Team Or(Team fallback)
        {
            if (!On) return fallback;
            Team t = Get();
            if (t == null) return fallback;
            Given++;
            return t;
        }

        /// <summary>True when <paramref name="t"/> is the civilians' team (for code that sorts agents by team).</summary>
        public static bool Is(Team t) => t != null && _team != null && ReferenceEquals(t, _team) && ReferenceEquals(_for, Mission.Current);

        private static Team Get()
        {
            Mission m = Mission.Current;
            if (m == null) return null;
            if (_team != null && ReferenceEquals(_for, m) && m.Teams.Contains(_team)) return _team;
            try
            {
                _team = m.Teams.Add(BattleSideEnum.None, 0xFF9A8F7Au, 0xFFFFFFFFu, null, false, false, false);
                _for = m;
                foreach (Team other in m.Teams.Where(x => x != _team)) Peace(other);
                Made++;
                Log.Info($"civilians team: made (side None, at peace with {m.Teams.Count - 1} teams)");
                return _team;
            }
            catch (Exception e)
            {
                Log.Info("civilians team: could not be made, the spawners keep their own team: " + e.GetType().Name + ": " + e.Message);
                _team = null;
                _for = null;
                return null;
            }
        }

        /// <summary>OpenWorldBattles.AfterAddTeam: a team added after ours is at peace with it too.</summary>
        public static void OnTeamAdded(Team added)
        {
            if (added == null || _team == null || ReferenceEquals(added, _team) || !ReferenceEquals(_for, Mission.Current)) return;
            try { Peace(added); } catch (Exception) { }
        }

        private static void Peace(Team other)
        {
            other.SetIsEnemyOf(_team, false);
            _team.SetIsEnemyOf(other, false);
        }

        /// <summary>The world's end: forgotten (native clears the mission's teams).</summary>
        public static void Forget()
        {
            _team = null;
            _for = null;
        }

        // Hits that landed on a man outside every fight, struck by the player's fight: [by the player, by the player's side, by the
        // enemy]; and of them, on the civilians' team. Either arm (tests read on / off against each other). OnAgentHit may come on
        // a worker: Interlocked.
        private static readonly int[] OutsiderHits = new int[3], OnCivilians = new int[3];

        /// <summary>OpenWorldBattles.OnAgentHit: <paramref name="by"/> 0 = the player, 1 = his side, 2 = the enemy.</summary>
        public static void NoteOutsiderHit(int by, bool civilian)
        {
            if (by < 0 || by > 2) return;
            System.Threading.Interlocked.Increment(ref OutsiderHits[by]);
            if (civilian) System.Threading.Interlocked.Increment(ref OnCivilians[by]);
        }

        public static string Report() => $"world_civilians_team={(On ? 1 : 0)}: team {(_team != null ? "made" : "not made")} ({Made} made, handed to {Given} spawns); " +
            $"hits that landed on men outside every fight, struck by the player's fight: by the player {OutsiderHits[0]}, by his side {OutsiderHits[1]}, by the enemy {OutsiderHits[2]} " +
            $"(of them on the civilians' team {OnCivilians[0]} / {OnCivilians[1]} / {OnCivilians[2]})";
    }
}
