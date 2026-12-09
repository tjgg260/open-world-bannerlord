using System;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Knowledge;
using HarmonyLib;
using TaleWorlds.CampaignSystem;

namespace CalradiaWorldEngine.Gameplay.Compat.Diplomacy
{
    /// <summary>
    /// Compat workstream 8: Diplomacy (Bannerlord.Diplomacy 1.5.7) in the world (tools/design/COMPAT_DIPLOMACY.md; compat_diplomacy).
    /// Nothing runs unless Diplomacy is loaded. Two Harmony patches, by type name (we take no reference on its DLL):
    /// <list type="bullet">
    /// <item><b>D2, compat_diplomacy_envoys:</b> a prefix on its MessengerManager.SendMessenger(Hero). Its cost was charged by
    /// SendMessengerWithCost before that call; our envoy rides instead of its invisible messenger (Knowledge/Couriers.Envoy). If
    /// no envoy can go, its own messenger runs as before.</item>
    /// <item><b>D1, crier_treaties:</b> a postfix on its FormNonAggressionPactAction.ApplyInternal: the pact is cried in both
    /// realms' towns (alliances, calls to arms and trade pacts are native events, cried by Alive.ProclamationsBehavior).</item>
    /// </list>
    /// A member not found turns that piece off with one log line; the rest runs.
    /// </summary>
    internal static class DiplomacyCompat
    {
        private const string Messengers = "Diplomacy.Messengers.MessengerManager";
        private const string Pact = "Diplomacy.DiplomaticAction.NonAggressionPact.FormNonAggressionPactAction";

        private static bool _applied;
        public static bool EnvoysOn { get; private set; }
        public static bool PactsOn { get; private set; }
        public static int Envoys { get; private set; }
        public static int Fallbacks { get; private set; }
        public static int Pacts { get; private set; }

        /// <summary>Diplomacy is loaded (its messenger manager's type is known).</summary>
        public static bool Loaded => AccessTools.TypeByName(Messengers) != null;

        public static void Apply(Harmony h)
        {
            if (_applied || h == null || !BattleSettings.CompatDiplomacy) return;
            _applied = true;
            if (BattleSettings.CompatDiplomacyEnvoys)
            {
                MethodInfo send = AccessTools.TypeByName(Messengers) is Type mm ? AccessTools.Method(mm, "SendMessenger", new[] { typeof(Hero) }) : null;
                if (send != null)
                {
                    h.Patch(send, prefix: new HarmonyMethod(typeof(DiplomacyCompat), nameof(SendPrefix)));
                    EnvoysOn = true;
                }
                else Log.Info("compat diplomacy: MessengerManager.SendMessenger(Hero) not found: its own messenger stays");
            }
            if (BattleSettings.CrierTreaties)
            {
                MethodInfo apply = AccessTools.TypeByName(Pact) is Type pa
                    ? AccessTools.DeclaredMethod(pa, "ApplyInternal", new[] { typeof(Kingdom), typeof(Kingdom), typeof(float?) }) : null;
                if (apply != null)
                {
                    h.Patch(apply, postfix: new HarmonyMethod(typeof(DiplomacyCompat), nameof(PactPostfix)));
                    PactsOn = true;
                }
                else Log.Info("compat diplomacy: FormNonAggressionPactAction.ApplyInternal not found: pacts are not cried");
            }
            Log.Info($"compat diplomacy: on (envoys {EnvoysOn}, pacts cried {PactsOn})");
        }

        /// <summary>Its send: our envoy rides instead. True lets its own messenger run (no envoy could go, or an error).</summary>
        private static bool SendPrefix(Hero targetHero)
        {
            try
            {
                Couriers.Errand e = Couriers.SendEnvoy(targetHero, out string why);
                if (e != null) { Envoys++; return false; }
                Fallbacks++;
                Log.Info($"compat diplomacy: no envoy to {targetHero?.Name} ({why}); Diplomacy's own messenger goes");
            }
            catch (Exception ex)
            {
                Fallbacks++;
                Log.Info($"compat diplomacy: envoy failed ({ex.GetType().Name}: {ex.Message}); Diplomacy's own messenger goes");
            }
            return true;
        }

        private static void PactPostfix(Kingdom proposingKingdom, Kingdom otherKingdom)
        {
            try
            {
                Pacts++;
                Alive.ProclamationsBehavior.Treaty(DiplomacyRules.Treaty.NonAggression, proposingKingdom, otherKingdom, null);
            }
            catch (Exception ex) { Log.Info($"compat diplomacy: pact cry failed: {ex.GetType().Name}: {ex.Message}"); }
        }
    }
}
