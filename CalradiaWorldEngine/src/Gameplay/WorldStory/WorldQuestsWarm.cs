using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using CalradiaWorldEngine.Gameplay.WorldStory.Sim;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>
    /// R-126 world_quests_warm (0; owner R-126 lane): the first world-quest offer's cold code compiled before the hour that needs it.
    /// vc13 R1's 109 ms frame (20261130_230642) was the session's first offer (70 ms between NearNow's end and "a job arises"; the
    /// later offers had no long frame): the offer's code (ArisingDirector, ArisingTemplates' casting, QuestParts, the issue and quest
    /// classes, the rumour and the map pins) compiled on that frame. This view compiles every non-generic method of those types
    /// (and their nested lambda classes) with RuntimeHelpers.PrepareMethod, a little a frame inside a budget (Sim/QuestWarmRules):
    /// the load hold's budget while the loading screen is up, world_quests_warm_ms after. Then it runs QuestParts.Compose once for each
    /// cause kind (pure: no campaign state is touched). Nothing else is called. Until it is done the hour's offer waits.
    /// In the world's views whenever world_quests is on (GameplayHost); with world_quests_warm=0 it checks the key about once a second
    /// and does nothing else, so a set: word turns it on after the load.
    /// </summary>
    internal sealed class WorldQuestsWarm : MissionView
    {
        /// <summary>The warm-up has started (the hour's offer waits from here until <see cref="Done"/>).</summary>
        public static bool Started, Done;
        public static int Types, Methods, Failed, Frames, Composed, Listeners;
        public static double Ms, WorstFrameMs;

        private static readonly Stopwatch Clock = new Stopwatch();
        private static readonly Func<double> Elapsed = () => Clock.Elapsed.TotalMilliseconds;
        private static readonly Func<bool> RunOne = PrepareNext;

        private static List<Type> _types;
        private static int _typeAt;
        private static MethodBase[] _methods;
        private static int _methodAt;
        private static List<MethodBase> _extra;
        private static int _extraAt;
        private static string _firstFail;
        private int _wait;

        public override void AfterStart()
        {
            base.AfterStart();
            Started = Done = false;   // (statics outlive a load: each world mission starts afresh; a method compiled before costs nothing)
            Types = Methods = Failed = Frames = Composed = Listeners = 0;
            Ms = WorstFrameMs = 0;
            _types = null; _typeAt = 0; _methods = null; _methodAt = 0; _extra = null; _extraAt = 0; _firstFail = null;
            _wait = 0;
        }

        public override void OnMissionTick(float dt)
        {
            if (Done) return;
            if (!Started)
            {
                if (_wait-- > 0) return;
                _wait = 60;   // (about a second: the key is looked up no oftener)
                if (!BattleSettings.WorldQuestsWarm) return;
                Started = true;
                Log.Info("world quests warm: compiling the first offer's code, a little a frame");
            }
            bool held = true;
            try { held = TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive; } catch { }
            double budget = QuestWarmRules.Budget(held, BattleSettings.LoadHoldBudgetMs, BattleSettings.WorldQuestsWarmMs);
            Clock.Restart();
            try
            {
                QuestWarmRules.Step(budget, Elapsed, RunOne, out bool finished);
                if (finished) Finish();
            }
            catch (Exception e)
            {
                _firstFail = _firstFail ?? $"the warm-up: {e.GetType().Name}: {e.Message}";
                Finish();   // (never leaves the offer waiting)
            }
            double ms = Clock.Elapsed.TotalMilliseconds;
            Frames++;
            Ms += ms;
            if (ms > WorstFrameMs) WorstFrameMs = ms;
            if (Done)
                Log.Info($"world quests warm: {Methods} methods of {Types} types compiled, {Composed} cause kinds composed ({Listeners} new-issue listeners among the methods), over {Frames} frames " +
                         $"({Ms:F0} ms in all, the worst frame {WorstFrameMs:F1} ms; {Failed} failed" + (_firstFail != null ? $"; the first: {_firstFail}" : "") + ")");
        }

        /// <summary>One item: the type list (the first), then one method compiled each; false when none is left.</summary>
        private static bool PrepareNext()
        {
            if (_types == null) { _types = Targets(); return true; }
            while (_methods == null || _methodAt >= _methods.Length)
            {
                if (_typeAt >= _types.Count)
                {
                    // then the new issue's listeners (any assembly): on a loaded save none has run this session
                    if (_extra == null) { _extra = ListenerMethods(); Listeners = _extra.Count; return true; }
                    if (_extraAt >= _extra.Count) return false;
                    Compile(_extra[_extraAt++]);
                    return true;
                }
                Type t = _types[_typeAt++];
                Types++;
                _methods = MethodsOf(t);
                _methodAt = 0;
            }
            Compile(_methods[_methodAt++]);
            return true;
        }

        private static void Compile(MethodBase m)
        {
            try
            {
                Type dt = m.DeclaringType;
                if (dt != null && dt.IsGenericType)
                {
                    Type[] args = dt.GetGenericArguments();
                    var handles = new RuntimeTypeHandle[args.Length];
                    for (int i = 0; i < args.Length; i++) handles[i] = args[i].TypeHandle;
                    RuntimeHelpers.PrepareMethod(m.MethodHandle, handles);
                }
                else RuntimeHelpers.PrepareMethod(m.MethodHandle);
                Methods++;
            }
            catch (Exception e)
            {
                Failed++;
                if (_firstFail == null) _firstFail = $"{m.DeclaringType?.Name}.{m.Name}: {e.GetType().Name}";
            }
        }

        /// <summary>What IssueManager.CreateNewIssue fans out to (decompiled 1.5.6: it has no lazy statics or caches of its own; the
        /// issue's constructor makes a roster and a list and adds one listener): Hero.OnIssueCreatedForHero, each event receiver's
        /// OnNewIssueCreated (CampaignEventDispatcher._eventReceivers) and every listener on CampaignEvents.OnNewIssueCreatedEvent
        /// (MbEvent's _nonSerializedListenerList, EventHandlerRec.Action, .Next). Read by reflection once; nothing is invoked.</summary>
        private static List<MethodBase> ListenerMethods()
        {
            var list = new List<MethodBase>();
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            try
            {
                MethodBase own = typeof(TaleWorlds.CampaignSystem.Hero).GetMethod("OnIssueCreatedForHero", any);
                if (own != null) list.Add(own);
                object dispatcher = TaleWorlds.CampaignSystem.CampaignEventDispatcher.Instance;
                if (dispatcher != null && dispatcher.GetType().GetField("_eventReceivers", any)?.GetValue(dispatcher) is Array receivers)
                {
                    Type[] sig = { typeof(TaleWorlds.CampaignSystem.Issues.IssueBase) };
                    foreach (object r in receivers)
                    {
                        MethodBase m = r?.GetType().GetMethod("OnNewIssueCreated", any, null, sig, null);
                        if (m != null && Compilable(m)) list.Add(m);
                    }
                }
                object ev = TaleWorlds.CampaignSystem.CampaignEvents.OnNewIssueCreatedEvent;
                object rec = ev?.GetType().GetField("_nonSerializedListenerList", any)?.GetValue(ev);
                for (int guard = 0; rec != null && guard < 4096; guard++)
                {
                    Type rt = rec.GetType();
                    if (rt.GetProperty("Action", any)?.GetValue(rec) is Delegate d && d.Method != null && Compilable(d.Method)
                        && !(d.Method.DeclaringType?.ContainsGenericParameters ?? false))
                        list.Add(d.Method);
                    rec = rt.GetField("Next", any)?.GetValue(rec);
                }
            }
            catch (Exception e)
            {
                _firstFail = _firstFail ?? $"listeners: {e.GetType().Name}: {e.Message}";
            }
            return list;
        }

        /// <summary>Compose once for each cause kind, every fact known, so its tables and the salt's code run once (pure).</summary>
        private static void Finish()
        {
            try
            {
                string[] all = { QuestParts.FGoods, QuestParts.FBand, QuestParts.FCamp, QuestParts.FNext, QuestParts.FRaider, QuestParts.FVillage,
                                 QuestParts.FTown, QuestParts.FHost, QuestParts.FSpot, QuestParts.FRealm, QuestParts.FOther, QuestParts.FStory, QuestParts.FLedger };
                foreach (string kind in QuestParts.CauseKinds)
                {
                    QuestParts.Compose(new QuestCause(kind, "warm", all), "warm");
                    Composed++;
                }
            }
            catch (Exception e)
            {
                _firstFail = _firstFail ?? $"compose: {e.GetType().Name}: {e.Message}";
            }
            Done = true;
            _types = null; _methods = null; _extra = null;
        }

        private static MethodBase[] MethodsOf(Type t)
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var list = new List<MethodBase>();
            try
            {
                foreach (MethodInfo m in t.GetMethods(all)) if (Compilable(m)) list.Add(m);
                foreach (ConstructorInfo c in t.GetConstructors(all)) if (Compilable(c)) list.Add(c);
            }
            catch (Exception) { }
            return list.ToArray();
        }

        private static bool Compilable(MethodBase m)
        {
            if (m.IsAbstract || m.ContainsGenericParameters) return false;
            if ((m.MethodImplementationFlags & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0) return false;
            return (m.Attributes & MethodAttributes.PinvokeImpl) == 0;
        }

        /// <summary>The offer's types: our world story (WorldStory, WorldStory.Sim), the job issue base, the knowledge (rumours) and
        /// the map pins; native's issue manager and issue base. Each with its nested types (the compiler's lambda classes).</summary>
        private static List<Type> Targets()
        {
            var list = new List<Type>();
            Assembly own = typeof(WorldQuestsWarm).Assembly;
            Type[] types;
            try { types = own.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types; }
            foreach (Type t in types)
            {
                if (t == null || t.IsNested || t.ContainsGenericParameters || t == typeof(WorldQuestsWarm)) continue;
                string ns = t.Namespace ?? "";
                if (ns == "CalradiaWorldEngine.Gameplay.WorldStory" || ns == "CalradiaWorldEngine.Gameplay.WorldStory.Sim") AddWithNested(list, t);
            }
            AddWithNested(list, typeof(Alive.JobIssueBase));
            AddWithNested(list, typeof(Knowledge.KnowledgeBehavior));
            AddWithNested(list, typeof(WorldMap.TravelFamiliarityBehavior));
            AddWithNested(list, typeof(TaleWorlds.CampaignSystem.Issues.IssueManager));
            AddWithNested(list, typeof(TaleWorlds.CampaignSystem.Issues.IssueBase));
            return list;
        }

        private static void AddWithNested(List<Type> list, Type t)
        {
            if (t == null || t.ContainsGenericParameters) return;
            list.Add(t);
            Type[] nested;
            try { nested = t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic); }
            catch (Exception) { return; }
            foreach (Type n in nested) AddWithNested(list, n);
        }
    }
}
