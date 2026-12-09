using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Lords and companions as captains (battle_captains; parity audit F14). GeneralsAndCaptainsAssignmentLogic's rule, for a fight whose men come up over seconds and
    /// on teams that outlive it: native's logic runs once, at OnBattleSideSpawned, and sets a general's formation from a deployment plan the world has not got. So,
    /// every 2 s of the fight, a formation with men and no captain gets the best hero who leads none (native's order: the campaign's sergeant score; one
    /// on a horse leads riders, one on foot foot, then anyone), and Formation.Captain is what native's perks and the XP model read. A fallen captain's formation gets the next hero.
    /// The enemy's leader is its team's GeneralAgent; the player stays his own. No general's formation or bodyguard (they need the plan, and the enemy's
    /// formations only exist with enemy_formations; without it the enemy has a general and no one to lead). Captains are cleared at the fight's end,
    /// the teams being the world's. Not run in game (2026-11-01).
    /// </summary>
    public partial class OpenWorldBattles
    {
        private const float CaptainsEvery = 2f;

        /// <summary>Tests and logs: captaincies given.</summary>
        public static int CaptainsGiven;

        /// <summary>Tests and logs: heroes passed over as not fit to lead (no health, or not on the team: see <see cref="CanLead"/>),
        /// counted once a man a fight; formation moves that threw anyway (each logged up to three times); and rounds that threw.</summary>
        public static int CaptainsPassedOver, CaptainMovesThrew, CaptainRoundsThrew;

        /// <summary>Tests: the captains' counters on one line.</summary>
        public static string CaptainsCounts() =>
            $"captains: {CaptainsGiven} captaincies given; heroes passed over as not fit to lead (no health or not on their team) {CaptainsPassedOver}; " +
            $"formation moves that threw {CaptainMovesThrew}; rounds that threw {CaptainRoundsThrew}";
        private static readonly HashSet<int> _passedOver = new HashSet<int>();   // (agent indices: no mission kept alive)

        /// <summary>Tests: who leads the player's fight's formations.</summary>
        public IEnumerable<string> CaptainsReport()
        {
            Battle b = _battles.Values.FirstOrDefault(x => x.PlayerFight);
            if (b == null) yield break;
            foreach (Team t in new[] { b.AttackerTeam, b.DefenderTeam })
            {
                if (t == null) continue;
                foreach (Formation f in t.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0))
                    yield return $"{(t == Mission.PlayerTeam ? "yours" : "theirs")} {f.FormationIndex} {f.CountOfUnits} men: {f.Captain?.Name ?? "no captain"}";
                yield return $"{(t == Mission.PlayerTeam ? "your" : "their")} general: {t.GeneralAgent?.Name ?? "none"}";
            }
        }

        private void CaptainsTick(Battle b, float dt)
        {
            if (!b.PlayerFight || b.Quest != null) return;
            if ((b.CaptainsIn -= dt) > 0f) return;
            b.CaptainsIn = CaptainsEvery;
            try
            {
                foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender }) CaptainsOf(b, side);
            }
            catch (Exception e)
            {
                CaptainRoundsThrew++;
                if (_fallThrew++ < 6) Log.Info($"battles: captains threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }

        private void CaptainsOf(Battle b, BattleSideEnum side)
        {
            Team team = side == BattleSideEnum.Attacker ? b.AttackerTeam : b.DefenderTeam;
            if (team == null) return;
            Agent me = Mission.MainAgent;
            List<Agent> heroes = b.Fighters.Where(f => f.Side == side && f.Troop.IsHero && f.Agent != me && f.Agent.IsActive() && !f.Agent.IsRunningAway && CanLead(f.Agent, team, side))
                .OrderByDescending(f => SergeantScore(f.Troop)).Select(f => f.Agent).ToList();
            if (team != Mission.PlayerTeam && (team.GeneralAgent == null || !CanLead(team.GeneralAgent, team)))
            {
                Hero leader = b.Event.GetMapEventSide(side).LeaderParty?.LeaderHero;
                Agent general = heroes.FirstOrDefault(a => leader != null && a.Character == leader.CharacterObject) ?? heroes.FirstOrDefault();
                if (general != null)
                {
                    general.SetCanLeadFormationsRemotely(true);
                    team.GeneralAgent = general;
                    if (!b.CaptainTeams.Contains(team)) b.CaptainTeams.Add(team);
                    Log.Info($"battles: {general.Name} is the general of the {side} side");
                }
            }
            if (heroes.Count == 0) return;
            var open = team.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0 && f.FormationIndex < FormationClass.NumberOfRegularFormations && (f.Captain == null || !CanLead(f.Captain, team))).ToList();
            if (open.Count == 0) return;
            var leading = new HashSet<Agent>(team.FormationsIncludingEmpty.Where(f => f.Captain != null).Select(f => f.Captain));
            foreach (Agent hero in heroes.Where(h => !leading.Contains(h)))
            {
                if (open.Count == 0) break;
                Formation pick = open.Where(f => f.CalculateHasSignificantNumberOfMounted == hero.HasMount).OrderByDescending(f => f.CountOfUnits).FirstOrDefault()
                                 ?? open.OrderByDescending(f => f.CountOfUnits).First();
                open.Remove(pick);
                if (hero.Formation != pick && hero != team.GeneralAgent)
                {
                    try
                    {
                        if (hero.IsAIControlled && hero.HumanAIComponent == null) hero.AddComponent(new HumanAIComponent(hero));
                        hero.Formation = pick;
                        team.TriggerOnFormationsChanged(pick);
                        pick.QuerySystem.Expire();
                    }
                    catch (Exception e)
                    {
                        // (Not his captain: the move is half done -- native's setter adds him to the formation before the components'
                        // OnFormationSet -- and the rest of the round goes on, the other side's included.)
                        if (++CaptainMovesThrew <= 3)
                            Log.Info($"battles: moving {Who(hero)} into the {side} side's formation {pick.FormationIndex} threw {e.GetType().Name}: {e.Message} -- not made its captain\n{e.StackTrace}");
                        continue;
                    }
                }
                pick.Captain = hero;
                if (!b.CaptainTeams.Contains(team)) b.CaptainTeams.Add(team);
                CaptainsGiven++;
                Log.Info($"battles: {hero.Name} leads the {side} side's formation {pick.FormationIndex} ({pick.CountOfUnits} men)");
            }
        }

        /// <summary>A man fit to lead this team's men: active, with health, and on this team. Run 20261114_160412 (v1.5.7, encounter
        /// big1000): Derthert (#7) stood "active" at health 0 with no team -- a man killed whose removal never came (see
        /// WieldIndexGuard.Gone) -- and was picked as a captain; his formation move threw in NavalDLC's AgentNavalComponent.OnFormationSet
        /// (it reads Agent.Team.TeamSide), which ended that round for both sides, and the next round, the move half done, made him
        /// captain of 842 men. Nothing is read through such a man; a captain or general who becomes one is replaced. With
        /// <paramref name="side"/>, a hero passed over is counted (once a fight) and the first three are logged.</summary>
        private static bool CanLead(Agent a, Team team, BattleSideEnum? side = null)
        {
            bool fit;
            try { fit = a != null && a.IsActive() && a.Health > 0f && a.Team == team; }
            catch (Exception) { fit = false; }
            if (!fit && side != null && a != null && _passedOver.Add(a.Index) && ++CaptainsPassedOver <= 3)
                Log.Info($"battles: {Who(a)} passed over as a captain of the {side} side: not fit to lead");
            return fit;
        }

        private static string Who(Agent a)
        {
            try { return $"{a.Name} (#{a.Index}, team {(a.Team == null ? "none" : a.Team.Side.ToString())}, health {a.Health:F0}, state {a.State})"; }
            catch (Exception) { return "a man"; }
        }

        private static float SergeantScore(CharacterObject troop)
        {
            Hero hero = troop?.HeroObject;
            return hero == null || Campaign.Current == null ? 0f : Campaign.Current.Models.EncounterModel.GetCharacterSergeantScore(hero);
        }

        /// <summary>The fight's over: its captains and the enemy's general let go, before the teams go on to the next fight.</summary>
        private void ReleaseCaptains(Battle b)
        {
            if (b.CaptainTeams.Count > 0 || _passedOver.Count > 0) Log.Info($"battles: at the fight's end, {CaptainsCounts()} (so far)");
            _passedOver.Clear();
            foreach (Team team in b.CaptainTeams)
            {
                try
                {
                    foreach (Formation f in team.FormationsIncludingSpecialAndEmpty) f.Captain = null;
                    if (team != Mission.PlayerTeam) team.GeneralAgent = null;
                }
                catch (Exception e) { Log.Info($"battles: letting the captains go threw {e.GetType().Name}: {e.Message}"); }
            }
            b.CaptainTeams.Clear();
        }
    }
}
