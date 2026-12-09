using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// COMBAT.md's third tier:
    /// <list type="bullet">
    /// <item><b>Feints</b> (combat_feints): AI men feint -- a small component on each AI fighter (OnAIInputSet, native's AI
    /// input hook) turns a windup to another direction once in a while (up to 15 % of windups, by melee skill), so the
    /// defender's block goes the wrong way. Native's own cancel (attack, then block) is the player's feint; any feint costs
    /// wind (3).</item>
    /// <item><b>Ambush</b> (combat_ambush): a player fight that starts at night against a party standing still, or
    /// against the player's own party standing still, catches that side unready: its men lose heart as they come in and
    /// take double shocks for 30 s (2.3's Ambush).</item>
    /// </list>
    /// </summary>
    public sealed partial class CombatMechanics
    {
        public static bool FeintsOn => BattleSettings.CombatFeints;
        public static bool AmbushOn => BattleSettings.CombatAmbush;

        public int Feints, PlayerFeints, AmbushesSprung, AmbushedMen, FeintComponents;
        /// <summary>Diagnostics: AI windups the feint components saw start, and how many reached the decision.</summary>
        public int FeintWindups, FeintDecisions;
        /// <summary>Tests: multiplies the AI feint chance.</summary>
        public static float FeintChanceScale = 1f;
        private readonly Dictionary<Team, float> _ambushShock = new Dictionary<Team, float>();
        private readonly HashSet<Agent> _ambushHit = new HashSet<Agent>();
        private bool _tier3Hooked;

        private void Tier3Start()
        {
            if (_tier3Hooked) return;
            _tier3Hooked = true;
            OpenWorldBattles.PlayerFightStarted += OnPlayerFightStarted;
        }

        private void Tier3End()
        {
            if (_tier3Hooked) OpenWorldBattles.PlayerFightStarted -= OnPlayerFightStarted;
            _tier3Hooked = false;
        }

        // ---------------------------------------------------------------- feints

        /// <summary>Every step: the feint component on an AI fighter in a fight; a feint by anyone (an attack's windup
        /// abandoned for a block or another direction) costs wind.</summary>
        private void StepFeints(Agent a, State s, Agent.ActionStage stage)
        {
            bool windup = s.LastStage == Agent.ActionStage.AttackReady || s.LastStage == Agent.ActionStage.AttackQuickReady;
            if (windup && (stage == Agent.ActionStage.Defend || stage == Agent.ActionStage.DefendParry))
            {
                if (StaminaOn && FeintsOn) Spend(a, s, 3f);
                if (a == Agent.Main) PlayerFeints++;
            }
            if (!a.IsAIControlled || s.FeintAttached || _t > s.InCombatUntil) return;
            s.FeintAttached = true;
            try
            {
                a.AddComponent(new FeintComponent(a, this));
                a.SetHasOnAiInputSetCallback(true);
                FeintComponents++;
            }
            catch (Exception e)
            {
                if (_failures++ < 5) Log.Info($"combat: a feint component failed: {e.Message}");
            }
        }

        internal void OnFeint(Agent a)
        {
            Feints++;
            if (StaminaOn) Spend(a, Get(a), 3f);
        }

        /// <summary>One AI fighter's feints, on native's AI input hook.</summary>
        private sealed class FeintComponent : AgentComponent
        {
            private readonly CombatMechanics _m;
            private readonly float _chance;
            private bool _windup, _decided, _feinting;
            private Agent.MovementControlFlag _to;

            public FeintComponent(Agent agent, CombatMechanics m) : base(agent)
            {
                _m = m;
                int skill = (agent.Character as BasicCharacterObject)?.GetSkillValue(DefaultSkills.OneHanded) ?? 0;
                _chance = MathF.Clamp(MathF.Clamp(skill / 300f, 0f, 1f) * 0.15f * FeintChanceScale, 0f, 1f);
            }

            public override void OnAIInputSet(ref Agent.EventControlFlag eventFlag, ref Agent.MovementControlFlag movementFlag, ref Vec2 inputVector)
            {
                // Tier 4: a read of the player's feint holds the guard against his new swing (no attack meanwhile).
                if (_m.ReadPlayerFeint(Agent, out Agent.MovementControlFlag guard))
                {
                    movementFlag = (movementFlag & ~(Agent.MovementControlFlag.AttackMask | Agent.MovementControlFlag.DefendMask)) | guard;
                    _windup = _decided = _feinting = false;
                    return;
                }
                if (!FeintsOn) return;
                Agent.MovementControlFlag attack = movementFlag & Agent.MovementControlFlag.AttackMask;
                if (attack == 0)
                {
                    _windup = _decided = _feinting = false;
                    return;
                }
                if (!_windup) { _windup = true; _decided = false; _m.FeintWindups++; }
                if (_feinting)
                {
                    movementFlag = (movementFlag & ~Agent.MovementControlFlag.AttackMask) | _to;   // the new direction, held
                    return;
                }
                if (_decided) return;
                // Decide early in the windup (native's AI holds a ready only briefly before it lets go: play:combat3 run 1
                // saw no feint in a 60 s duel deciding at 30 %), on a quick windup too.
                Agent.ActionStage stage = Agent.GetCurrentActionStage(1);
                if (stage != Agent.ActionStage.AttackReady && stage != Agent.ActionStage.AttackQuickReady || Agent.GetCurrentActionProgress(1) < 0.1f) return;
                _decided = true;
                _m.FeintDecisions++;
                if (MBRandom.RandomFloat >= _chance) return;
                _to = attack == Agent.MovementControlFlag.AttackLeft ? Agent.MovementControlFlag.AttackRight
                    : attack == Agent.MovementControlFlag.AttackRight ? Agent.MovementControlFlag.AttackLeft
                    : MBRandom.RandomFloat < 0.5f ? Agent.MovementControlFlag.AttackLeft : Agent.MovementControlFlag.AttackRight;
                _feinting = true;
                movementFlag = (movementFlag & ~Agent.MovementControlFlag.AttackMask) | _to;
                _m.OnFeint(Agent);
            }
        }

        // ---------------------------------------------------------------- ambush

        /// <summary>Whether a side's party was caught unready: night, and it was standing still (a camp, a halt).</summary>
        public static bool CaughtUnready(MobileParty p, bool night) => p != null && night && !p.IsMoving;

        private void OnPlayerFightStarted(MapEvent ev, Team attackers, Team defenders)
        {
            if (ev == null) return;
            int sprung = AmbushesSprung;
            if (AmbushOn)
            {
                bool night = Campaign.Current?.IsNight ?? false;
                MobileParty def = ev.DefenderSide?.LeaderParty?.MobileParty, att = ev.AttackerSide?.LeaderParty?.MobileParty;
                if (CaughtUnready(def, night) && defenders != null) SpringAmbush(defenders, def.Name?.ToString());
                else if (CaughtUnready(att, night) && attackers != null && ev.PlayerSide == BattleSideEnum.Attacker) SpringAmbush(attackers, att.Name?.ToString());
            }
            if (AmbushCoverOn && AmbushesSprung == sprung) AmbushFromCover(ev, attackers, defenders);   // (one ambush a fight)
        }

        /// <summary>The team is ambushed: each of its men loses heart as he comes into the fight (they spawn over a few
        /// seconds), and every shock hits them twice as hard for 30 s.</summary>
        public void SpringAmbush(Team team, string who, float shock = 15f)
        {
            if (!MoraleShockOn && !AmbushOn && !AmbushCoverOn) return;
            _ambushedUntil[team] = _t + 30f;
            _ambushShock[team] = shock;
            AmbushesSprung++;
            string side = team == Mission.PlayerTeam ? "Your men are" : $"{who ?? "The enemy"} is";
            Say(new TextObject($"{{=!}}{side} caught unready!"), 1f);
            Log.Info($"combat: ambush -- team {team.TeamIndex} ({who}) caught unready: morale -{shock:F0} as they come in, shocks doubled for 30 s");
        }

        private void StepAmbush(Agent a)
        {
            if (a.Team == null || !a.IsAIControlled || _ambushHit.Contains(a)) return;
            if (!_ambushShock.TryGetValue(a.Team, out float shock) || !_ambushedUntil.TryGetValue(a.Team, out float until) || _t > until) return;
            _ambushHit.Add(a);
            a.ChangeMorale(-shock);
            AmbushedMen++;
        }
    }
}
