using System;
using System.Threading;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// Skill experience and the "defeated" event for the player's fights (switch hero_combat_xp). A native battle mission
    /// carries BattleAgentLogic, which on every hit calls SkillLevelingManager.OnCombatHit (the hero's weapon skill,
    /// Riding when mounted, Athletics on foot, Roguery for a sneak attack, the commander's Tactics) and on a hero's fall
    /// dispatches CharacterDefeated (the lords' remarks). The open world does not run it, so field battles, assaults on
    /// walls and halls, hideout raids and sea fights gave no skill XP at all (only the arena and the tournament did).
    /// <list type="bullet">
    /// <item><b>Which fights:</b> the player's own MapEvent (<see cref="MapEvent.PlayerMapEvent"/>), between two men of it --
    /// the same bounds as the troop scoring in OpenWorldBattles / SiegeAftermath. The arena, hunting, brawls and quest
    /// fights keep their own rules; fights of other parties shown near the player are the campaign's to settle.</item>
    /// <item><b>Hits:</b> BattleAgentLogic.OnScoreHit / EnemyHitReward, as native has them: a blocked blow or a team kill
    /// gives nothing, a mount's charge counts for its rider. A hero's hit is one OnCombatHit with the commander and
    /// captain native passes; a soldier's hit under the player's command is one Tactics XP for the player (what
    /// OnCombatHit gives its commander), counted and handed over once a frame.</item>
    /// <item><b>Threads:</b> the engine can raise the hit callbacks on its worker threads (mission worker callbacks;
    /// Gameplay/WorkerMarshal). So the callback only reads managed fields and puts the hit in a preallocated lock-free
    /// ring (a hero's hit: a handful a second) or bumps a counter; the campaign calls -- the XP, its level-up notices, the
    /// defeat event's listeners -- run on the main thread, in the mission tick. A full ring drops the hit (counted).
    /// The defeat comes through OnAgentRemoved, which WorkerMarshal already replays on the main thread.</item>
    /// </list>
    /// </summary>
    public class HeroCombatXp : MissionLogic
    {
        private const int Capacity = 1024;   // a power of two
        private const int Mask = Capacity - 1;

        private struct Hit
        {
            public int Ready;
            public Agent By, To;
            public CharacterObject Captain;
            public Hero Commander;
            public WeaponComponentData Weapon;
            public float Speed, Shot, Damage, Ratio;
            public bool Mounted, Fatal, Siege, Charge, Sneak, Under;
        }

        private static readonly Hit[] Ring = new Hit[Capacity];
        private static long _head, _tail;
        private static int _tactics;

        /// <summary>Hero hits given to OnCombatHit, soldiers' hits counted for Tactics, defeats dispatched, hits dropped (a full
        /// ring), hits left out by the gate.</summary>
        public static long Given, Counted, Defeats, Dropped, Outside;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private bool _on;   // (the switch, read once: the callback runs for every hit of the world)

        public override void AfterStart()
        {
            base.AfterStart();
            _on = BattleSettings.HeroCombatXp;
        }

        // ---- the callback (any thread): reads, then a ring slot or a counter

        public override void OnScoreHit(Agent affectedAgent, Agent affectorAgent, WeaponComponentData attackerWeapon, bool isBlocked, bool isSiegeEngineHit,
                                        in Blow blow, in AttackCollisionData collisionData, float damagedHp, float hitDistance, float shotDifficulty)
        {
            if (!_on || isBlocked || affectorAgent == null || affectedAgent == null) return;
            try
            {
                if (MobileParty.MainParty?.MapEvent == null) return;   // (the cheap test first: most of the world's hits are not a battle's)
                Agent by = affectorAgent;
                if (by.IsMount && by.RiderAgent != null) by = by.RiderAgent;
                if (!(by.Character is CharacterObject killer) || !(affectedAgent.Character is CharacterObject victim) || by.Team == null || affectedAgent.Team == null) return;
                if (by.Team.Side == affectedAgent.Team.Side) return;   // (native: a team kill gives nothing)
                if (!killer.IsHero)
                {
                    if (by.Team == Mission.PlayerTeam) Interlocked.Increment(ref _tactics);   // his captain's: the player commands the team
                    return;
                }
                float damage = Math.Min(blow.InflictedDamage, affectedAgent.HealthLimit);
                bool mounted = by.MountAgent != null;
                Hero commander = by.Team == Mission.PlayerTeam && by != Mission.MainAgent ? Hero.MainHero : null;
                Enqueue(new Hit
                {
                    By = by, To = affectedAgent, Captain = CaptainOf(by)?.CharacterObject, Commander = commander, Weapon = attackerWeapon,
                    Speed = blow.MovementSpeedDamageModifier, Shot = shotDifficulty, Damage = damage, Ratio = 0.5f * damage / affectedAgent.HealthLimit,
                    Mounted = mounted, Fatal = affectedAgent.Health < 1f, Siege = isSiegeEngineHit, Charge = mounted && blow.AttackType == AgentAttackType.Collision,
                    Sneak = collisionData.IsSneakAttack,
                    Under = commander != null && (commander != Hero.MainHero || by.Formation == null || !by.Formation.IsAIControlled),
                });
            }
            catch (Exception)
            {
                // (a half-built agent in the callback: this hit gives nothing)
            }
        }

        /// <summary>BattleAgentLogic.GetCaptain: the formation's captain, if he is a hero within the XP model's captain radius.</summary>
        private static Hero CaptainOf(Agent a)
        {
            Agent captain = a.Formation?.Captain;
            if (captain == null || !(captain.Character is CharacterObject c) || Campaign.Current == null) return null;
            return (captain.Position - a.Position).Length < Campaign.Current.Models.CombatXpModel.CaptainRadius ? c.HeroObject : null;
        }

        private static void Enqueue(Hit hit)
        {
            while (true)
            {
                long tail = Volatile.Read(ref _tail);
                if (tail - Volatile.Read(ref _head) >= Capacity)
                {
                    Interlocked.Increment(ref Dropped);
                    return;
                }
                if (Interlocked.CompareExchange(ref _tail, tail + 1, tail) != tail) continue;
                ref Hit slot = ref Ring[tail & Mask];
                slot = hit;
                Volatile.Write(ref slot.Ready, 1);
                return;
            }
        }

        // ---- the main thread

        public override void OnMissionTick(float dt)
        {
            if (!_on) return;
            MapEvent ev = MapEvent.PlayerMapEvent;
            int soldiers = Interlocked.Exchange(ref _tactics, 0);
            if (soldiers > 0 && ev != null)
            {
                Counted += soldiers;
                SkillLevelingManager.OnTacticsUsed(MobileParty.MainParty, soldiers);   // native: Ceiling(0.02 x 1) a hit, to the commander
            }
            long tail = Volatile.Read(ref _tail);
            while (_head < tail)
            {
                ref Hit slot = ref Ring[_head & Mask];
                if (Volatile.Read(ref slot.Ready) == 0) break;   // (a producer is still filling it)
                try
                {
                    if (ev != null && InBattle(slot.By, ev) && InBattle(slot.To, ev)) Award(in slot);
                    else Outside++;
                }
                catch (Exception e)
                {
                    Log.Info($"combat xp: a hit could not be given: {e.GetType().Name}: {e.Message}");
                }
                slot = default;
                Volatile.Write(ref _head, _head + 1);
            }
        }

        private static void Award(in Hit h)
        {
            var killer = (CharacterObject)h.By.Character;
            var victim = (CharacterObject)h.To.Character;
            SkillLevelingManager.OnCombatHit(killer, victim, h.Captain, h.Commander, h.Speed, h.Shot, h.Weapon, h.Ratio, CombatXpModel.MissionTypeEnum.Battle,
                h.Mounted, false, h.Under, h.Damage, h.Fatal, h.Siege, h.Charge, h.Sneak);
            Given++;
        }

        /// <summary>A man of the player's own MapEvent: the player, or one whose party is in it.</summary>
        private static bool InBattle(Agent a, MapEvent ev) =>
            a != null && (a == Agent.Main || (a.Origin?.BattleCombatant is PartyBase party && party.MapEvent == ev));

        /// <summary>BattleAgentLogic.OnAgentRemoved: a hero killed by a hero is a defeat (CharacterDefeated -- the lords' remarks).
        /// WorkerMarshal replays this on the main thread, a frame late; the characters are managed fields, still there.</summary>
        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow killingBlow)
        {
            if (!_on || agentState != AgentState.Killed || affectorAgent == null || affectedAgent == null) return;
            Hero lost = (affectedAgent.Character as CharacterObject)?.HeroObject, won = (affectorAgent.Character as CharacterObject)?.HeroObject;
            if (lost == null || won == null || lost == won) return;
            MapEvent ev = MapEvent.PlayerMapEvent;
            if (ev == null || !InBattle(affectedAgent, ev) || !InBattle(affectorAgent, ev)) return;
            Defeats++;
            Log.Info($"combat xp: {won.Name} defeated {lost.Name}");
            CampaignEventDispatcher.Instance.OnCharacterDefeated(won, lost);
        }
    }
}
