using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Society
{
    /// <summary>
    /// Parley before battle (WISHLIST_SOCIETY_WAR.md section 6; battle_settings <c>society_parley</c>). When a party led
    /// by a lord is about to fight the player in the open, OpenWorldBattles asks <see cref="Holds"/> first: the hosts
    /// stand (the campaign holds the encounter: the MapEvent waits for the player's battle), the enemy leader rides out
    /// to the midpoint, and the player may ride out and talk to them (the native Talk prompt). The parley's lines:
    /// <list type="bullet">
    /// <item>"Yield" -- an AI lord may surrender, rarely: only to a host three times as strong or more, less if valorous,
    /// more if calculating or friendly, half as likely with friends of theirs within 5 km (<see cref="SurrenderChance"/>).
    /// Accepted: the native EnemySurrender path (prisoners, loot) through the encounter menu.</item>
    /// <item>Champions' single combat between the lines: binding (the loser's host leaves the field: the encounter ends,
    /// the enemy will not attack the player for a day) or for honour (the battle follows; the winner's side +15 morale,
    /// the loser's -15). Both champions are immortal for the bout: it ends when one is down to a quarter of their health
    /// -- a beaten champion is spared, as was customary. Both hosts hold their ground meanwhile.</item>
    /// <item>Safe passage for gold, when the enemy is the stronger host.</item>
    /// <item>Nothing more to say: the battle.</item>
    /// </list>
    /// The stand-off ends in battle when the player strikes one of the enemy, walks 300 m away, rides at them past the leader (said on screen), or after 90 s. Decisions
    /// taken: AI lords may surrender to a far stronger army, rarely (1); a duel may bind the outcome, as agreed in the
    /// talk (2); every lord-led battle gets a stand-off, which the player skips by attacking (3). Not yet: AI leaders
    /// calling a parley themselves, champions other than the two leaders, the stand-off banner on screen.
    /// </summary>
    public class Parley : MissionLogic
    {
        public enum Phase { None, Standing, Talking, Riding, Duel, Done }
        public enum Result { None, Fight, Surrender, EnemyWithdraws, PlayerWithdraws, Honour, Leave }

        public static Parley Instance => Mission.Current?.GetMissionBehavior<Parley>();

        private const float StandOffSeconds = 90f, WalkAwayMetres = 300f, DuelSeconds = 180f, DuelDownShare = 0.25f;

        public Phase Now { get; private set; }
        public Result Outcome { get; private set; }
        public MobileParty Enemy { get; private set; }
        public Hero Leader { get; private set; }
        public Agent LeaderAgent { get; private set; }
        public bool BindingDuel { get; private set; }
        public int SafePassagePrice { get; private set; }
        public Agent DuelWinner { get; private set; }

        // ---- stats (tests)
        public int StandOffs { get; private set; }
        public int Talks { get; private set; }
        public int Duels { get; private set; }
        public string LastEvent { get; private set; }

        private float _t, _since, _duelSince;
        private bool _struck, _spawnedLeader, _surrenderAsked, _leaveAsked;
        private float _gap;   // the distance between the hosts when the stand-off began
        private Vec2 _midpoint;
        private Team _leaderTeamBefore;
        private readonly List<(Formation F, MovementOrder Order)> _heldFormations = new List<(Formation, MovementOrder)>();
        private readonly Dictionary<BattleSideEnum, float> _morale = new Dictionary<BattleSideEnum, float>();
        private bool _moraleFight;
        /// <summary>The talk's choice, applied when the talk ends.</summary>
        private Result _chosen;

        // ------------------------------------------------------------------ OpenWorldBattles' question

        /// <summary>From OpenWorldBattles, before it starts the player's fight (ev may be null: the battle not started
        /// yet). True while the hosts stand: the fight waits.</summary>
        public static bool Holds(MapEvent ev, PartyBase other)
        {
            Parley p = Instance;
            if (p == null || !BattleSettings.SocietyParley) return false;
            try { return p.HoldsBody(ev, other); }
            catch (Exception e)
            {
                Log.Info($"parley: {e.GetType().Name}: {e.Message}");
                p.Finish(Result.Fight, "parley failed");
                return false;
            }
        }

        private bool HoldsBody(MapEvent ev, PartyBase other)
        {
            MobileParty enemy = (other ?? (ev != null ? ev.GetMapEventSide(ev.PlayerSide.GetOppositeSide()).LeaderParty : null))?.MobileParty;
            if (Now == Phase.Done) return Enemy == enemy ? false : Begin(ev, enemy);
            if (Now == Phase.None) return Begin(ev, enemy);
            if (Enemy != enemy) { Finish(Result.Fight, "another enemy"); return false; }
            return Now != Phase.Done;
        }

        private bool Begin(MapEvent ev, MobileParty enemy)
        {
            if (enemy?.LeaderHero == null || !enemy.IsLordParty || (ev != null && (ev.EventType != MapEvent.BattleTypes.FieldBattle || ev.IsNavalMapEvent))) return false;
            if (enemy.IsCurrentlyAtSea || MobileParty.MainParty.IsCurrentlyAtSea) return false;
            if (ev != null && ev.GetMapEventSide(ev.PlayerSide).LeaderParty != PartyBase.MainParty) return false;   // a battle the player joined: not theirs to parley
            if (Ambush.Ambushes.Instance?.JustSprang(enemy) == true) return false;   // an ambush (either way): straight to the fight   // a meeting at sea: the naval fight gate's (no stand-off on the water)
            Agent me = Mission.MainAgent;
            if (me == null) return false;
            Now = Phase.Standing;
            Outcome = Result.None;
            _chosen = Result.None;
            Enemy = enemy;
            Leader = enemy.LeaderHero;
            _since = _t;
            _struck = false;
            _surrenderAsked = false;
            _leaveAsked = false;
            StandOffs++;
            Vec2 enemyAt = LivingWorld.MapToScene(enemy.Position.ToVec2());
            _gap = (me.Position.AsVec2 - enemyAt).Length;
            _midpoint = (me.Position.AsVec2 + enemyAt) * 0.5f;
            LeaderAgent = FindOrSpawnLeader(enemyAt);
            if (LeaderAgent != null)
            {
                Party.PartyPresence.Held.Add(LeaderAgent);
                MoveTo(LeaderAgent, _midpoint + (enemyAt - _midpoint).Normalized() * 6f);
            }
            float ratio = Strength(MobileParty.MainParty) / Math.Max(1f, Strength(enemy));
            SafePassagePrice = (int)(Math.Round(Math.Max(200f, Strength(enemy) * 4f) / 50f) * 50f);
            LastEvent = $"stand-off with {enemy.Name} (led by {Leader.Name}; your host / theirs {ratio:F2})";
            InformationManager.DisplayMessage(new InformationMessage($"Parley: both hosts hold. {Leader.Name} rides out between the lines -- ride out and talk, or attack.", Color.FromUint(0xFFE0D080)));
            Log.Info($"parley: {LastEvent}; leader {(LeaderAgent != null ? (_spawnedLeader ? "rides out (spawned)" : "rides out") : "NOT in the world")}");
            return true;
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_moraleFight && !OpenWorldCampaignContext.InPlayerFight && _t - _since > 5f) { _moraleFight = false; _morale.Clear(); }
            if (Now == Phase.Done && PlayerEncounter.Current == null) Now = Phase.None;   // the next encounter may parley again
            if (Now == Phase.None || Now == Phase.Done) return;
            try { Tick(); }
            catch (Exception e)
            {
                Log.Info($"parley: tick failed: {e.GetType().Name}: {e.Message}");
                Finish(Result.Fight, "parley failed");
            }
        }

        private void Tick()
        {
            Agent me = Mission.MainAgent;
            if (Enemy == null || !Enemy.IsActive || PlayerEncounter.Current == null) { Finish(Result.None, "the encounter is gone"); return; }
            switch (Now)
            {
                case Phase.Standing:
                    if (_struck) { Finish(Result.Fight, "the player struck first", "You struck first: the parley is over."); return; }
                    // Riding at them (past the leader, who stands at the middle between the hosts) is the same as a blow.
                    if (me != null && _gap >= 100f && (me.Position.AsVec2 - LivingWorld.MapToScene(Enemy.Position.ToVec2())).Length < _gap * 0.5f - 30f)   // (only where the hosts began well apart: native engages within 25 m)
                    { Finish(Result.Fight, "the player rode at them", "You ride at them: the parley is over."); return; }
                    if (_t - _since > StandOffSeconds) { Finish(Result.Fight, "the stand-off ran out"); return; }
                    if (me != null && (me.Position.AsVec2 - LivingWorld.MapToScene(Enemy.Position.ToVec2())).Length > WalkAwayMetres) { Finish(Result.Fight, "the player walked away"); return; }
                    if (Campaign.Current.ConversationManager.IsConversationInProgress && Campaign.Current.ConversationManager.OneToOneConversationHero == Leader) Now = Phase.Talking;
                    break;
                case Phase.Talking:
                    if (!Campaign.Current.ConversationManager.IsConversationInProgress) AfterTalk();
                    break;
                case Phase.Riding:
                    // Both to the midpoint; the bout starts when both are near it (or 40 s on).
                    if (LeaderAgent == null || !LeaderAgent.IsActive() || me == null) { Finish(Result.Fight, "no champion"); return; }
                    MoveTo(LeaderAgent, _midpoint);
                    bool near = (me.Position.AsVec2 - _midpoint).Length < 25f && (LeaderAgent.Position.AsVec2 - _midpoint).Length < 25f;
                    if (near || _t - _duelSince > 40f) StartDuel(me);
                    break;
                case Phase.Duel:
                    if (_t - _duelSince > DuelSeconds) EndDuel(null);
                    break;
            }
        }

        // ------------------------------------------------------------------ the talk

        /// <summary>The parley talk is this conversation (its lines' condition).</summary>
        public static bool IsParleyTalk()
        {
            Parley p = Instance;
            return p != null && (p.Now == Phase.Standing || p.Now == Phase.Talking) && p.Leader != null &&
                   Campaign.Current.ConversationManager.OneToOneConversationHero == p.Leader;
        }

        private void AfterTalk()
        {
            Talks++;
            Result r = _chosen;
            Log.Info($"parley: the talk with {Leader?.Name} is over -- {r}");
            switch (r)
            {
                case Result.Surrender: Finish(Result.Surrender, $"{Leader?.Name} yields"); break;
                case Result.PlayerWithdraws: Finish(Result.PlayerWithdraws, $"safe passage bought for {SafePassagePrice}"); break;
                case Result.Leave: Finish(Result.EnemyWithdraws, $"{Leader?.Name} leaves this land"); break;
                case Result.EnemyWithdraws:
                case Result.Honour:
                    BindingDuel = r == Result.EnemyWithdraws;
                    Now = Phase.Riding;
                    _duelSince = _t;
                    InformationManager.DisplayMessage(new InformationMessage($"Single combat{(BindingDuel ? " -- the loser's host leaves the field" : ", for honour")}. Ride out to meet {Leader?.Name} between the lines."));
                    break;
                default: Finish(Result.Fight, "nothing more to say"); break;
            }
        }

        /// <summary>A lord's chance to yield: only to a host 3x as strong or more (rare by design).</summary>
        public static float SurrenderChance(MobileParty enemy, out string why)
        {
            float ratio = Strength(MobileParty.MainParty) / Math.Max(1f, Strength(enemy));
            Hero h = enemy.LeaderHero;
            why = $"strength ratio {ratio:F1}";
            if (ratio < 3f || h == null) return 0f;
            float p = Math.Min(0.6f, 0.1f + (ratio - 3f) * 0.15f);
            int valor = h.GetTraitLevel(DefaultTraits.Valor), calculating = h.GetTraitLevel(DefaultTraits.Calculating);
            p *= 1f - 0.3f * valor;
            if (calculating > 0) p *= 1.3f;
            p *= 1f + h.GetRelationWithPlayer() / 200f;
            Vec2 at = enemy.Position.ToVec2();
            bool help = MobileParty.All.Any(m => m != enemy && m.IsActive && m.IsLordParty && m.MapFaction == enemy.MapFaction && (m.Position.ToVec2() - at).Length * LivingWorld.Scale < 5000f);
            if (help) p *= 0.5f;
            why += $", valor {valor}, calculating {calculating}, relation {h.GetRelationWithPlayer():F0}{(help ? ", friends near" : "")}";
            return MathF.Clamp(p, 0f, 0.8f);
        }

        /// <summary>parley_more: a lord's chance to leave the land when told to, by a host that clearly outweighs his: from 1.5 times his
        /// strength; less if valorous, more if calculating, a little by the player's Charm and his regard for them.</summary>
        public static float LeaveChance(MobileParty enemy, out string why)
        {
            float ratio = Strength(MobileParty.MainParty) / Math.Max(1f, Strength(enemy));
            Hero h = enemy.LeaderHero;
            why = $"strength ratio {ratio:F1}";
            if (ratio < 1.5f || h == null) return 0f;
            float p = Math.Min(0.6f, 0.15f + (ratio - 1.5f) * 0.2f);
            int valor = h.GetTraitLevel(DefaultTraits.Valor), calculating = h.GetTraitLevel(DefaultTraits.Calculating);
            p *= 1f - 0.25f * valor;
            if (calculating > 0) p *= 1.3f;
            p += Hero.MainHero.GetSkillValue(DefaultSkills.Charm) / 800f + h.GetRelationWithPlayer() / 400f;
            why += $", valor {valor}, calculating {calculating}, relation {h.GetRelationWithPlayer():F0}";
            return MathF.Clamp(p, 0f, 0.8f);
        }

        public static float DuelChance(MobileParty enemy, bool binding)
        {
            Hero h = enemy.LeaderHero;
            if (h == null) return 0f;
            int valor = h.GetTraitLevel(DefaultTraits.Valor);
            float p = valor >= 1 ? 0.85f : valor == 0 ? 0.55f : 0.2f;
            if (!binding) p += 0.2f;
            float ratio = Strength(enemy) / Math.Max(1f, Strength(MobileParty.MainParty));
            if (binding && ratio > 1.5f) p *= 0.6f;   // why stake a winning host on one sword
            return MathF.Clamp(p, 0f, 0.95f);
        }

        public static float Strength(MobileParty p) => p == null ? 0f : p.Army != null && p.Army.LeaderParty == p ? p.Army.EstimatedStrength : p.Party.EstimatedStrength;

        internal static void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddDialogLine("cwe_parley_open", "start", "cwe_parley_terms", "{=!}{CWE_PARLEY_OPEN}", OpenCondition, null, 1100);
            starter.AddPlayerLine("cwe_parley_yield", "cwe_parley_terms", "cwe_parley_yield_reply", "{=!}Yield, and you and your men will be treated with honour.",
                () => !Instance._surrenderAsked, YieldConsequence);
            starter.AddDialogLine("cwe_parley_yield_yes", "cwe_parley_yield_reply", "close_window", "{=!}...We yield. Spare my men.", () => Instance._chosen == Result.Surrender, null);
            starter.AddDialogLine("cwe_parley_yield_no", "cwe_parley_yield_reply", "cwe_parley_terms", "{=!}Yield? To you? Never.", () => Instance._chosen != Result.Surrender, null);
            starter.AddPlayerLine("cwe_parley_leave", "cwe_parley_terms", "cwe_parley_leave_reply", "{=!}This land is not yours to ride. Leave it, or answer for it.",
                () => BattleSettings.ParleyMore && !Instance._leaveAsked && LeaveChance(Instance.Enemy, out _) > 0f, LeaveConsequence);
            starter.AddDialogLine("cwe_parley_leave_yes", "cwe_parley_leave_reply", "close_window", "{=!}...Very well. We will go. This is not the day for it.", () => Instance._chosen == Result.Leave, null);
            starter.AddDialogLine("cwe_parley_leave_no", "cwe_parley_leave_reply", "cwe_parley_terms", "{=!}You do not command me, and you do not command this road.", () => Instance._chosen != Result.Leave, null);
            starter.AddPlayerLine("cwe_parley_duel", "cwe_parley_terms", "cwe_parley_duel_reply", "{=!}Let us settle it, you and I, between the lines. The loser's host leaves the field.",
                null, () => Roll(Result.EnemyWithdraws, DuelChance(Instance.Enemy, true)));
            starter.AddPlayerLine("cwe_parley_honour", "cwe_parley_terms", "cwe_parley_duel_reply", "{=!}Single combat before the battle, for honour.",
                null, () => Roll(Result.Honour, DuelChance(Instance.Enemy, false)));
            starter.AddDialogLine("cwe_parley_duel_yes", "cwe_parley_duel_reply", "close_window", "{=!}So be it. Meet me between the lines.",
                () => Instance._chosen == Result.EnemyWithdraws || Instance._chosen == Result.Honour, null);
            starter.AddDialogLine("cwe_parley_duel_no", "cwe_parley_duel_reply", "cwe_parley_terms", "{=!}I'll not stake my men on one sword.",
                () => Instance._chosen != Result.EnemyWithdraws && Instance._chosen != Result.Honour, null);
            starter.AddPlayerLine("cwe_parley_pay", "cwe_parley_terms", "cwe_parley_paid", "{=!}Let us pass, and this purse is yours. ({CWE_PARLEY_PRICE}{GOLD_ICON})",
                () => Strength(Instance.Enemy) > Strength(MobileParty.MainParty), () => Instance._chosen = Result.PlayerWithdraws, 100,
                (out TextObject why) => { why = new TextObject("{=!}You do not have enough gold."); return Hero.MainHero.Gold >= Instance.SafePassagePrice; });
            starter.AddDialogLine("cwe_parley_paid_line", "cwe_parley_paid", "close_window", "{=!}Leave the purse. Go, before I change my mind.", null, null);
            starter.AddPlayerLine("cwe_parley_end", "cwe_parley_terms", "cwe_parley_end_line", "{=!}Then there is nothing more to say.", null, () => Instance._chosen = Result.Fight);
            starter.AddDialogLine("cwe_parley_end_reply", "cwe_parley_end_line", "close_window", "{=!}So be it. To your lines.", null, null);
        }

        private static bool OpenCondition()
        {
            if (!IsParleyTalk()) return false;
            Parley p = Instance;
            p.Now = Phase.Talking;
            MBTextManager.SetTextVariable("CWE_PARLEY_OPEN", $"You ride out under truce, {Hero.MainHero.Name}. Speak your terms -- my men are waiting.");
            MBTextManager.SetTextVariable("CWE_PARLEY_PRICE", p.SafePassagePrice);
            return true;
        }

        private static void YieldConsequence()
        {
            Parley p = Instance;
            p._surrenderAsked = true;
            float chance = SurrenderChance(p.Enemy, out string why);
            if (BattleSettings.SocietyForceSurrender) chance = 1f;
            bool yes = MBRandom.RandomFloat < chance;
            p._chosen = yes ? Result.Surrender : Result.None;
            Log.Info($"parley: asked {p.Leader.Name} to yield -- chance {chance:P0} ({why}): {(yes ? "yes" : "no")}");
        }

        private static void LeaveConsequence()
        {
            Parley p = Instance;
            p._leaveAsked = true;
            float chance = LeaveChance(p.Enemy, out string why);
            bool yes = MBRandom.RandomFloat < chance;
            p._chosen = yes ? Result.Leave : Result.None;
            Log.Info($"parley: told {p.Leader.Name} to leave this land -- chance {chance:P0} ({why}): {(yes ? "yes" : "no")}");
        }

        private static void Roll(Result r, float chance)
        {
            Parley p = Instance;
            if (BattleSettings.SocietyForceDuel) chance = 1f;
            bool yes = MBRandom.RandomFloat < chance;
            p._chosen = yes ? r : Result.None;
            Log.Info($"parley: proposed single combat ({r}) to {p.Leader.Name} -- chance {chance:P0}: {(yes ? "accepted" : "refused")}");
        }

        // ------------------------------------------------------------------ the bout

        /// <summary>Tests (and the talk): the bout between the player and the enemy leader, now.</summary>
        public void StartDuel(Agent me)
        {
            if (LeaderAgent == null || !LeaderAgent.IsActive()) { Finish(Result.Fight, "no champion"); return; }
            Team enemy = Mission.GetMissionBehavior<OpenWorldBattles>()?.EnemyTeam ?? Mission.PlayerEnemyTeam;
            if (enemy == null) { Finish(Result.Fight, "no enemy team"); return; }
            if ((LeaderAgent.Position - me.Position).Length > 30f)
            {
                Vec2 toward = (LeaderAgent.Position.AsVec2 - me.Position.AsVec2).Normalized();
                Vec2 spot = me.Position.AsVec2 + toward * 12f;
                LeaderAgent.TeleportToPosition(new Vec3(spot.x, spot.y, Mission.Scene.GetTerrainHeight(spot, true)));
            }
            Party.PartyPresence.Held.Add(LeaderAgent);
            LeaderAgent.DisableScriptedMovement();
            _leaderTeamBefore = LeaderAgent.Team;
            if (LeaderAgent.IsAIControlled && LeaderAgent.HumanAIComponent == null) LeaderAgent.AddComponent(new HumanAIComponent(LeaderAgent));
            LeaderAgent.SetTeam(enemy, true);
            LeaderAgent.SetWatchState(Agent.WatchState.Alarmed);
            LeaderAgent.SetAutomaticTargetSelection(true);
            LeaderAgent.SetMortalityState(Agent.MortalityState.Immortal);
            me.SetMortalityState(Agent.MortalityState.Immortal);
            // The player's own men hold where they are.
            _heldFormations.Clear();
            foreach (Formation f in Mission.PlayerTeam.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0))
            {
                _heldFormations.Add((f, f.GetReadonlyMovementOrderReference()));
                f.SetMovementOrder(MovementOrder.MovementOrderStop);
            }
            Now = Phase.Duel;
            _duelSince = _t;
            Duels++;
            DuelWinner = null;
            LastEvent = $"single combat with {Leader.Name} ({(BindingDuel ? "binding" : "for honour")})";
            InformationManager.DisplayMessage(new InformationMessage($"Single combat! {Leader.Name} against you -- both hosts look on.", Color.FromUint(0xFFE0D080)));
            Log.Info("parley: " + LastEvent);
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (Now == Phase.Standing && affectorAgent != null && affectorAgent == Mission.MainAgent && affectedAgent != null && Enemy != null &&
                (affectedAgent == LeaderAgent || Party.PartyPresence.Instance?.PartyOf(affectedAgent) == Enemy))
            {
                _struck = true;
                return;
            }
            if (Now != Phase.Duel || affectedAgent == null) return;
            if (affectedAgent != LeaderAgent && affectedAgent != Mission.MainAgent) return;
            if (affectedAgent.Health <= affectedAgent.HealthLimit * DuelDownShare) EndDuel(affectedAgent == LeaderAgent ? Mission.MainAgent : LeaderAgent);
        }

        /// <summary>The bout over: winner null is a draw (time ran out).</summary>
        public void EndDuel(Agent winner)
        {
            if (Now != Phase.Duel) return;
            DuelWinner = winner;
            Agent me = Mission.MainAgent;
            bool playerWon = winner != null && winner == me;
            RestoreAfterDuel();
            string who = winner == null ? "nobody" : playerWon ? "you" : Leader.Name.ToString();
            InformationManager.DisplayMessage(new InformationMessage($"The bout is over: {(winner == null ? "neither yields" : who + " win" + (playerWon ? "" : "s"))}."));
            Log.Info($"parley: single combat over -- winner {who}");
            if (winner == null) { Finish(Result.Fight, "a drawn bout"); return; }
            // The victor's choice: spare, let go, or (a binding bout: no battle follows) execute (combat_duel_mercy).
            if (playerWon) Combat.DuelMercy.Offer(Leader, LeaderAgent, executionAllowed: BindingDuel);
            if (BindingDuel) { Finish(playerWon ? Result.EnemyWithdraws : Result.PlayerWithdraws, playerWon ? $"{Leader.Name} is beaten: their host leaves" : "you are beaten: you leave the field"); return; }
            // For honour: the battle, with the bout's morale.
            BattleSideEnum mine = PartyBase.MainParty.Side == BattleSideEnum.None ? BattleSideEnum.Defender : PartyBase.MainParty.Side;
            _morale[mine] = playerWon ? 15f : -15f;
            _morale[mine.GetOppositeSide()] = playerWon ? -15f : 15f;
            _moraleFight = true;
            Finish(Result.Honour, playerWon ? "the bout is yours: your men take heart" : "the bout is lost: your men waver");
        }

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            if (!_moraleFight || _morale.Count == 0 || !agent.IsHuman || !OpenWorldCampaignContext.InPlayerFight) return;
            try
            {
                float d = agent.Team == Mission.PlayerTeam ? Get(PartyBase.MainParty.Side) : agent.Team != null && agent.Team.IsEnemyOf(Mission.PlayerTeam) ? Get(PartyBase.MainParty.Side.GetOppositeSide()) : 0f;
                if (d != 0f) agent.ChangeMorale(d);
            }
            catch (Exception) { }
        }

        private float Get(BattleSideEnum side) => _morale.TryGetValue(side, out float d) ? d : 0f;

        // ------------------------------------------------------------------ the end of it

        /// <summary>The stand-off gives way to the battle, on the player's word (Gameplay/Battle/FieldDeployment: a charge ordered while the hosts form up).</summary>
        public void BeginBattle(string why)
        {
            if (Now == Phase.Standing) Finish(Result.Fight, why);
        }

        /// <summary>The bout's holds undone: both mortal again, the lord back on his side, the player's formations following (idempotent).
        /// Also when the parley ends mid-bout (the encounter gone), or the player and the lord stayed Immortal.</summary>
        private void RestoreAfterDuel()
        {
            Agent me = Mission.MainAgent;
            if (LeaderAgent != null && LeaderAgent.IsActive())
            {
                LeaderAgent.SetMortalityState(Agent.MortalityState.Mortal);
                LeaderAgent.SetTeam(_leaderTeamBefore ?? Team.Invalid, true);
                LeaderAgent.SetWatchState(Agent.WatchState.Patrolling);
            }
            if (me != null && me.IsActive()) me.SetMortalityState(Agent.MortalityState.Mortal);
            foreach ((Formation f, MovementOrder order) in _heldFormations)
            {
                if (f.CountOfUnits > 0) f.SetMovementOrder(me != null ? MovementOrder.MovementOrderFollow(me) : order);
            }
            _heldFormations.Clear();
        }

        private void Finish(Result r, string why, string say = null)
        {
            Phase was = Now;
            if (was == Phase.Duel) RestoreAfterDuel();
            Now = Phase.Done;
            Outcome = r;
            if (LeaderAgent != null)
            {
                Party.PartyPresence.Held.Remove(LeaderAgent);
                if (LeaderAgent.IsActive())
                {
                    LeaderAgent.DisableScriptedMovement();
                    if (_spawnedLeader && r != Result.Fight && r != Result.Honour) LeaderAgent.FadeOut(false, true);
                }
            }
            LastEvent = $"{r}: {why}";
            Log.Info($"parley: over ({was} -> {r}) -- {why}");
            if (say != null) InformationManager.DisplayMessage(new InformationMessage(say, Color.FromUint(0xFFE04040)));
            try
            {
                switch (r)
                {
                    case Result.Surrender: ApplySurrender(); break;
                    case Result.EnemyWithdraws:
                    case Result.PlayerWithdraws: ApplyWithdrawal(r == Result.PlayerWithdraws); break;
                    case Result.Fight:
                    case Result.Honour:
                        InformationManager.DisplayMessage(new InformationMessage($"The parley is over. {Enemy?.Name} attack!", Color.FromUint(0xFFE04040)));
                        break;
                }
            }
            catch (Exception e) { Log.Info($"parley: applying {r} failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>The enemy yields: the native surrender (prisoners, loot) through the encounter menu.</summary>
        private void ApplySurrender()
        {
            if (PlayerEncounter.Current == null) return;
            if (MobileParty.MainParty.MapEvent == null) PlayerEncounter.StartBattle();
            PlayerEncounter.EnemySurrender = true;
            // One PlayerEncounter.Update only, the encounter menu's own (game_menu_encounter_on_init, run by the refresh or
            // the activation below). An Update here as well ran DoCaptureHeroes twice: two map conversations, two
            // ConversationEndOneShot handlers, and the second's _capturedHeroes.RemoveRange(-1) threw out of
            // EndConversation before native cleared the handlers -- every later EndConversation threw again
            // (integration run 2026-10-18).
            var menu = Campaign.Current.CurrentMenuContext;
            if (menu?.GameMenu?.StringId == "encounter") menu.Refresh();
            else TaleWorlds.CampaignSystem.GameMenus.GameMenu.ActivateGameMenu("encounter");
            InformationManager.DisplayMessage(new InformationMessage($"{Leader?.Name} yields to you."));
        }

        /// <summary>One host leaves the field: the encounter ends unfought, and the enemy leaves the player be for a day.</summary>
        private void ApplyWithdrawal(bool playerPays)
        {
            MobileParty enemy = Enemy;
            if (playerPays && Leader != null) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, Leader, SafePassagePrice);
            PlayerEncounter.LeaveEncounter = true;
            PlayerEncounter.Finish(false);
            if (enemy != null && enemy.IsActive)
            {
                enemy.Ai.SetDoNotAttackMainParty(24);
                if (!playerPays)
                {
                    Settlement home = enemy.MapFaction?.Settlements?.Where(s => s.IsFortification).OrderBy(s => (s.Position.ToVec2() - enemy.Position.ToVec2()).LengthSquared).FirstOrDefault();
                    if (home != null) enemy.SetMoveGoToSettlement(home, MobileParty.NavigationType.Default, false);
                }
            }
            InformationManager.DisplayMessage(new InformationMessage(playerPays ? $"You go your way. {enemy?.Name} let you pass." : $"{enemy?.Name} leave the field to you."));
        }

        // ------------------------------------------------------------------ helpers

        private Agent FindOrSpawnLeader(Vec2 enemyAt)
        {
            _spawnedLeader = false;
            CharacterObject c = Leader.CharacterObject;
            Agent a = Mission.Agents.FirstOrDefault(x => x.IsActive() && x.Character == c);
            if (a != null) return a;
            try
            {
                Agent me = Mission.MainAgent;
                Vec2 toward = (me.Position.AsVec2 - enemyAt).Normalized();
                Vec2 at2 = enemyAt + toward * 10f;
                Vec3 at = new Vec3(at2.x, at2.y, Mission.Scene.GetTerrainHeight(at2, true));
                var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c, -1, Enemy.Party.Banner, default))
                    .InitialPosition(in at).InitialDirection(in toward).Controller(AgentControllerType.AI);
                if (Leader.Clan != null) data.ClothingColor1(Leader.Clan.Color).ClothingColor2(Leader.Clan.Color2);
                a = Mission.SpawnAgent(data);
                a.SetWatchState(Agent.WatchState.Patrolling);
                _spawnedLeader = true;
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"parley: spawning {Leader.Name} failed: {e.Message}");
                return null;
            }
        }

        private void MoveTo(Agent a, Vec2 p)
        {
            Vec3 at = new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true));
            WorldPosition wp = new WorldPosition(Mission.Scene, at);
            a.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NoAttack);
        }
    }
}
