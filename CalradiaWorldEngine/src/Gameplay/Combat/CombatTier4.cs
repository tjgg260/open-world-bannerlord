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
    /// COMBAT.md's fourth tier (the third tier's "later" list), managed only:
    /// <list type="bullet">
    /// <item><b>Feint reads</b> (combat_feint_reads): the AI reads the player's feints. The player's feint is native's: a
    /// windup let go into a block, then a new swing. Native's AI blocks the new swing late, after its reaction time; a
    /// fighter facing the player within 4 m now gets one skill roll per swing after a feint (melee skill / 300 × 60 %,
    /// 5-60 %) to guard the new direction at once. The guard goes in through the AI input hook, the same component as
    /// the AI's own feints.</item>
    /// <item><b>Chamber feedback</b> (combat_chamber_feedback): chambers are native (ChamberBlocked). The chambered
    /// attacker now staggers (native act_stagger_left / _right) and loses 6 wind, and the player is told.</item>
    /// <item><b>Ambush from cover</b> (combat_ambush_cover): a fight started by a party in forest (the campaign's
    /// terrain at its face) against a party on the march catches the marching side unready, by day too. It uses tier 3's
    /// ambush (morale lost as the men come in, shocks doubled for 30 s), a little weaker (10).</item>
    /// </list>
    /// </summary>
    public sealed partial class CombatMechanics
    {
        public static bool FeintReadsOn => BattleSettings.CombatFeintReads;
        public static bool ChamberFeedbackOn => BattleSettings.CombatChamberFeedback;
        public static bool AmbushCoverOn => BattleSettings.CombatAmbushCover;

        /// <summary>Counters (tests and the log): AI guards that read a player's feint, rolls made, chambers.</summary>
        public int FeintReads, FeintReadRolls, Chambers;

        // The player's feint: a windup let go into a guard; the next windup within ReadWindow is the swing to read.
        private const float ReadWindow = 0.9f, ReadRange = 4f;
        private float _playerFeintAt = -10f;
        private bool _playerWindup;
        private int _playerSwing;               // counts the player's windups after a feint (one roll per man per swing)
        private Agent.UsageDirection _playerSwingDir = Agent.UsageDirection.None;
        private bool _readableSwing;
        private readonly Dictionary<Agent, int> _readRolled = new Dictionary<Agent, int>();
        private readonly HashSet<Agent> _readHeld = new HashSet<Agent>();

        private static ActionIndexCache? _actStaggerLeft, _actStaggerRight;   // at first use (HOTFIX row 51; see CombatAnims.Late)
        private static ActionIndexCache ActStaggerLeft => CombatAnims.Late(ref _actStaggerLeft, "act_stagger_left");
        private static ActionIndexCache ActStaggerRight => CombatAnims.Late(ref _actStaggerRight, "act_stagger_right");

        /// <summary>The player, every frame: his feints (windup into a guard) and the swing after one.</summary>
        private void StepPlayerFeintRead(Agent a, State s, Agent.ActionStage stage)
        {
            bool windup = stage == Agent.ActionStage.AttackReady || stage == Agent.ActionStage.AttackQuickReady;
            if (_playerWindup && (stage == Agent.ActionStage.Defend || stage == Agent.ActionStage.DefendParry)) _playerFeintAt = _t;
            if (windup && !_playerWindup)
            {
                // A new windup: readable if it follows a feint closely.
                _readableSwing = _t - _playerFeintAt < ReadWindow;
                if (_readableSwing) _playerSwing++;
                _readHeld.Clear();
            }
            if (windup)
            {
                Agent.UsageDirection d = a.GetAttackDirection();
                if (d >= Agent.UsageDirection.AttackUp && d <= Agent.UsageDirection.AttackRight) _playerSwingDir = d;
            }
            else if (stage != Agent.ActionStage.AttackRelease)
            {
                _readableSwing = false;
                _readHeld.Clear();
            }
            _playerWindup = windup;
        }

        /// <summary>For an AI man's input hook: the guard to hold against the player's swing after a feint, if he read it.</summary>
        internal bool ReadPlayerFeint(Agent ai, out Agent.MovementControlFlag guard)
        {
            guard = 0;
            if (!FeintReadsOn || !_readableSwing || _playerSwingDir == Agent.UsageDirection.None) return false;
            Agent me = Agent.Main;
            if (me == null || !me.IsActive() || !ai.IsEnemyOf(me)) return false;
            if (_readHeld.Contains(ai))
            {
                guard = ai.DefendDirectionToMovementFlag(MirrorGuard(_playerSwingDir));
                return true;
            }
            Vec3 toAi = ai.Position - me.Position;
            if (toAi.LengthSquared > ReadRange * ReadRange) return false;
            Vec2 flat = toAi.AsVec2;
            if (flat.LengthSquared < 0.01f) return false;
            flat = flat.Normalized();
            // The player swinging at him, and he facing the player.
            if (Vec2.DotProduct(me.LookDirection.AsVec2.Normalized(), flat) < 0.6f || Vec2.DotProduct(ai.LookDirection.AsVec2.Normalized(), -flat) < 0.4f) return false;
            if (_readRolled.TryGetValue(ai, out int swing) && swing == _playerSwing) return false;
            _readRolled[ai] = _playerSwing;
            FeintReadRolls++;
            var c = ai.Character as BasicCharacterObject;
            int skill = c == null ? 0 : Math.Max(c.GetSkillValue(DefaultSkills.OneHanded), Math.Max(c.GetSkillValue(DefaultSkills.TwoHanded), c.GetSkillValue(DefaultSkills.Polearm)));
            float chance = MathF.Clamp(skill / 300f * 0.6f, 0.05f, 0.6f) * FeintChanceScale;
            if (MBRandom.RandomFloat >= chance) return false;
            _readHeld.Add(ai);
            FeintReads++;
            guard = ai.DefendDirectionToMovementFlag(MirrorGuard(_playerSwingDir));
            if (_readRolled.Count > 400) _readRolled.Clear();
            return true;
        }

        public override void OnMeleeHit(Agent attacker, Agent victim, bool isCanceled, AttackCollisionData collisionData)
        {
            base.OnMeleeHit(attacker, victim, isCanceled, collisionData);
            if (!ChamberFeedbackOn || collisionData.CollisionResult != CombatCollisionResult.ChamberBlocked) return;
            if (attacker == null || !attacker.IsActive() || !attacker.IsHuman) return;
            try
            {
                Chambers++;
                if (StaminaOn) Spend(attacker, Get(attacker), 6f);
                if (!attacker.HasMount)
                {
                    ActionIndexCache act = MBRandom.RandomFloat < 0.5f ? ActStaggerLeft : ActStaggerRight;
                    if (CombatAnims.CanPlay(attacker, in act)) attacker.SetActionChannel(0, in act, ignorePriority: true);
                }
                if (attacker == Agent.Main) Say(new TextObject("{=!}Your blow is chambered -- you stagger!"), 2f);
                else if (victim == Agent.Main) Say(new TextObject("{=!}You chamber his blow!"), 2f);
            }
            catch (Exception e)
            {
                if (_failures++ < 5) Log.Info($"combat: chamber feedback failed: {e.Message}");
            }
        }

        /// <summary>Tier 3's fight start, for cover: a party attacking out of forest catches a marching party unready.</summary>
        private void AmbushFromCover(MapEvent ev, Team attackers, Team defenders)
        {
            if (!AmbushCoverOn || ev == null || attackers == null || defenders == null) return;
            MobileParty att = ev.AttackerSide?.LeaderParty?.MobileParty, def = ev.DefenderSide?.LeaderParty?.MobileParty;
            if (att == null || def == null || !InForest(att)) return;
            // The defender was marching (in the open or on a road): it walked into them.
            if (!def.IsMoving) return;
            SpringAmbush(defenders, def.Name?.ToString(), 10f);
            Log.Info($"combat: ambush from cover -- {att.Name} came out of the forest on {def.Name} on the march");
        }

        private static bool InForest(MobileParty p)
        {
            try
            {
                return Campaign.Current?.MapSceneWrapper != null && p.CurrentNavigationFace.IsValid() &&
                       Campaign.Current.MapSceneWrapper.GetFaceTerrainType(p.CurrentNavigationFace) == TerrainType.Forest;
            }
            catch (Exception) { return false; }
        }
    }
}
