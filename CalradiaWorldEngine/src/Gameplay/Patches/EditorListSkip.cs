using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Patches
{
    /// <summary>
    /// editor_list_skip (BattleSettings.EditorListSkip, default 0): in a game, a scene's script components no longer join their
    /// ManagedScriptHolder's editor tick list.
    /// <list type="bullet">
    /// <item>Readers of that list (ManagedScriptHolder._toTickForEditor, TaleWorlds.Engine 1.5.6 decompiled; the name occurs in no
    /// other assembly): SetScriptComponentHolder adds every script (AddToRec), RemoveScriptComponentFromAllTickLists takes it out
    /// again (RemoveFromRec: linear IndexOf over _addTo, then over the list itself), and TickComponentsEditor -- the only place
    /// its scripts run (OnEditorTick) and the only flush of _addTo (TickRec) -- is called by the engine for the editor. In a
    /// game nothing flushes it: R1_slt's world holder held 0 scripts and 20,547 waiting adds, and its 5,758 removals outside the
    /// scratch drops took 574 ms -- each a scan of ~20k entries.</item>
    /// <item>How: a prefix on SetScriptComponentHolder doing its body without the editor add (the owner set, then the tick
    /// requirement, in the same order); at install the adds already waiting in the mission's holders are cleared. Removals then
    /// find nothing in the editor list, as they would for a script it never held. Off in the editor (MBEditor.EditModeEnabled
    /// at install).</item>
    /// </list>
    /// </summary>
    internal static class EditorListSkip
    {
        private static bool _patched;
        public static long Skipped;
        public static int ClearedAtInstall;
        private static Action<ScriptComponentBehavior, ManagedScriptHolder> _setOwner;
        private static FieldInfo _editorRec, _addTo, _removeFrom, _comps;
        private static PropertyInfo _holderProp;

        public static bool Patched => _patched;
        public static string Status { get; private set; } = "off";

        public static void Patch()
        {
            if (_patched || GameplayHost.Harmony == null) return;
            try
            {
                if (EditMode()) { Status = "edit mode enabled: off"; return; }
                Reflect();
                var m = AccessTools.Method(typeof(ManagedScriptHolder), "SetScriptComponentHolder");
                var own = AccessTools.Method(typeof(ScriptComponentBehavior), "SetOwnerManagedScriptHolder");
                if (m == null || own == null || _editorRec == null || _addTo == null) { Status = "ManagedScriptHolder members not found: off"; return; }
                _setOwner = (Action<ScriptComponentBehavior, ManagedScriptHolder>)Delegate.CreateDelegate(typeof(Action<ScriptComponentBehavior, ManagedScriptHolder>), own);
                GameplayHost.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(EditorListSkip), nameof(Prefix)));
                GameplayHost.Patched.Add("ManagedScriptHolder.SetScriptComponentHolder (prefix, editor_list_skip)");
                _patched = true;
                foreach (ManagedScriptHolder h in MissionHolders())
                {
                    lock (h.AddRemoveLockObject)
                    {
                        object rec = _editorRec.GetValue(h);
                        if (_addTo.GetValue(rec) is IList a) { ClearedAtInstall += a.Count; a.Clear(); }
                        if (_removeFrom.GetValue(rec) is IList x) x.Clear();
                    }
                }
                Status = $"on: no editor tick list in a game ({ClearedAtInstall} waiting adds cleared at install)";
            }
            catch (Exception e)
            {
                Status = "failed: " + e.Message;
                GameplayHost.PatchFailures.Add("ManagedScriptHolder.SetScriptComponentHolder (editor_list_skip): " + e.Message);
            }
        }

        /// <summary>MBEditor.EditModeEnabled, read through its native API; with no engine behind it (the offline harmonycheck: the
        /// API object is null and the read throws) there is no editor.</summary>
        private static bool EditMode()
        {
            try { return MBEditor.EditModeEnabled; }
            catch (Exception) { return false; }
        }

        private static void Reflect()
        {
            if (_editorRec != null) return;
            var bf = BindingFlags.Instance | BindingFlags.NonPublic;
            _editorRec = typeof(ManagedScriptHolder).GetField("_toTickForEditor", bf);
            Type rec = typeof(ManagedScriptHolder).GetNestedType("BehaviorTickRecord", BindingFlags.NonPublic);
            _addTo = rec?.GetField("_addTo", bf);
            _removeFrom = rec?.GetField("_removeFrom", bf);
            _comps = rec?.GetField("_scriptComponents", bf);
            _holderProp = typeof(ScriptComponentBehavior).GetProperty("ManagedScriptHolder", bf);
        }

        /// <summary>The distinct holders of the mission's objects (the world scene's, mostly).</summary>
        private static IEnumerable<ManagedScriptHolder> MissionHolders()
        {
            var seen = new HashSet<ManagedScriptHolder>();
            var objs = Mission.Current?.MissionObjects;
            if (objs == null || _holderProp == null) yield break;
            foreach (MissionObject mo in objs)
                if (_holderProp.GetValue(mo) is ManagedScriptHolder h && seen.Add(h)) yield return h;
        }

        private static bool Prefix(ManagedScriptHolder __instance, ScriptComponentBehavior sc)
        {
            _setOwner(sc, __instance);
            sc.SetScriptComponentToTick(sc.GetTickRequirement());
            Skipped++;
            return false;
        }

        /// <summary>The world holder's editor list (scripts / waiting adds), both arms: the pairs' row.</summary>
        public static string WorldEditorList()
        {
            try
            {
                Reflect();
                var objs = Mission.Current?.MissionObjects;
                if (objs == null || objs.Count == 0 || _holderProp == null || _editorRec == null) return "-";
                if (!(_holderProp.GetValue(objs[0]) is ManagedScriptHolder h)) return "-";
                object rec = _editorRec.GetValue(h);
                int Len(FieldInfo f) => f?.GetValue(rec) is IList l ? l.Count : -1;
                return $"{Len(_comps)}/{Len(_addTo)}";
            }
            catch (Exception) { return "?"; }
        }
    }
}
