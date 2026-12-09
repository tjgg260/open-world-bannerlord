using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Logic;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// R-163 brief B5 (switch mod_scenes_in_place; tools/design/MOD_SCENES_IN_PLACE.md, rules ModSceneRules + xUnit). A mod's duel,
    /// tournament, prisoner scene or alley fight happens where the player is. Every CampaignMission.Open* a mod calls already lands
    /// on the in-place version (QuestScenes, ArenaPatches, GameplayPatches, SiegePatches patch the opener itself, so whoever calls
    /// it); the tournament classes run in the ring or pocket. What no patch covers is a mod opening a MissionState of its own with
    /// MissionState.OpenNew (Molochs Duels, Enhanced Battle Test). This guard names it: the mod's assembly and the scene go to the
    /// log and to <see cref="SeenLog"/> (the gap list the relay's runs read), and the call goes through. It changes no behaviour of
    /// the call; its job is that no mod's second scene opens over the world unseen. Off, nothing is patched.
    /// </summary>
    public static class ModScenes
    {
        public static int Seen;
        public static readonly List<string> SeenLog = new List<string>();

        public static void Apply(Harmony h)
        {
            if (h == null || !BattleSettings.ModScenesInPlace)
            {
                Log.Info("mod scenes: the guard on a mod's own MissionState.OpenNew is off (mod_scenes_in_place=1 turns it on)");
                return;
            }
            try
            {
                MethodInfo open = AccessTools.Method(typeof(MissionState), "OpenNew");
                if (open == null) throw new MissingMethodException("MissionState.OpenNew");
                h.Patch(open, prefix: new HarmonyMethod(typeof(ModScenes), nameof(OpenNewPrefix)) { priority = Priority.Last });
                GameplayHost.Patched.Add("MissionState.OpenNew (mod scenes)");
                Log.Info("mod scenes: a mod's own MissionState.OpenNew over the world is named in the log (mod_scenes_in_place)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"MissionState.OpenNew (mod scenes): {e.Message}");
                Log.Info($"mod scenes: FAILED to patch MissionState.OpenNew: {e.GetType().Name}: {e.Message}");
            }
        }

        private static bool InOpenWorld => OpenWorldCampaignContext.Current != null && Game.Current?.GameStateManager.ActiveState is MissionState;

        /// <summary>The first frame up the stack that is not the game's, Harmony's or a patch stub: whose code called OpenNew.</summary>
        private static string CallerAssembly()
        {
            var frames = new StackTrace(2, false).GetFrames();
            if (frames == null) return "";
            foreach (StackFrame f in frames)
            {
                string a = f.GetMethod()?.DeclaringType?.Assembly.GetName().Name ?? "";
                if (a.Length == 0 || a.StartsWith("DMD", StringComparison.Ordinal) || a.StartsWith("HarmonyDynamic", StringComparison.Ordinal)) continue;
                if (ModSceneRules.CallerKind(a) == "game") continue;
                return a;
            }
            return "";
        }

        private static void OpenNewPrefix(object[] __args)
        {
            try
            {
                if (!InOpenWorld) return;
                string a = CallerAssembly();
                if (ModSceneRules.OpenNewVerdict(true, true, a.Length == 0 ? "game" : ModSceneRules.CallerKind(a), false) != "LetThrough") return;
                Seen++;
                string scene = __args != null && __args.Length > 0 ? __args[0] as string : null;
                string line = $"{a} opens mission '{scene}'";
                if (SeenLog.Count < 50) SeenLog.Add(line);
                Log.Info($"mod scenes: GAP -- {line}: a mod's own scene opens over the world (no in-place version; see MOD_SCENES_IN_PLACE.md)");
            }
            catch (Exception e)
            {
                Log.Info($"mod scenes: guard failed: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
