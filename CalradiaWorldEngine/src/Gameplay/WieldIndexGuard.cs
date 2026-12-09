using System;
using System.Collections.Concurrent;
using System.Linq;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay
{
    /// <summary>
    /// A man whose wielded slot reads past the five weapon slots (battle_settings wield_index_guard). Native's
    /// Agent.CheckToDropFlaggedItem runs on every hit (Mission.OnAgentHit, after every behaviour) and indexes Equipment[] by the
    /// wielded slot: such a man threw IndexOutOfRangeException there, then in Mission.OnTick, and the game went down (run
    /// 20261106_144043); run 20261106_182954 threw there again and in SandboxAgentStatCalculateModel.UpdateHumanStats from our
    /// combat refresh for seconds after. Here his check is skipped (he drops nothing), and his state is logged once -- the
    /// first ten -- to find who leaves a man so. An ordinary man costs the two native reads the method makes anyway.
    /// </summary>
    public static class WieldIndexGuard
    {
        private static readonly ConcurrentDictionary<int, bool> Logged = new ConcurrentDictionary<int, bool>();
        public static int Skipped { get; private set; }

        /// <summary>GameplayHost.ApplyPatches.</summary>
        public static void Apply(Harmony h)
        {
            if (!BattleSettings.WieldIndexGuard || h == null) return;
            var m = AccessTools.Method(typeof(Agent), nameof(Agent.CheckToDropFlaggedItem));
            if (m == null) { Log.Info("wield index guard: Agent.CheckToDropFlaggedItem not found; not patched"); return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(WieldIndexGuard), nameof(DropPrefix)) { priority = Priority.First });
            // Native's own formations reach such a man too: Formation.SetMovementOrder -> set_Defensiveness -> UpdateAgentProperties threw
            // in UpdateHumanStats from PartyOrders' tick, and the system guard turned the party orders off (run 20261106_194410).
            var u = AccessTools.Method(typeof(Agent), nameof(Agent.UpdateAgentProperties));
            if (u != null) h.Patch(u, prefix: new HarmonyMethod(typeof(WieldIndexGuard), nameof(UpdatePrefix)) { priority = Priority.First });
            Log.Info("wield index guard: Agent.CheckToDropFlaggedItem skips a man whose wielded slot is out of range; UpdateAgentProperties skips a man dead to native");
        }

        public static int UpdatesSkipped { get; private set; }

        private static bool UpdatePrefix(Agent __instance)
        {
            bool gone = Gone(__instance), ok = true;
            // (Run 20261106_204042: a man with health left but a wielded slot past the five threw here from native's formation order,
            // and PartyOrders went off for the session.)
            if (!gone) { try { ok = WieldOk(__instance); } catch (Exception) { ok = true; } }
            if (!gone && ok) return true;
            UpdatesSkipped++;
            if (UpdatesSkipped <= 5) Log.Info($"wield index guard: UpdateAgentProperties skipped for a man {(gone ? "active at no health" : "with a wielded slot out of range or empty")} -- {Describe(__instance)}");
            return false;
        }

        /// <summary>Whether both hands' wielded slots are None or one of the five weapon slots.</summary>
        public static bool WieldOk(Agent a)
        {
            // (As native: a man who can't wield -- a horse -- is never read; his wielded slots throw NullReferenceException, and the
            // crash probe filed that as a crash, run 20261106_190759.)
            if (a == null || !a.IsHuman || (a.GetAgentFlags() & AgentFlag.CanWieldWeapon) == AgentFlag.None) return true;
            int main = (int)a.GetPrimaryWieldedItemIndex(), off = (int)a.GetOffhandWieldedItemIndex();
            return Slot(a, main) && Slot(a, off);
        }

        /// <summary>None, or one of the five weapon slots with something in it (a held empty slot threw NullReferenceException in
        /// CheckToDropFlaggedItem and UpdateHumanStats: run 20261106_194410's #207, wielded 0/0 with every slot empty).</summary>
        private static bool Slot(Agent a, int i)
        {
            if (i == -1) return true;
            if (i < 0 || i >= (int)EquipmentIndex.NumAllWeaponSlots) return false;
            return !a.Equipment[(EquipmentIndex)i].IsEmpty;
        }

        /// <summary>A man at no health our side still holds as active: his native side is dead or freed (run 20261106_194410: looters
        /// with no team at health 0, wielded slots read as a pointer's two halves or as a held empty slot; every cheat blow on them threw).
        /// Nothing is read or written through him.</summary>
        public static bool Gone(Agent a)
        {
            try { return a != null && a.IsActive() && a.Health <= 0f; }
            catch (Exception) { return true; }
        }
        public static int GoneSkipped { get; private set; }

        private static bool DropPrefix(Agent __instance)
        {
            if (Gone(__instance)) { GoneSkipped++; return false; }   // (a dying man's own killing blow too: death drops his items anyway)
            try
            {
                if (WieldOk(__instance)) return true;
            }
            catch (Exception) { return true; }   // (unreadable: native's own check decides, as without the guard)
            Skipped++;
            Report(__instance, "a hit's CheckToDropFlaggedItem skipped");
            return false;
        }

        /// <summary>Logs who he is and how he stands, once per agent (the first ten).</summary>
        public static void Report(Agent a, string what)
        {
            if (a == null || Logged.Count >= 10 || !Logged.TryAdd(a.Index, true)) return;
            Log.Info($"wield index guard: {what} -- {Describe(a)}");
        }

        public static string Describe(Agent a)
        {
            string Try(Func<string> f) { try { return f(); } catch (Exception e) { return "(" + e.GetType().Name + ")"; } }
            return $"#{a.Index} {Try(() => a.Character?.StringId ?? "no character")}, state {Try(() => a.State.ToString())}, active {Try(() => a.IsActive().ToString())}, " +
                   $"fading {Try(() => a.IsFadingOut().ToString())}, human {Try(() => a.IsHuman.ToString())}, wielded {Try(() => ((int)a.GetPrimaryWieldedItemIndex()).ToString())}/" +
                   $"{Try(() => ((int)a.GetOffhandWieldedItemIndex()).ToString())}, slots [{Try(() => string.Join(",", Enumerable.Range(0, 5).Select(i => a.Equipment[(EquipmentIndex)i].Item?.StringId ?? "-")))}], " +
                   $"team {Try(() => a.Team?.Side.ToString() ?? "none")}, controller {Try(() => a.Controller.ToString())}, mount {Try(() => a.HasMount.ToString())}, " +
                   $"health {Try(() => a.Health.ToString("F0"))}, origin {Try(() => a.Origin?.GetType().Name ?? "none")} {Try(() => (a.Origin as TaleWorlds.CampaignSystem.AgentOrigins.PartyAgentOrigin)?.Party?.Name?.ToString() ?? "")}, " +
                   $"action {Try(() => a.GetCurrentAction(0).GetName() ?? "none")}/{Try(() => a.GetCurrentAction(1).GetName() ?? "none")}";
        }
    }
}
