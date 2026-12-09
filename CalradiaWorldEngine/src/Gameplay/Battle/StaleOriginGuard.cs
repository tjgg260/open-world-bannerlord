using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.Core;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// battle_stale_origin_guard (default 1; 0 = as before): a man whose troop has already left its map event is removed
    /// without native's campaign bookkeeping, which would crash the game.
    /// <list type="bullet">
    /// <item>Why: a man spawned for a campaign battle carries a PartyGroupAgentOrigin. Its Troop is looked up in the event's
    /// side (PartyGroupTroopSupplier.GetTroop: MapEventSide's allocated and ready troops) and is null once the descriptor has left
    /// it: the event finalized, or the party or its troops taken out of it. Native's Agent.OnRemove calls
    /// Origin.OnAgentRemoved(health), which reads Troop.IsHero with no null check: NullReferenceException, uncaught, and the game
    /// ended (O5 run 20261116_060815, 06:07:41: the player's defeat at its results panel, Romund's Party joined the fight late
    /// and fought on, the encounter menu exited and finalized the event; a Forest Bandit killed 265 ms later, before the 0.5 s
    /// battle update unbound the men). Every removal of such a man reaches it, a fade as well as a fall.</item>
    /// <item>How: a prefix on PartyGroupAgentOrigin.OnAgentRemoved. With the troop gone the native method is skipped (it only
    /// hands a hero's health back to the campaign, and there is no troop to hand it to). OpenWorldBattles' fall report skips
    /// the event's records for such a man too and gives him a plain origin, as its stand-down does.</item>
    /// <item>The patch is always made; the switch is read at each removal, so a set: word works inside a run. An ordinary
    /// man costs one more look-up of his troop than native's method makes anyway.</item>
    /// </list>
    /// </summary>
    public static class StaleOriginGuard
    {
        /// <summary>Removals whose native OnAgentRemoved was skipped; falls not reported to a map event their troop had left.</summary>
        public static int Skipped, Unreported;

        /// <summary>GameplayHost.ApplyPatches.</summary>
        public static void Apply(Harmony h)
        {
            if (h == null) return;
            var m = AccessTools.Method(typeof(PartyGroupAgentOrigin), nameof(PartyGroupAgentOrigin.OnAgentRemoved));
            if (m == null) { Log.Info("stale origin guard: PartyGroupAgentOrigin.OnAgentRemoved not found; not patched"); return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(StaleOriginGuard), nameof(RemovedPrefix)) { priority = Priority.First });
            Log.Info("stale origin guard: a man removed after his troop left its map event skips native's OnAgentRemoved (battle_stale_origin_guard, read at each removal)");
        }

        /// <summary>The origin is a campaign battle's and its troop has left the map event (or the look-up itself fails).</summary>
        public static bool Stale(IAgentOriginBase origin)
        {
            if (!(origin is PartyGroupAgentOrigin pg)) return false;
            try { return pg.Troop == null; }
            catch (Exception) { return true; }
        }

        private static bool RemovedPrefix(PartyGroupAgentOrigin __instance)
        {
            if (!BattleSettings.BattleStaleOriginGuard || !Stale(__instance)) return true;
            Skipped++;
            if (Skipped <= 5) Log.Info($"stale origin guard: a man removed after his troop left its map event -- native's OnAgentRemoved skipped (#{Skipped})");
            return false;
        }

        public static string Report() => $"stale origin guard (battle_stale_origin_guard={(BattleSettings.BattleStaleOriginGuard ? 1 : 0)}): {Skipped} removals skipped native's OnAgentRemoved, {Unreported} falls not reported to a finished event";
    }
}
