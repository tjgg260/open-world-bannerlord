using System;
using System.Collections.Generic;
using System.Linq;
using SandBox.GameComponents;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Morale, routing and retreat (battle_morale, battle_orders; parity audit F17, F18).
    /// <list type="bullet">
    /// <item><b>Why men never ran.</b> A man whose morale reaches 0 panics (CommonAIComponent.Panic), and it is native's MissionAgentPanicHandler that then
    /// retreats him; every native battle mission has one and the world never did. So the 4:1 rule's ChangeMorale(-100), the shock of a flank charge and a shown
    /// battle's beaten only set a flag: they fought on with morale 0 (read from the code; no run shows otherwise). <see cref="EnsurePanicHandler"/> adds native's handler.</item>
    /// <item><b>Where they go.</b> Nothing new: OpenWorldFlee's point 200 m off, away from the enemy. But CommonAIComponent fades a running man once he is at his point
    /// or outside the boundaries, and the world has none: <see cref="HoldRouters"/> has Scouts' CanRout refuse it for men, and LeaveField fades them, gently, clear of the
    /// enemy and out of the way of the eye, or after <see cref="RunningGiveUp"/> s.</item>
    /// <item><b>Falls shake the men near.</b> AgentMoraleInteractionLogic's rule, not the logic itself: it runs on native's workers, and a replay finds the man's
    /// formation cleared. Here from FallNoted, on the main thread, with native's own sums (SandboxBattleMoraleModel) and the fight's own casualty share
    /// (native's reads Mission's counts by Team.Side).</item>
    /// <item><b>An army breaks,</b> either side: a share of it gone and outnumbered, or its mean morale spent (<see cref="ArmyBreaks"/>). Its reserve leaves with it, counted routed. The player
    /// is never made to run.</item>
    /// </list>
    /// </summary>
    public partial class OpenWorldBattles
    {
        private const float MoraleRadius = 4f, RunningGiveUp = 60f, BreakOutnumbered = 2f, BreakLoss = 0.35f, BreakWorseOff = 1.2f, BreakMeanLoss = 0.2f;
        private const int MoraleMen = 10, BreakPerUpdate = 120;
        /// <summary>battle_rout_by_frame: BreakPerUpdate each half second, as men a second.</summary>
        private const float BreakPerSecond = BreakPerUpdate / 0.5f;

        /// <summary>Humans leave the field by LeaveField, not native's fade (read on the workers by Scouts.CanRout).</summary>
        public static volatile bool HoldRouters;

        /// <summary>Men of the player's fight who have left the field so far (tests).</summary>
        public int FledInPlayerFight => _battles.Values.Where(x => x.PlayerFight).Sum(x => x.Fled);
        /// <summary>Tests: how many left the field in the last player's fight to end.</summary>
        public static int LastFightFled;

        /// <summary>Tests: a side of the player's fight -- its AI men on the field who are not running, and those who are.</summary>
        public (int Standing, int Running) PlayerFightSideCensus(BattleSideEnum side)
        {
            int standing = 0, running = 0;
            Agent me = Mission.MainAgent;
            foreach (Battle b in _battles.Values)
            {
                if (!b.PlayerFight) continue;
                foreach (Fighter f in b.Fighters)
                {
                    if (f.Side != side || f.Agent == me || !f.Agent.IsActive() || !f.Agent.IsAIControlled) continue;
                    if (f.Agent.IsRunningAway) running++; else standing++;
                }
            }
            return (standing, running);
        }

        // ---- tests and logs
        public static int MoraleFalls, MoraleShaken, MoraleHeartened, MoraleFleeShocks, ArmiesBroken, GeneralRetreats;
        public static string LastArmyBreak = "";
        /// <summary>Tests: the side that broke last; the men a break has taken the nerve of so far, in how many batches (one side's men in one frame)
        /// and the most in one batch; native's flight callbacks for the player's fight by side (Defender, Attacker).</summary>
        public static BattleSideEnum LastBrokenSide = BattleSideEnum.None;
        public static int RoutMen, RoutBatches, RoutMostInBatch;
        public static readonly int[] FleeCallsBySide = new int[2];

        private readonly MBList<Agent> _nearby = new MBList<Agent>();
        private float _frameDt;   // this frame's dt (the first batch of a break, battle_rout_by_frame)
        private int _routThrew;

        private void EnsurePanicHandler()
        {
            if (!BattleSettings.BattleMorale && !BattleSettings.FightShownEnds) return;
            if (Mission.GetMissionBehavior<MissionAgentPanicHandler>() != null) return;
            Mission.AddMissionBehavior(new MissionAgentPanicHandler());
            Log.Info("battles: native's panic handler is in the mission (men whose morale is gone now run)");
        }

        /// <summary>A man down: those near him and in his formation lose heart, his killer and the enemies near take it (native's sums).</summary>
        private void MoraleOnFall(Battle b, Fighter f, Agent affected, Agent by, AgentState state, KillingBlow blow)
        {
            float factor = 1f + 2f * Math.Min(1f, b.Fallen[f.Side] / Math.Max(1f, (float)b.Total[f.Side]));
            float loss, gain;
            if (by != null && by.IsActive())
            {
                (ExplainedNumber lost, ExplainedNumber won) = SandboxBattleMoraleModel.CalculateMaxMoraleChangeDueToAgentIncapacitatedExplained(affected, state, by, in blow, factor);
                loss = Math.Max(0f, lost.ResultNumber);
                gain = Math.Max(0f, won.ResultNumber);
            }
            else
            {
                // (native's own sum assumes a killer: a man gone with none shakes those near as a blade's would.)
                float weight = affected.GetBattleImportance();
                loss = weight * 4f * 0.75f * factor;
                gain = 0f;
            }
            MoraleFalls++;
            Spread(b, f.Side, Gameplay.WorkerMarshal.PositionOf(affected).AsVec2, f.Home, by, loss, gain);
        }

        /// <summary>A man's nerve went (native's panic handler, on the main thread, his formation still his): the shock of it near him, and his cry.</summary>
        public override void OnAgentFleeing(Agent agent)
        {
            if (!BattleSettings.BattleMorale || agent == null || !agent.IsHuman || !_byAgent.TryGetValue(agent, out var x) || !x.Battle.PlayerFight) return;
            int sideIndex = (int)x.Fighter.Side;
            if (sideIndex >= 0 && sideIndex < FleeCallsBySide.Length) FleeCallsBySide[sideIndex]++;
            try
            {
                (float loss, float gain) = MissionGameModels.Current.BattleMoraleModel.CalculateMaxMoraleChangeDueToAgentPanicked(agent);
                Spread(x.Battle, x.Fighter.Side, agent.Position.AsVec2, agent.Formation, null, loss, gain);
                MoraleFleeShocks++;
                if (MBRandom.RandomFloat < 0.7f) agent.MakeVoice(SkinVoiceManager.VoiceType.Debacle, SkinVoiceManager.CombatVoiceNetworkPredictionType.NoPrediction);
            }
            catch (Exception e)
            {
                if (_fallThrew++ < 6) Log.Info($"battles: a flight's shock threw {e.GetType().Name}: {e.Message}");
            }
        }

        private void Spread(Battle b, BattleSideEnum side, Vec2 at, Formation home, Agent by, float maxLoss, float maxGain)
        {
            var model = MissionGameModels.Current.BattleMoraleModel;
            int lost = 0, won = 0;
            if (by != null && by.IsActive() && by.IsHuman && by.IsAIControlled && maxGain > 0f)
            {
                by.ChangeMorale(model.CalculateMoraleChangeToCharacter(by, maxGain));
                won++;
            }
            _nearby.Clear();
            Mission.GetNearbyAgents(at, MoraleRadius, _nearby);
            foreach (Agent a in _nearby)
            {
                if (lost >= MoraleMen && won >= MoraleMen) break;
                if (!a.IsActive() || !a.IsHuman || !a.IsAIControlled || a == by || !_byAgent.TryGetValue(a, out var x) || x.Battle != b) continue;
                if (x.Fighter.Side == side)
                {
                    if (lost >= MoraleMen || maxLoss <= 0f) continue;
                    a.ChangeMorale(-model.CalculateMoraleChangeToCharacter(a, maxLoss));
                    lost++;
                }
                else
                {
                    if (won >= MoraleMen || maxGain <= 0f) continue;
                    a.ChangeMorale(model.CalculateMoraleChangeToCharacter(a, maxGain));
                    won++;
                }
            }
            // The rest of the shock goes through his formation, wherever in it they stand.
            int units = home?.CountOfUnits ?? 0;
            for (int tries = 0; lost < MoraleMen && units > 0 && maxLoss > 0f && tries < MoraleMen * 2; tries++)
            {
                Agent a = home.GetUnitWithIndex(MBRandom.RandomInt(units));
                if (a == null || !a.IsActive() || !a.IsHuman || !a.IsAIControlled) continue;
                a.ChangeMorale(-model.CalculateMoraleChangeToCharacter(a, maxLoss));
                lost++;
            }
            MoraleShaken += lost;
            MoraleHeartened += won;
        }

        /// <summary>From KeepFightGoing, each half second once blows have fallen. A side may break: its men's nerve goes all at once (the panic
        /// handler runs them) and its reserve leaves with it.</summary>
        private void ArmyBreaks(Battle b, BattleSideEnum mine, BattleSideEnum theirs, Dictionary<BattleSideEnum, List<Fighter>> sides)
        {
            Agent me = Mission.MainAgent;
            bool playerUp = !_playerDown && me != null && me.IsActive();
            foreach (BattleSideEnum side in new[] { mine, theirs })
            {
                if (b.Breaking.Contains(side))
                {
                    if (BattleSettings.BattleRoutByFrame) RoutRefill(b, side, sides[side]);
                    else BreakMore(b, sides[side]);
                }
                if (b.Routed.Contains(side)) continue;
                int fit = 0, ai = 0;
                float morale = 0f;
                foreach (Fighter f in sides[side])
                {
                    if (f.Agent.IsRunningAway) continue;
                    fit++;
                    if (!f.Agent.IsAIControlled) continue;
                    ai++;
                    morale += f.Agent.GetMorale();
                }
                if (ai == 0) continue;
                int here = fit + b.Reserve[side].Count + (side == mine && playerUp ? 1 : 0);
                BattleSideEnum enemy = side.GetOppositeSide();
                int there = sides[enemy].Count(f => !f.Agent.IsRunningAway) + b.Reserve[enemy].Count + (enemy == mine && playerUp ? 1 : 0);
                float loss = 1f - here / Math.Max(1f, (float)b.Total[side]);
                float mean = morale / ai;
                float against = there / Math.Max(1f, (float)here);
                bool breaks = (against >= BreakOutnumbered && loss >= BreakLoss) || (against >= BreakWorseOff && loss >= BattleSettings.BattleMoraleBreakLoss) ||
                              (against >= 1f && loss >= BreakMeanLoss && mean < BattleSettings.BattleMoraleBreakMean);
                if (!breaks) continue;
                string why = $"{Names(b, side)}: {here} of {b.Total[side]} left, against {there}, mean morale {mean:F0}";
                BreakSide(b, side, sides[side], why);
                LastArmyBreak = why;
                LastBrokenSide = side;
                ArmiesBroken++;
                Log.Info($"battles: an army breaks -- {why}");
                Say(side == theirs ? $"{Names(b, side)} break and run!" : "Your men break and run!");
            }
        }

        private void BreakSide(Battle b, BattleSideEnum side, List<Fighter> men, string why)
        {
            b.Routed.Add(side);
            b.Breaking.Add(side);
            if (BattleSettings.BattleRoutByFrame)
            {
                RoutRefill(b, side, men);
                BreakSome(b.Rout[side], _frameDt);   // the first men go in the frame the army breaks, as ever
            }
            else BreakMore(b, men);
            ReserveLeaves(b, side);
        }

        /// <summary>The next men of a broken army lose their nerve, those nearest the enemy's blows first being as good as any: it goes through the army over
        /// seconds, and a thousand men's flee points (a navmesh walk each) are not asked for in one frame.</summary>
        private void BreakMore(Battle b, List<Fighter> men)
        {
            Agent me = Mission.MainAgent;
            int left = BreakPerUpdate;
            foreach (Fighter f in men)
            {
                if (left <= 0) break;
                if (f.Agent == me || !f.Agent.IsAIControlled || f.Agent.IsRunningAway || f.Agent.GetMorale() <= 0.01f) continue;
                if (f.Closing != null) { f.Agent.DisableScriptedMovement(); f.Closing = null; }
                f.Agent.ChangeMorale(-100f);
                left--;
            }
            RoutCount(BreakPerUpdate - left);
        }

        private static void RoutCount(int took)
        {
            if (took <= 0) return;
            RoutMen += took;
            RoutBatches++;
            if (took > RoutMostInBatch) RoutMostInBatch = took;
        }

        /// <summary>battle_rout_by_frame: the half-second update hands the frames its list and its 120 men. What the last list had left is dropped, as
        /// the update's own scan starts again from the top; the part of a man carried stays.</summary>
        private static void RoutRefill(Battle b, BattleSideEnum side, List<Fighter> men)
        {
            if (!b.Rout.TryGetValue(side, out RoutQueue q)) b.Rout[side] = q = new RoutQueue();
            q.Men = men;
            q.Next = 0;
            q.Left = BreakPerUpdate;
        }

        /// <summary>battle_rout_by_frame, every frame (before the half-second update): the breaking sides' next men. Only while the update itself would
        /// run the break (the player's fight, on, nobody held for a duel or a talk); otherwise what is left is dropped and the next update starts again.</summary>
        private void RoutStep(float dt)
        {
            foreach (Battle b in _battles.Values)
            {
                if (b.Rout.Count == 0) continue;
                if (!b.PlayerFight || b.PanelHow != null || b.Stood || !BattleSettings.BattleRoutByFrame) { b.Rout.Clear(); continue; }
                try
                {
                    foreach (RoutQueue q in b.Rout.Values) BreakSome(q, dt);
                }
                catch (Exception e)
                {
                    b.Rout.Clear();
                    if (_routThrew++ < 6) Log.Info($"battles: a breaking army's frame step threw {e.GetType().Name}: {e.Message}");
                }
            }
        }

        /// <summary>battle_rout_by_frame: this frame's men of a breaking side -- BreakMore's scan (the same order, the same men passed over) from where
        /// the last frame stopped: 240 a second with the part of a man carried, and never more than the update's 120 from one list, so the army goes at
        /// the rate it always did. A man is looked at once per list, as in the update's own scan: one who cannot panic (native puts his morale back to
        /// 0.01 and it recovers) is asked again at the next update, not the next frame. Men the frame has no room for are not owed to the next one.</summary>
        private void BreakSome(RoutQueue q, float dt)
        {
            q.Carry += BreakPerSecond * dt;
            int want = (int)q.Carry;
            if (want <= 0) return;
            q.Carry -= want;
            Agent me = Mission.MainAgent;
            int room = Math.Min(want, q.Left), took = 0;
            while (took < room && q.Next < q.Men.Count)
            {
                Fighter f = q.Men[q.Next++];
                // (the list is up to half a second old: a man may have fallen or left the field since)
                if (!f.Agent.IsActive() || f.Agent == me || !f.Agent.IsAIControlled || f.Agent.IsRunningAway || f.Agent.GetMorale() <= 0.01f) continue;
                if (f.Closing != null) { f.Agent.DisableScriptedMovement(); f.Closing = null; }
                f.Agent.ChangeMorale(-100f);
                took++;
            }
            q.Left -= took;
            RoutCount(took);
        }

        /// <summary>A side going: those still to come up do not, and count as having left the field.</summary>
        private void ReserveLeaves(Battle b, BattleSideEnum side)
        {
            foreach (var r in b.Reserve[side])
            {
                if (b.Native) { try { r.Origin?.SetRouted(true); } catch (Exception) { } }
                b.Fled++;
                HudRouted(b, side, r.Party, r.Troop);
            }
            b.Reserve[side].Clear();
        }

        /// <summary>battle_orders: the player's whole side leaves the field: native's Retreat to every formation (each man runs to OpenWorldFlee's point),
        /// the men in none and the reserve with them. He is not moved: riding clear himself ends the fight as ever ("escaped"). False: no fight.</summary>
        public bool OrderGeneralRetreat()
        {
            Battle b = _battles.Values.FirstOrDefault(x => x.PlayerFight);
            Team team = Mission.PlayerTeam;
            if (b == null || team == null) return false;
            BattleSideEnum mine = b.Event.PlayerSide;
            OrderController orders = team.PlayerOrderController;
            orders.SelectAllFormations();
            orders.SetOrder(OrderType.Retreat);
            Agent me = Mission.MainAgent;
            int loose = 0;
            foreach (Fighter f in b.Fighters.Where(x => x.Side == mine && x.Agent.IsActive() && x.Agent != me && x.Agent.IsAIControlled && x.Agent.Formation == null))
            {
                if (f.Closing != null) { f.Agent.DisableScriptedMovement(); f.Closing = null; }
                f.Agent.Retreat();
                loose++;
            }
            ReserveLeaves(b, mine);
            b.Routed.Add(mine);
            GeneralRetreats++;
            Log.Info($"battles: a general retreat ordered ({loose} men in no formation with them)");
            Say("You order a general retreat: your men leave the field. Ride clear of the enemy.");
            return true;
        }

        // ------------------------------------------------------------------ Gameplay/Battle/BattleChoices

        /// <summary>The player's side strikes its colours in the fight: native's surrender, and the encounter takes him prisoner. False: no fight.</summary>
        public bool SurrenderInFight()
        {
            Battle b = _battles.Values.FirstOrDefault(x => x.PlayerFight);
            if (b == null || b.Event.IsFinalized || !b.Native) return false;
            b.PanelDone = true;   // (no results to read: native's prisoner menus are next)
            TaleWorlds.CampaignSystem.Encounters.PlayerEncounter.PlayerSurrender = true;
            EndPlayerFight(b, "surrendered", b.Event.PlayerSide.GetOppositeSide());
            return true;
        }

        /// <summary>The enemy yields in the fight: native's surrender of theirs, and the encounter menu's prisoners and loot. False: no fight.</summary>
        public bool EnemyYieldsInFight()
        {
            Battle b = _battles.Values.FirstOrDefault(x => x.PlayerFight);
            if (b == null || b.Event.IsFinalized) return false;
            b.PanelDone = true;
            return EndPlayerFightNow(b.Event, true, "they yielded");
        }
    }
}
