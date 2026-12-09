using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_model_reattach (mod-compat workstream 1, 12-06): our rule lines (weather, fatigue, fog, tracks, own_economy and
    /// the rest) are postfixes on native's Default* model methods. On 1.5.7 another mod's model sits on top of native's in a
    /// stack (AddModel gives each new model the previous one as BaseModel) and the game asks the top one. When some model in
    /// the stack neither calls down nor calls native's method, native never runs and our line is lost without a sound.
    /// <para>At session launch (all mods' models added, all our patches made) this walks, for each of our postfixes on a Default*
    /// method, the live stack from the top (<see cref="ModelReattachRules"/>) and puts the same postfix on the override where
    /// the call ends. No other mod's model, or only ones that call down: nothing is done (the game without mods is unchanged).
    /// Their DLLs are only read (Harmony's IL reader), never changed. The static scan of the 12-06 installed set found one such
    /// case: AdonnaysTroopChanger's volunteer model over own_economy's inn line (tools/design/MOD_AUDIT.md §9).</para>
    /// </summary>
    public static class ModelReattach
    {
        /// <summary>Tests: postfixes put on another mod's override this session ("ours -> their class.method").</summary>
        public static readonly List<string> Attached = new List<string>();
        private static CampaignGameStarter _starter;
        private static readonly HashSet<string> _done = new HashSet<string>();

        /// <summary>SubModule.OnGameStart: the campaign's starter, whose Models are complete by session launch.</summary>
        public static void OnGameStart(CampaignGameStarter starter)
        {
            _starter = starter;
            Attached.Clear();
        }

        /// <summary>Session launch: walk and re-attach. Once per game start; never throws.</summary>
        public static void Apply(Harmony h)
        {
            if (!BattleSettings.CompatModelReattach || _starter == null) return;
            List<GameModel> models;
            try { models = _starter.Models.ToList(); }
            catch (Exception e) { Log.Info($"model reattach: models unreadable: {e.GetType().Name}"); return; }
            foreach (MethodBase target in Harmony.GetAllPatchedMethods().ToList())
            {
                if (!(target is MethodInfo native) || !IsGame(native.DeclaringType) || native.DeclaringType.IsAbstract) continue;
                Type root = Root(native.DeclaringType);
                if (root == null) continue;
                HarmonyLib.Patches info = Harmony.GetPatchInfo(native);
                var ours = info?.Postfixes.Where(p => p.owner == h.Id).ToList();
                if (ours == null || ours.Count == 0) continue;
                try { Walk(h, models, root, native, ours); }
                catch (Exception e) { Log.Info($"model reattach: {native.DeclaringType.Name}.{native.Name}: {e.GetType().Name}: {e.Message}"); }
            }
            Log.Info($"model reattach: {Attached.Count} postfix(es) put on other mods' models" + (Attached.Count > 0 ? ": " + string.Join("; ", Attached) : ""));
        }

        private static void Walk(Harmony h, List<GameModel> models, Type root, MethodInfo native, List<Patch> ours)
        {
            object top = models.LastOrDefault(m => root.IsInstanceOfType(m));
            if (top == null) return;
            PropertyInfo baseModel = root.BaseType?.GetProperty("BaseModel");
            Type[] args = native.GetParameters().Select(p => p.ParameterType).ToArray();
            var stack = new List<(object model, MethodInfo method)>();
            var kinds = new List<ModelReattachRules.Kind>();
            var seen = new HashSet<object>();
            for (object m = top; m != null && seen.Add(m) && kinds.Count < 64; m = baseModel?.GetValue(m))
            {
                MethodInfo mi = m.GetType().GetMethod(native.Name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, args, null);
                ModelReattachRules.Kind k = Kind(m.GetType(), mi, native.Name);
                stack.Add((m, mi)); kinds.Add(k);
                if (k != ModelReattachRules.Kind.Stack) break;
            }
            int cut = ModelReattachRules.CutAt(kinds);
            if (cut < 0) return;
            MethodInfo theirs = stack[cut].method;
            foreach (Patch p in ours)
            {
                string key = theirs.DeclaringType.FullName + "." + theirs.Name + " <- " + p.PatchMethod.DeclaringType.Name + "." + p.PatchMethod.Name;
                if (!_done.Add(key)) continue;   // a patch stays for the process; a second game start must not stack it again
                string what = $"{p.PatchMethod.DeclaringType.Name}.{p.PatchMethod.Name} -> {theirs.DeclaringType.Name}.{theirs.Name}";
                try
                {
                    h.Patch(theirs, postfix: new HarmonyMethod(p.PatchMethod) { priority = p.priority });
                    Attached.Add(what);
                    GameplayHost.Patched.Add(what + " (postfix, compat_model_reattach)");
                }
                catch (Exception e)
                {
                    GameplayHost.PatchFailures.Add(what + " (compat_model_reattach)");
                    Log.Info($"model reattach: FAILED {what}: {e.GetType().Name}: {e.Message}");
                }
            }
        }

        private static ModelReattachRules.Kind Kind(Type modelType, MethodInfo mi, string name)
        {
            if (mi == null) return ModelReattachRules.Kind.Inherit;
            bool declaredByGame = IsGame(mi.DeclaringType);
            if (declaredByGame) return IsGame(modelType) ? ModelReattachRules.Kind.Native : ModelReattachRules.Kind.Inherit;
            bool callsVirtual = false, callsBase = false;
            foreach (KeyValuePair<OpCode, object> ins in PatchProcessor.ReadMethodBody(mi))
            {
                if (!(ins.Value is MethodInfo called) || called.Name != name || !IsGame(called.DeclaringType)) continue;
                if (ins.Key == OpCodes.Callvirt) callsVirtual = true;
                else if (ins.Key == OpCodes.Call) callsBase = true;
            }
            return ModelReattachRules.Classify(true, false, callsVirtual, callsBase);
        }

        /// <summary>The abstract rule type (the one directly under MBGameModel&lt;T&gt;).</summary>
        private static Type Root(Type t)
        {
            for (Type x = t; x != null && x.BaseType != null; x = x.BaseType)
                if (x.BaseType.IsGenericType && x.BaseType.GetGenericTypeDefinition() == typeof(MBGameModel<>)) return x;
            return null;
        }

        private static bool IsGame(Type t)
        {
            string a = t?.Assembly.GetName().Name ?? "";
            return a.StartsWith("TaleWorlds.") || a.StartsWith("SandBox") || a.StartsWith("StoryMode") || a.StartsWith("NavalDLC");
        }
    }

    /// <summary>compat_model_reattach: runs <see cref="ModelReattach.Apply"/> once the session is launched.</summary>
    public class ModelReattachBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents() => CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, _ => ModelReattach.Apply(GameplayHost.Harmony));
        public override void SyncData(IDataStore dataStore) { }
    }
}
