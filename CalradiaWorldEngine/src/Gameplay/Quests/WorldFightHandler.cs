using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SandBox.Missions.MissionLogics;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Quests
{
    /// <summary>
    /// Town and village street fights in the world (VC4 pattern 3): native MissionFightHandler, which quests find with
    /// GetMissionBehavior&lt;MissionFightHandler&gt;() and start with StartCustomFight (Family Feud, Prodigal Son, Notable
    /// Wants Daughter Found). A town mission has one; the world gets this subclass (QuestScenes on). What differs here:
    /// <list type="bullet">
    /// <item>Mission.PlayerEnemyTeam -- the opponents' team -- is null in the world (OpenWorldBattles adds its teams
    /// without relations); here it is <see cref="QuestEnemy"/>, a team hostile only to the player's, so a street fight
    /// never mixes with a field battle's teams. Location characters of Enemy relation (Prodigal Son's thugs) spawn on it.</item>
    /// <item>The sides are scoped (StartCustomFightPrefix): only agents near the player, never a field battle's fighters
    /// (Prodigal Son takes "every agent of the player's team / every enemy of the player" mission-wide).</item>
    /// <item>A fighter faded out (the cast reconciled, a visit ended) has no killer, which native never counts: such a
    /// side empties here, and the fight ends instead of standing for ever.</item>
    /// <item>Afterwards every fighter goes back to the team object it had (native hands out new Team wrappers that the
    /// world's code doesn't know).</item>
    /// </list>
    /// </summary>
    public sealed class WorldFightHandler : MissionFightHandler
    {
        public static WorldFightHandler Instance => Mission.Current?.GetMissionBehavior<MissionFightHandler>() as WorldFightHandler;

        private static readonly AccessTools.FieldRef<MissionFightHandler, List<Agent>> PlayerSide = AccessTools.FieldRefAccess<MissionFightHandler, List<Agent>>("_playerSideAgents");
        private static readonly AccessTools.FieldRef<MissionFightHandler, bool> PlayerWon = AccessTools.FieldRefAccess<MissionFightHandler, bool>("_isPlayerSideWon");
        private static readonly AccessTools.FieldRef<MissionFightHandler, List<Agent>> OpponentSide = AccessTools.FieldRefAccess<MissionFightHandler, List<Agent>>("_opponentSideAgents");
        private static readonly PropertyInfo PlayerEnemyProp = AccessTools.Property(typeof(Mission.TeamCollection), "PlayerEnemy");

        public Team QuestEnemy { get; private set; }
        public int Fights { get; private set; }
        public int Refused { get; private set; }
        public int Ended { get; private set; }
        public bool? LastWon { get; private set; }
        private bool _ending;
        private readonly Dictionary<Agent, Team> _teamsBefore = new Dictionary<Agent, Team>();

        public override void AfterStart()
        {
            base.AfterStart();
            EnsureTeams();
        }

        /// <summary>The street fights' enemy team, and Mission.PlayerEnemyTeam pointing at it (again: siege code may move
        /// PlayerTeam, which recomputes it).</summary>
        public void EnsureTeams()
        {
            Mission m = Mission;
            if (m?.PlayerTeam == null) return;
            if (QuestEnemy == null)
            {
                QuestEnemy = m.Teams.Add(BattleSideEnum.Attacker, 0xFF902020u, 0xFFFFFFFFu, null, false, false, false);
                foreach (Team t in m.Teams.Where(t => t != QuestEnemy)) { t.SetIsEnemyOf(QuestEnemy, false); QuestEnemy.SetIsEnemyOf(t, false); }
                QuestEnemy.SetIsEnemyOf(m.PlayerTeam, true);
                m.PlayerTeam.SetIsEnemyOf(QuestEnemy, true);
                Log.Info($"quests: street-fight team made ({m.Teams.Count} teams in the world)");
            }
            if (m.PlayerEnemyTeam != QuestEnemy) PlayerEnemyProp?.SetValue(m.Teams, QuestEnemy);
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);
            if (!IsThereActiveFight()) return;
            List<Agent> ps = PlayerSide(this), os = OpponentSide(this);
            ps.RemoveAll(a => a == null || !a.IsActive());
            os.RemoveAll(a => a == null || !a.IsActive());
            if ((ps.Count == 0 || os.Count == 0) && !_ending)
            {
                _ending = true;
                PlayerWon(this) = os.Count == 0 && ps.Count > 0;   // opponents gone (faded, never fought): the player's side stands
                Log.Info($"quests: a street fight's side emptied without a killing blow ({ps.Count} / {os.Count}) -- ending it");
                BeginEndFight();
            }
        }

        // ---- MissionFightHandler.StartCustomFight (QuestScenes patches it) ----

        /// <summary>One street fight at a time (VANILLA_COMPLETENESS 4.3: the quest's own retry covers a refused one). Native
        /// MissionAlleyHandler starts its brawl on any hit of the player's on a gang member, a running fight or not.</summary>
        public static bool StartCustomFightPrefix(MissionFightHandler __instance, List<Agent> playerSideAgents, List<Agent> opponentSideAgents,
                                                  ref OnFightEndDelegate onFightEndDelegate)
        {
            if (!(__instance is WorldFightHandler w) || Agent.Main == null) return true;
            if (w.IsThereActiveFight())
            {
                w.Refused++;
                if (w.Refused <= 5) Log.Info($"quests: a street fight asked for while one is on -- refused ({playerSideAgents?.Count} / {opponentSideAgents?.Count})");
                return false;
            }
            w.EnsureTeams();
            w._ending = false;
            w.Fights++;
            OpenWorldBattles battles = w.Mission.GetMissionBehavior<OpenWorldBattles>();
            Vec3 me = Agent.Main.Position;
            float r = Interiors.Interiors.IsInside ? 40f : 60f;
            bool Out(Agent a) => a == null || !a.IsActive() || !a.IsHuman || (a != Agent.Main && a.Position.DistanceSquared(me) > r * r) || battles?.IsFighter(a) == true;
            int before = playerSideAgents.Count + opponentSideAgents.Count;
            playerSideAgents.RemoveAll(Out);
            opponentSideAgents.RemoveAll(Out);
            var fighters = playerSideAgents.Concat(opponentSideAgents).ToList();
            w._teamsBefore.Clear();
            foreach (Agent a in fighters) w._teamsBefore[a] = a.Team;
            Log.Info($"quests: street fight -- {playerSideAgents.Count} on the player's side, {opponentSideAgents.Count} against ({before - fighters.Count} far or in a field battle left out)");
            OnFightEndDelegate inner = onFightEndDelegate;
            onFightEndDelegate = won =>
            {
                w.Ended++;
                w.LastWon = won;
                foreach (KeyValuePair<Agent, Team> kv in w._teamsBefore)
                {
                    if (kv.Key.IsActive() && kv.Key.Team != kv.Value) kv.Key.SetTeam(kv.Value ?? Team.Invalid, true);
                }
                Mission m = Mission.Current;
                if (Agent.Main != null && m != null && Agent.Main.Team != m.PlayerTeam) Agent.Main.SetTeam(m.PlayerTeam, true);   // (Family Feud's betrayal: spectator team)
                w._teamsBefore.Clear();
                Log.Info($"quests: street fight over -- the player's side {(won ? "won" : "lost")}");
                inner?.Invoke(won);
            };
            return true;
        }
    }
}
