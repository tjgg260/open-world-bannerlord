using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;

namespace CalradiaWorldEngine.Gameplay.Patches
{
    /// <summary>
    /// campaign_trace_ms (BattleSettings.CampaignTraceMs, default 0; a diagnostic, no behaviour change): a Campaign.Tick that takes this
    /// many ms or more logs its split.
    /// <list type="bullet">
    /// <item><b>Calls:</b> every call Campaign.Tick makes, timed at its call site (a transpiler: a timestamp before the call, the time
    /// after it), and what is left over ("rest"). The JIT folds Campaign.Tick's small callees (CampaignPeriodicEventManager.OnTick,
    /// MobilePartyHourlyTick, TickPeriodicEvents) into its compiled body, so prefixes on them never fire -- R1C_ct2's 55 ms tick had no
    /// part at all. Call sites can't be folded away.</item>
    /// <item><b>Parts:</b> named methods below the tick (map events, the periodic tickers, settlement leaving, our hourly work), patched
    /// before Campaign.Tick so its replacement calls them instead of folding them in.</item>
    /// <item><b>Signals / handlers:</b> the hourly / quarter-hourly / daily events and the top MbEvent listeners: MbEvent.Invoke,
    /// CampaignEvents.OnMapEventEnded and OnSettlementLeft run their listener loop here -- each listener in list order, the next one read
    /// after the call, exceptions passed on -- with a stopwatch round each.</item>
    /// <item><b>Map events:</b> every map event that finishes logs one line whatever its cost (its troops, its ms, its simulate / finish /
    /// listeners split, its number in the session), so one ride shows whether only the first battle end is dear.</item>
    /// <item><b>GC:</b> the collections inside the tick.</item>
    /// </list>
    /// </summary>
    internal static class CampaignTrace
    {
        private static bool _patched, _inTick;
        private static int _mainThread;   // (the tick's thread: parallel tickers may raise events on workers, which stay untimed)
        private static long _t0;
        private static int _g0, _g1, _g2;
        private static readonly Dictionary<string, double> Parts = new Dictionary<string, double>();
        private static readonly Dictionary<string, double> Handlers = new Dictionary<string, double>();
        private static FieldInfo _list, _next;
        private static PropertyInfo _action;
        public static int Logged, Finished;

        public static bool Patched => _patched;

        private const string SimKey = "MapEvent.SimulateBattleSessionForMapEvent", FinKey = "MapEvent.FinishBattle", EndKey = "CampaignEventDispatcher.OnMapEventEnded";

        public static void Patch()
        {
            if (_patched || GameplayHost.Harmony == null) return;
            try
            {
                var h = GameplayHost.Harmony;
                var tick = AccessTools.Method(typeof(Campaign), "Tick", Type.EmptyTypes);
                if (tick == null) { GameplayHost.PatchFailures.Add("Campaign.Tick (campaign_trace_ms): not found"); return; }
                var timed = new List<MethodBase>();
                void Add(Type t, string name) { var m = t == null ? null : AccessTools.Method(t, name); if (m != null) timed.Add(m); }
                Type T(string n) => AccessTools.TypeByName(n);
                Type pem = T("TaleWorlds.CampaignSystem.CampaignPeriodicEventManager");
                // deepest first: a method patched before its caller is compiled is called, not folded in
                Add(pem, "PeriodicHourlyTick"); Add(pem, "PeriodicDailyTick"); Add(pem, "PeriodicQuarterDailyTick"); Add(pem, "SignalPeriodicEvents");
                Add(pem, "OnTick"); Add(pem, "MobilePartyHourlyTick"); Add(pem, "TickPeriodicEvents"); Add(pem, "TickPartialHourlyAi");
                Add(typeof(CampaignEventDispatcher), "Tick");
                Add(T("TaleWorlds.CampaignSystem.CampaignTickCacheDataStore"), "Tick");
                Add(T("TaleWorlds.CampaignSystem.Actions.LeaveSettlementAction"), "ApplyForParty");
                Add(typeof(CampaignEventDispatcher), "OnSettlementLeft");
                Add(T("TaleWorlds.CampaignSystem.PlayerCaptivity"), "Update");
                Add(T("TaleWorlds.CampaignSystem.MapEvents.MapEventManager"), "Tick");
                Add(T("TaleWorlds.CampaignSystem.EncounterManager"), "Tick");
                Add(typeof(Campaign), "HourlyTick"); Add(typeof(Campaign), "QuarterHourlyTick"); Add(typeof(Campaign), "DailyTick");
                // R1C_dct / R1C_ct2 (11-10): the campaign's own battles (inclusive times; nested ones count in both)
                Add(typeof(MapEvent), "SimulateBattleSessionForMapEvent"); Add(typeof(MapEvent), "OnBattleWon");
                Add(typeof(MapEvent), "CalculateAndCommitMapEventResults"); Add(typeof(MapEvent), "CommitXpGains");
                Add(typeof(MapEvent), "FinishBattle"); Add(typeof(MapEvent), "ControlAndUpdateDefeatedPartiesAfterBattle");
                Add(typeof(CampaignEventDispatcher), "OnMapEventEnded"); Add(typeof(MapEventSide), "HandleMapEventEnd");
                // ours, R1C_ct2's hourly tick: WorldStoryBehavior.OnHourly 25.5, FrontierBehavior.Hourly 20.0 -- what inside them
                Add(T("CalradiaWorldEngine.Gameplay.WorldStory.WorldStoryBehavior"), "Drain");
                Add(T("CalradiaWorldEngine.Gameplay.WorldStory.WorldReach"), "Hourly");
                Add(T("CalradiaWorldEngine.Gameplay.WorldStory.WorldReach"), "ArmiesInSight");
                Add(T("CalradiaWorldEngine.Gameplay.WorldStory.Chronicle"), "Write");
                Add(T("CalradiaWorldEngine.Gameplay.Wilderness.FrontierBehavior"), "StartForts");
                Add(T("CalradiaWorldEngine.Gameplay.Wilderness.FrontierBehavior"), "Keep");
                Add(T("CalradiaWorldEngine.Gameplay.Wilderness.WildSites"), "All");
                int failed = 0;
                void Try(Action patch) { try { patch(); } catch (Exception e) { failed++; GameplayHost.PatchFailures.Add("campaign_trace_ms: " + e.Message); } }
                foreach (MethodBase m in timed)
                {
                    try { h.Patch(m, prefix: new HarmonyMethod(typeof(CampaignTrace), nameof(PartPrefix)), postfix: new HarmonyMethod(typeof(CampaignTrace), nameof(PartPostfix))); }
                    catch (Exception e) { failed++; GameplayHost.PatchFailures.Add($"{m.DeclaringType?.Name}.{m.Name} (campaign_trace_ms): {e.Message}"); }
                }
                // each map event's Update: the worst one in the tick, and a line for every one that finishes
                var upd = AccessTools.Method(typeof(MapEvent), "Update");
                if (upd != null)
                    Try(() => h.Patch(upd, prefix: new HarmonyMethod(typeof(CampaignTrace), nameof(UpdatePrefix)), postfix: new HarmonyMethod(typeof(CampaignTrace), nameof(UpdatePostfix))));
                var fin = AccessTools.Method(typeof(MapEvent), "FinishBattle");
                if (fin != null)   // (its own class: Harmony shares __state between one class's patches on a method, and PartPrefix's is a long)
                    Try(() => h.Patch(fin, prefix: new HarmonyMethod(typeof(FinishTrace), nameof(FinishTrace.Prefix)), postfix: new HarmonyMethod(typeof(FinishTrace), nameof(FinishTrace.Postfix))));
                // CampaignEvents' typed receivers, walked here (Harmony cannot patch MbEvent<T>.Invoke's shared generic code)
                _eventsProp = AccessTools.Property(typeof(Campaign), "CampaignEvents");
                var ended = AccessTools.Method(typeof(CampaignEvents), "OnMapEventEnded", new[] { typeof(MapEvent) });
                _endedEvent = AccessTools.Field(typeof(CampaignEvents), "_mapEventEnded");
                if (ended != null && _eventsProp != null && _endedEvent != null)
                    Try(() => h.Patch(ended, prefix: new HarmonyMethod(typeof(CampaignTrace), nameof(EndedPrefix))));
                else GameplayHost.PatchFailures.Add("CampaignEvents.OnMapEventEnded (campaign_trace_ms): members not found; its listeners stay untimed");
                var left = AccessTools.Method(typeof(CampaignEvents), "OnSettlementLeft", new[] { typeof(MobileParty), typeof(Settlement) });
                _leftEvent = AccessTools.Field(typeof(CampaignEvents), "_onSettlementLeftEvent");
                if (left != null && _eventsProp != null && _leftEvent != null)
                    Try(() => h.Patch(left, prefix: new HarmonyMethod(typeof(CampaignTrace), nameof(LeftPrefix))));
                var invoke = AccessTools.Method(typeof(MbEvent), "Invoke", Type.EmptyTypes);
                Type rec = typeof(MbEvent).GetNestedType("EventHandlerRec", BindingFlags.NonPublic);
                _list = AccessTools.Field(typeof(MbEvent), "_nonSerializedListenerList");
                _next = rec == null ? null : AccessTools.Field(rec, "Next");
                _action = rec == null ? null : AccessTools.Property(rec, "Action");
                if (invoke != null && _list != null && _next != null && _action != null)
                    Try(() => h.Patch(invoke, prefix: new HarmonyMethod(typeof(CampaignTrace), nameof(InvokePrefix))));
                // the tick itself last: its replacement is compiled now, against callees that are patched (and so not folded in)
                h.Patch(tick, prefix: new HarmonyMethod(typeof(CampaignTrace), nameof(TickPrefix)), postfix: new HarmonyMethod(typeof(CampaignTrace), nameof(TickPostfix)),
                        transpiler: new HarmonyMethod(typeof(CampaignTrace), nameof(TickTranspiler)));
                GameplayHost.Patched.Add($"Campaign.Tick ({_callSites} call sites) + {timed.Count - failed} parts{(invoke != null && _action != null ? " + MbEvent.Invoke" : "")} (campaign_trace_ms)");
                _patched = true;
            }
            // (patched once even after a failure part way: what applied stays, and a second Patch() would time it twice)
            catch (Exception e) { _patched = true; GameplayHost.PatchFailures.Add("Campaign.Tick (campaign_trace_ms): " + e.Message); }
        }

        // ---------------------------------------------------------------- Campaign.Tick's call sites

        private static int _callSites;

        private static IEnumerable<CodeInstruction> TickTranspiler(IEnumerable<CodeInstruction> instructions, ILGenerator gen)
        {
            LocalBuilder t = gen.DeclareLocal(typeof(long));
            MethodInfo ts = AccessTools.Method(typeof(Stopwatch), nameof(Stopwatch.GetTimestamp));
            MethodInfo record = AccessTools.Method(typeof(CampaignTrace), nameof(RecordCall));
            OpCode prev = OpCodes.Nop;
            foreach (CodeInstruction ins in instructions)
            {
                bool prefixed = prev == OpCodes.Constrained || prev == OpCodes.Tailcall || prev == OpCodes.Readonly;
                prev = ins.opcode;
                if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt) && !prefixed && ins.operand is MethodInfo mi
                    && !mi.Name.StartsWith("get_", StringComparison.Ordinal) && !mi.Name.StartsWith("set_", StringComparison.Ordinal) && !mi.Name.StartsWith("op_", StringComparison.Ordinal))
                {
                    _callSites++;
                    var pre = new CodeInstruction(OpCodes.Call, ts);
                    pre.labels.AddRange(ins.labels); ins.labels.Clear();
                    pre.blocks.AddRange(ins.blocks); ins.blocks.Clear();
                    yield return pre;
                    yield return new CodeInstruction(OpCodes.Stloc, t);
                    yield return ins;
                    yield return new CodeInstruction(OpCodes.Ldstr, "call:" + mi.DeclaringType?.Name + "." + mi.Name);
                    yield return new CodeInstruction(OpCodes.Ldloc, t);
                    yield return new CodeInstruction(OpCodes.Call, record);
                }
                else yield return ins;
            }
        }

        private static void RecordCall(string key, long t0)
        {
            if (!_inTick || System.Threading.Thread.CurrentThread.ManagedThreadId != _mainThread) return;
            Parts.TryGetValue(key, out double v);
            Parts[key] = v + Ms(Stopwatch.GetTimestamp() - t0);
        }

        // ---------------------------------------------------------------- map events

        private static string _worstEvent;
        private static double _worstEventMs;
        private static int _updates;

        private sealed class EvState { public long T; public string What; public bool WasFinal; public double Sim, Fin, End; }

        private static double Part(string k) => Parts.TryGetValue(k, out double v) ? v : 0;

        private static string Describe(MapEvent e)
        {
            string type = e.Component != null ? e.EventType.ToString() : "?";
            return $"{type} {e.AttackerSide?.TroopCount ?? 0} v {e.DefenderSide?.TroopCount ?? 0} (state {e.BattleState})";
        }

        private static void UpdatePrefix(MapEvent __instance, out EvState __state)
        {
            __state = null;
            if (!_inTick || System.Threading.Thread.CurrentThread.ManagedThreadId != _mainThread) return;
            _inUpdate++;
            __state = new EvState { T = Stopwatch.GetTimestamp(), What = Describe(__instance), WasFinal = __instance.IsFinalized, Sim = Part(SimKey), Fin = Part(FinKey), End = Part(EndKey) };
        }

        private static void UpdatePostfix(MapEvent __instance, EvState __state)
        {
            if (__state == null) return;
            _inUpdate--;
            _updates++;
            double ms = Ms(Stopwatch.GetTimestamp() - __state.T);
            string result = $"{__state.What} -> {__instance.BattleState}{(__instance.IsFinalized ? ", finalized" : "")}";
            if (ms > _worstEventMs) { _worstEventMs = ms; _worstEvent = result; }
            if (!__state.WasFinal && __instance.IsFinalized)
            {
                Finished++;
                Log.Info($"campaign trace: map event finished #{Finished}: {result}, {ms:F1} ms (simulate {Part(SimKey) - __state.Sim:F1}, finish {Part(FinKey) - __state.Fin:F1}, " +
                         $"ended listeners {Part(EndKey) - __state.End:F1}) at {CampaignTime.Now}");
            }
        }

        private static int _inUpdate;

        /// <summary>A map event finished outside a traced MapEvent.Update (the player's battles, sieges, a mission's end): its line too.</summary>
        private static class FinishTrace
        {
            internal static void Prefix(MapEvent __instance, out EvState __state)
            {
                __state = _inUpdate > 0 ? null : new EvState { T = Stopwatch.GetTimestamp(), What = Describe(__instance), WasFinal = __instance.IsFinalized };
            }

            internal static void Postfix(MapEvent __instance, EvState __state)
            {
                if (__state == null || __state.WasFinal || !__instance.IsFinalized) return;
                Finished++;
                Log.Info($"campaign trace: map event finished #{Finished} (outside the map-event tick): {__state.What} -> {__instance.BattleState}, " +
                         $"finish {Ms(Stopwatch.GetTimestamp() - __state.T):F1} ms at {CampaignTime.Now}");
            }
        }

        // ---------------------------------------------------------------- listeners

        private static FieldInfo _endedEvent, _leftEvent;
        private static PropertyInfo _eventsProp;

        private static object Event(FieldInfo f)
        {
            if (!_inTick || System.Threading.Thread.CurrentThread.ManagedThreadId != _mainThread || Campaign.Current == null || f == null) return null;
            object events = _eventsProp?.GetValue(Campaign.Current);   // (CampaignEvents.Instance, private: Campaign.Current.CampaignEvents, internal)
            return events == null ? null : f.GetValue(events);
        }

        /// <summary>An MbEvent&lt;...&gt;'s InvokeList loop, typed by the caller's delegate: each listener in list order, the next record read
        /// after the call, exceptions passed on; false when the list could not be read (the original then runs).</summary>
        private static bool Walk(object ev, string prefix, Action<Delegate> call)
        {
            FieldInfo list = AccessTools.Field(ev.GetType(), "_nonSerializedListenerList");
            if (list == null) return false;
            object rec = list.GetValue(ev);
            if (rec == null) return true;
            FieldInfo next = AccessTools.Field(rec.GetType(), "Next");
            PropertyInfo action = AccessTools.Property(rec.GetType(), "Action");
            if (next == null || action == null) return false;
            while (rec != null)
            {
                var d = (Delegate)action.GetValue(rec);
                long t = Stopwatch.GetTimestamp();
                call(d);
                string key = prefix + (d.Method.DeclaringType?.Name ?? "?") + "." + d.Method.Name;
                Handlers.TryGetValue(key, out double v);
                Handlers[key] = v + Ms(Stopwatch.GetTimestamp() - t);
                rec = next.GetValue(rec);
            }
            return true;
        }

        private static bool EndedPrefix(MapEvent mapEvent)
        {
            object ev = Event(_endedEvent);
            return ev == null || !Walk(ev, "ended:", d => ((Action<MapEvent>)d)(mapEvent));
        }

        private static bool LeftPrefix(MobileParty party, Settlement settlement)
        {
            object ev = Event(_leftEvent);
            return ev == null || !Walk(ev, "left:", d => ((Action<MobileParty, Settlement>)d)(party, settlement));
        }

        /// <summary>Inside a traced tick: MbEvent.Invoke's own loop (InvokeList) with a stopwatch round each listener.</summary>
        private static bool InvokePrefix(MbEvent __instance)
        {
            if (!_inTick || System.Threading.Thread.CurrentThread.ManagedThreadId != _mainThread) return true;
            object rec = _list.GetValue(__instance);
            while (rec != null)
            {
                var act = (Action)_action.GetValue(rec);
                long t = Stopwatch.GetTimestamp();
                act();
                string key = (act.Method.DeclaringType?.Name ?? "?") + "." + act.Method.Name;
                Handlers.TryGetValue(key, out double v);
                Handlers[key] = v + Ms(Stopwatch.GetTimestamp() - t);
                rec = _next.GetValue(rec);
            }
            return false;
        }

        // ---------------------------------------------------------------- the tick

        private static void TickPrefix()
        {
            Parts.Clear(); Handlers.Clear();
            _worstEvent = null; _worstEventMs = 0; _updates = 0; _inUpdate = 0;
            _g0 = GC.CollectionCount(0); _g1 = GC.CollectionCount(1); _g2 = GC.CollectionCount(2);
            _t0 = Stopwatch.GetTimestamp();
            _mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            _inTick = true;
        }

        private static void TickPostfix()
        {
            _inTick = false;
            double ms = Ms(Stopwatch.GetTimestamp() - _t0);
            if (ms < BattleSettings.CampaignTraceMs) return;
            Logged++;
            var calls = Parts.Where(kv => kv.Key.StartsWith("call:", StringComparison.Ordinal)).ToList();
            double rest = ms - calls.Sum(kv => kv.Value);
            string callTxt = string.Join(", ", calls.Where(kv => kv.Value >= 0.5).OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key.Substring(5)} {kv.Value:F1}"));
            string parts = string.Join(", ", Parts.Where(kv => kv.Value >= 0.5 && !kv.Key.StartsWith("call:", StringComparison.Ordinal)).OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value:F1}"));
            string top = string.Join(", ", Handlers.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key} {kv.Value:F1}"));
            Log.Info($"campaign trace: Campaign.Tick {ms:F0} ms at {CampaignTime.Now} -- calls: {(callTxt.Length > 0 ? callTxt : "-")}, rest {rest:F1}; parts: {parts}; " +
                     $"map events updated {_updates}, worst {_worstEventMs:F1} ms = {_worstEvent ?? "-"}; top listeners: {(top.Length > 0 ? top : "-")}; " +
                     $"GCs in it gen0 {GC.CollectionCount(0) - _g0}, gen1 {GC.CollectionCount(1) - _g1}, gen2 {GC.CollectionCount(2) - _g2}");
        }

        private static void PartPrefix(out long __state) => __state = Stopwatch.GetTimestamp();

        private static void PartPostfix(long __state, MethodBase __originalMethod)
        {
            if (!_inTick || System.Threading.Thread.CurrentThread.ManagedThreadId != _mainThread) return;
            string key = __originalMethod.DeclaringType?.Name + "." + __originalMethod.Name;
            Parts.TryGetValue(key, out double v);
            Parts[key] = v + Ms(Stopwatch.GetTimestamp() - __state);
        }

        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    }
}
