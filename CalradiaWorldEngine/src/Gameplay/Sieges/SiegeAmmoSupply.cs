using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Source.Missions.Handlers.Logic;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>Native AmmoSupplyLogic for an in-place siege that walks only the siege's own teams
    /// (BattleSettings.SiegeAmmoScoped).
    ///
    /// Native walks every team on the listed sides. In our one mission that includes the teams of any world battle
    /// shown next to the siege, so those men were refilled too. On 2026-11-09 (run 20261109_064519) the 3 s check
    /// threw a NullReferenceException half a second after such a battle spawned 134 men, and the game quit.
    ///
    /// The refill rule is native's: every 3 s, an AI agent's ammo goes back to its maximum less one. An agent that
    /// throws is skipped and counted, not fatal.
    ///
    /// Being a subclass, GetMissionBehavior&lt;AmmoSupplyLogic&gt;() still finds it. Arrow barrels'
    /// IsAgentEligibleForAmmoSupply is the base method on the Defender side, as before.</summary>
    public sealed class SiegeAmmoSupply : AmmoSupplyLogic
    {
        private readonly List<Team> _teams;
        private BasicMissionTimer _timer;
        public static int Refills, Faults, Checks;

        public SiegeAmmoSupply(List<Team> teams) : base(new List<BattleSideEnum> { BattleSideEnum.Defender })
        {
            _teams = teams ?? new List<Team>();
        }

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            _timer = new BasicMissionTimer();
        }

        public override void OnMissionTick(float dt)
        {
            if (_timer == null || !(_timer.ElapsedTime > 3f)) return;
            _timer.Reset();
            Checks++;
            foreach (Team team in _teams)
            {
                if (team?.ActiveAgents == null) continue;
                foreach (Agent agent in team.ActiveAgents)
                {
                    try { Refill(agent); }
                    catch (System.Exception e)
                    {
                        if (Faults++ < 5) Log.Info($"siege ammo: an agent skipped ({e.GetType().Name}: {e.Message})");
                    }
                }
            }
        }

        private static void Refill(Agent agent)
        {
            if (agent == null || !agent.IsAIControlled || agent.Equipment == null) return;
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
            {
                MissionWeapon w = agent.Equipment[i];
                if (w.IsEmpty || !w.IsAnyAmmo()) continue;
                short max = w.ModifiedMaxAmount;
                short target = max > 1 ? (short)(max - 1) : max;
                if (w.Amount < target)
                {
                    agent.SetWeaponAmountInSlot(i, target, enforcePrimaryItem: false);
                    Refills++;
                }
            }
        }

        public static string Report() => $"siege ammo (scoped): {Checks} checks, {Refills} refills, {Faults} agents skipped";

        public static void Reset() { Refills = 0; Faults = 0; Checks = 0; }
    }
}
