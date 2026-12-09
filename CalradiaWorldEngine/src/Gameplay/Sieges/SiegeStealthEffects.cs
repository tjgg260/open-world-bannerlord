using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Stealth sieges, the campaign and assault side (SIEGE_WISHLIST section 1): what a successful night infiltration
    /// leaves behind, for the infiltration itself (not built yet) to plug into. Off unless <c>siege_stealth_effects=1</c>.
    /// <list type="bullet">
    /// <item><see cref="OpenGateForNextAssault"/>: remembered per besieged settlement (saved) until the next in-place
    ///   assault on it, whose start opens the outer gate natively (<see cref="OpenPendingGate"/>, from CampaignAssault);
    ///   SiegeAssault.Tick then enables the passage faces under it as for a gate the ram broke.</item>
    /// <item><see cref="SabotageEngine"/>: one deployed engine of that type burnt at once, natively
    ///   (SiegeEvent.BreakSiegeEngine on that side's ISiegeEventSide, the same call the camp's bombardment uses).</item>
    /// </list>
    /// Everything pending is dropped when the siege ends.
    /// </summary>
    public class SiegeStealthEffects : CampaignBehaviorBase
    {
        public static SiegeStealthEffects Instance { get; private set; }

        /// <summary>Besieged settlements whose outer gate an infiltrator will open at the next assault.</summary>
        private readonly HashSet<string> _openGate = new HashSet<string>();

        public SiegeStealthEffects()
        {
            Instance = this;
        }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSiegeEventEndedEvent.AddNonSerializedListener(this, OnSiegeEnded);
        }

        /// <summary>Saved as one string ("id,..."), as the module's other behaviours save.</summary>
        public override void SyncData(IDataStore dataStore)
        {
            string open = string.Join(",", _openGate);
            dataStore.SyncData("cwe_siegeStealthOpenGate", ref open);
            if (!dataStore.IsLoading) return;
            Instance = this;
            _openGate.Clear();
            foreach (string id in (open ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) _openGate.Add(id);
        }

        private void OnSiegeEnded(SiegeEvent siege)
        {
            string id = siege?.BesiegedSettlement?.StringId;
            if (id != null && _openGate.Remove(id)) Log.Info($"siege stealth: {id}'s siege ended -- the pending open gate is dropped");
        }

        /// <summary>A successful infiltration: the outer gate of this besieged settlement stands open when the next
        /// assault on it begins. False when the switch is off or the settlement is not under siege.</summary>
        public static bool OpenGateForNextAssault(Settlement s)
        {
            if (!BattleSettings.SiegeStealthEffects || Instance == null || s?.SiegeEvent == null) return false;
            Instance._openGate.Add(s.StringId);
            Log.Info($"siege stealth: {s.Name} ({s.StringId}) -- the outer gate will be open at the next assault");
            return true;
        }

        /// <summary>A successful sabotage: one deployed, finished engine of this type on this side is destroyed now.
        /// False when the switch is off, there is no siege, or that side has no such engine standing.</summary>
        public static bool SabotageEngine(Settlement s, BattleSideEnum side, SiegeEngineType type)
        {
            SiegeEvent siege = s?.SiegeEvent;
            if (!BattleSettings.SiegeStealthEffects || siege == null || type == null) return false;
            try
            {
                ISiegeEventSide target = siege.GetSiegeEventSide(side);
                int before = Standing(target, type);
                // BreakSiegeEngine takes the last active one of the type (deployed and not being redeployed); the
                // preparations are reset instead of broken.
                siege.BreakSiegeEngine(target, type);
                int after = Standing(target, type);
                bool done = type == DefaultSiegeEngineTypes.Preparations ? side == BattleSideEnum.Attacker : after < before;
                Log.Info($"siege stealth: sabotage at {s.Name}: {side} {type.StringId} {(done ? $"destroyed ({before} -> {after})" : "-- none standing")}");
                return done;
            }
            catch (Exception e)
            {
                Log.Info($"siege stealth: sabotage at {s.StringId} failed: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        private static int Standing(ISiegeEventSide side, SiegeEngineType type) =>
            side?.SiegeEngines?.DeployedSiegeEngines.Count(e => e != null && e.SiegeEngine == type && e.IsActive) ?? 0;

        /// <summary>From CampaignAssault right after SiegeAssault.Begin: a pending open gate for this settlement is
        /// used up -- the attackers' outer gate opens (CastleGate.OpenDoor; a gate disabled for the civilian mission
        /// stays shut, and is logged).</summary>
        internal static void OpenPendingGate(string settlementId, Team attackers)
        {
            if (Instance == null || settlementId == null || !Instance._openGate.Remove(settlementId)) return;
            try
            {
                CastleGate gate = (attackers?.TeamAI as TeamAISiegeComponent)?.OuterGate;
                if (gate == null)
                {
                    Log.Info($"siege stealth: {settlementId} -- an open gate was pending, but the assault has no outer gate");
                    return;
                }
                gate.OpenDoor();
                Log.Info($"siege stealth: {settlementId} -- the infiltrators opened the outer gate: {(gate.IsGateOpen ? "open" : $"still shut (gate {(gate.IsDisabled ? "disabled" : "enabled")})")}");
            }
            catch (Exception e)
            {
                Log.Info($"siege stealth: opening {settlementId}'s gate failed: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
