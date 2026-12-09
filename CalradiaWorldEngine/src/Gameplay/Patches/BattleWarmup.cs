using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;

namespace CalradiaWorldEngine.Gameplay.Patches
{
    /// <summary>
    /// battle_warmup (BattleSettings.BattleWarmup, default 0): the campaign's battle-end code compiled at mission start, under the loading
    /// screen, instead of in the frame where the first off-screen battle ends. R1C_ct2 (11-10): one 102 v 7 field battle ending took 151 ms
    /// of one campaign tick (simulate 92, finish 57), which smells of first-run JIT; the coordinator's three rides each had exactly one
    /// campaign.Tick frame over 100 ms.
    /// <para>RuntimeHelpers.PrepareMethod compiles one method, not what it calls, so this walks the IL: the roots are every method declared on
    /// MapEvent, MapEventSide, MapEventParty and MapEventManager; each body's call / callvirt / newobj / ldftn targets are the next level, down
    /// battle_warmup_depth levels, at most battle_warmup_cap methods. A virtual call also reaches every override in the walked assemblies (the
    /// campaign models, the map-event components, the event receivers). A CampaignEvents method that loads an MbEvent field reaches that
    /// event's listeners -- the behaviours' handlers, vanilla's, the mods' and ours -- and those hops cost no depth.</para>
    /// <para>Care: a Harmony-patched method runs its replacement (compiled when it was patched), so the original is walked but not prepared,
    /// and its patch methods are walked too. Open generics are skipped; closed ones are prepared with their instantiation. Interface calls
    /// are not followed (counted). Nothing is run: no handler, no static constructor is called by this code (PrepareMethod outside a
    /// constrained execution region only compiles), so the battles keep the same handlers, order and outcome.</para>
    /// </summary>
    internal static class BattleWarmup
    {
        private static bool _ran;
        public static string Status = "not run";
        public static int Prepared;

        private static readonly string[] Skip = { "System", "mscorlib", "Microsoft", "Mono", "MonoMod", "0Harmony", "Harmony", "Newtonsoft", "netstandard", "Steamworks", "Bannerlord.ButterLib", "Bannerlord.UIExtenderEx", "Bannerlord.Harmony", "CalradiaWorldEngine.AII" };   // (R-158: the AI Influence glue, loaded only with AI Influence)

        private static bool Walked(Assembly a)
        {
            if (a == null || a.IsDynamic) return false;
            string n = a.GetName().Name;
            foreach (string s in Skip) if (n.StartsWith(s, StringComparison.Ordinal)) return false;
            return true;
        }

        private static (Module, int) Key(MethodBase m) => (m.Module, m.MetadataToken);

        public static void Run()
        {
            if (_ran) return;
            _ran = true;
            if (Campaign.Current == null) { Status = "no campaign"; Log.Info("battle warm-up: no campaign, nothing done"); return; }
            var sw = Stopwatch.StartNew();
            long priv0 = Process.GetCurrentProcess().PrivateMemorySize64;
            int depthMax = BattleSettings.BattleWarmupDepth, cap = BattleSettings.BattleWarmupCap;
            int patched = 0, open = 0, noBody = 0, failed = 0, iface = 0, listeners = 0, overridesFollowed = 0, walked = 0;
            bool capped = false;
            try
            {
                // the overrides of every virtual method in the walked assemblies, by the base definition's (module, token)
                var overrides = new Dictionary<(Module, int), List<MethodInfo>>();
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies().Where(Walked))
                {
                    Type[] types;
                    try { types = a.GetTypes(); }
                    catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                    catch (Exception) { continue; }
                    foreach (Type t in types)
                    {
                        MethodInfo[] ms;
                        try { ms = t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
                        catch (Exception) { continue; }
                        foreach (MethodInfo m in ms)
                        {
                            if (!m.IsVirtual) continue;
                            MethodInfo b;
                            try { b = m.GetBaseDefinition(); } catch (Exception) { continue; }
                            if (b == null || b == m) continue;
                            var k = Key(b);
                            if (!overrides.TryGetValue(k, out var l)) overrides[k] = l = new List<MethodInfo>();
                            l.Add(m);
                        }
                    }
                }
                // the live campaign events: CampaignEvents' MbEvent fields -> their listeners' methods
                object events = AccessTools.Property(typeof(Campaign), "CampaignEvents")?.GetValue(Campaign.Current);
                var seen = new HashSet<(Module, int)>();
                var queue = new Queue<(MethodBase m, int depth)>();
                void Enqueue(MethodBase m, int depth)
                {
                    if (m == null || depth > depthMax || !Walked(m.Module.Assembly)) return;
                    if (seen.Count >= cap) { capped = true; return; }
                    if (m.DeclaringType != null && m.DeclaringType.IsGenericType && m.ContainsGenericParameters) { open++; return; }
                    if (!seen.Add(Key(m))) return;
                    queue.Enqueue((m, depth));
                }
                const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                foreach (Type t in new[] { typeof(MapEvent), typeof(MapEventSide), typeof(MapEventParty), AccessTools.TypeByName("TaleWorlds.CampaignSystem.MapEvents.MapEventManager") })
                {
                    if (t == null) continue;
                    foreach (MethodBase m in t.GetMethods(All).Cast<MethodBase>().Concat(t.GetConstructors(All))) Enqueue(m, 0);
                }
                while (queue.Count > 0)
                {
                    var (m, depth) = queue.Dequeue();
                    walked++;
                    HarmonyLib.Patches info = null;
                    try { info = Harmony.GetPatchInfo(m); } catch (Exception) { }
                    if (info != null)
                    {
                        patched++;
                        foreach (HarmonyLib.Patch p in info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers)) Enqueue(p.PatchMethod, depth);
                    }
                    else if (m.IsAbstract || m.GetMethodBody() == null) noBody++;
                    else
                    {
                        try
                        {
                            Type dt = m.DeclaringType;
                            Type[] targs = (dt != null && dt.IsGenericType ? dt.GetGenericArguments() : Type.EmptyTypes)
                                .Concat(m.IsGenericMethod ? m.GetGenericArguments() : Type.EmptyTypes).ToArray();
                            if (m.IsGenericMethodDefinition) { open++; }
                            else if (targs.Length > 0) RuntimeHelpers.PrepareMethod(m.MethodHandle, targs.Select(x => x.TypeHandle).ToArray());
                            else RuntimeHelpers.PrepareMethod(m.MethodHandle);
                            Prepared++;
                        }
                        catch (Exception) { failed++; }
                    }
                    if (m.IsAbstract) { FollowOverrides(m, depth); continue; }
                    IEnumerable<KeyValuePair<OpCode, object>> body;
                    try { body = PatchProcessor.ReadMethodBody(m).ToList(); }
                    catch (Exception) { continue; }
                    bool isEvents = m.DeclaringType == typeof(CampaignEvents);
                    foreach (var ins in body)
                    {
                        if (ins.Value is MethodBase callee)
                        {
                            OpCode op = ins.Key;
                            if (op != OpCodes.Call && op != OpCodes.Callvirt && op != OpCodes.Newobj && op != OpCodes.Ldftn && op != OpCodes.Ldvirtftn) continue;
                            // the event plumbing costs no depth: dispatcher -> receivers -> CampaignEvents -> listeners
                            bool free = callee.DeclaringType == typeof(CampaignEventDispatcher) || callee.DeclaringType == typeof(CampaignEventReceiver);
                            int next = free ? depth : depth + 1;
                            Enqueue(callee, next);
                            if ((op == OpCodes.Callvirt || op == OpCodes.Ldvirtftn) && callee.IsVirtual && !callee.IsFinal)
                            {
                                if (callee.DeclaringType != null && callee.DeclaringType.IsInterface) { iface++; continue; }
                                FollowOverrides(callee, next);
                            }
                        }
                        else if (isEvents && events != null && ins.Value is FieldInfo f && f.FieldType.Name.StartsWith("MbEvent", StringComparison.Ordinal))
                        {
                            object ev;
                            try { ev = f.GetValue(events); } catch (Exception) { continue; }
                            foreach (MethodInfo lm in Listeners(ev)) { listeners++; Enqueue(lm, depth); }
                        }
                    }
                }

                void FollowOverrides(MethodBase callee, int depth)
                {
                    if (!(callee is MethodInfo mi)) return;
                    MethodInfo b;
                    try { b = mi.GetBaseDefinition(); } catch (Exception) { return; }
                    if (b == null || !overrides.TryGetValue(Key(b), out var list)) return;
                    foreach (MethodInfo o in list) { overridesFollowed++; Enqueue(o, depth); }
                }
            }
            catch (Exception e) { failed++; Log.Info($"battle warm-up: stopped by {e.GetType().Name}: {e.Message}"); }
            long priv1 = Process.GetCurrentProcess().PrivateMemorySize64;
            Status = $"{Prepared} methods prepared of {walked} walked (depth {depthMax}, cap {cap}{(capped ? ", CAP HIT" : "")}): " +
                     $"{patched} Harmony-patched (walked, not prepared), {noBody} without a body, {open} open generics skipped, {failed} failed, " +
                     $"{listeners} event listeners and {overridesFollowed} overrides followed, {iface} interface calls not followed; " +
                     $"{sw.Elapsed.TotalMilliseconds:F0} ms, private {(priv1 - priv0) / 1048576.0:+0;-0} MB";
            Log.Info("battle warm-up: " + Status);
        }

        /// <summary>An MbEvent's non-serialized listeners (any arity): the list's records, each one's Action delegate's method.</summary>
        private static IEnumerable<MethodInfo> Listeners(object ev)
        {
            if (ev == null) yield break;
            FieldInfo list = AccessTools.Field(ev.GetType(), "_nonSerializedListenerList");
            object rec = list?.GetValue(ev);
            int guard = 0;
            while (rec != null && guard++ < 10000)
            {
                Type rt = rec.GetType();
                var d = AccessTools.Property(rt, "Action")?.GetValue(rec) as Delegate;
                if (d != null) foreach (Delegate one in d.GetInvocationList()) yield return one.Method;
                rec = AccessTools.Field(rt, "Next")?.GetValue(rec);
            }
        }
    }
}
