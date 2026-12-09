using System;
using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Incidents;
using TaleWorlds.Localization;
using CalradiaWorldEngine.Gameplay.Logic;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The incidents router (incidents_in_world; tools/design/INCIDENTS_IN_WORLD.md; R-147 addendum, D153). Native rolls and
    /// picks an incident as it always has (IncidentManager.TryInvokeIncident: its global cooldown, the trigger's chance, the
    /// incident's own cooldown and conditions), then its private InvokeIncident hands it to the map screen
    /// (MapState.NextIncident). With the switch on, a prefix there first offers it to the lanes that stage incidents in the
    /// world, and one that takes it keeps it from the map screen:
    /// <list type="bullet">
    /// <item><c>PhysicalIncidents.Route(key, handler)</c>; the key is a type ("PartyCampLife"), a trigger
    /// ("trigger:DuringSiege") or an incident id ("incident_broken_wagon"); asked id first, then trigger, then type.</item>
    /// <item>The handler gets the incident and <c>resolve</c>, and returns true to own it. It is called inside native's
    /// campaign events (a menu option, the hourly tick, a battle's end): queue the incident there; stage it later.</item>
    /// <item><c>resolve(i)</c> runs native's Incident.InvokeOption(i) (its effects, consequence and cooldowns) and returns its
    /// result texts; <c>resolve(-1)</c> resolves it unseen (native's cooldown, no effect). The first call counts.</item>
    /// <item>Unclaimed incidents go native's way, so PhysicalIncidents (alive_incidents) takes them from the map screen as
    /// before.</item>
    /// </list>
    /// Should the prefix not run (a JIT that inlined InvokeIncident into TryInvokeIncident), Update offers what it finds on the
    /// map screen to the same handlers; the log line names the path ("prefix" or "map screen").
    /// </summary>
    public partial class PhysicalIncidents
    {
        private static readonly IncidentRoutes<Func<Incident, Func<int, List<TextObject>>, bool>> Routes =
            new IncidentRoutes<Func<Incident, Func<int, List<TextObject>>, bool>>();
        private static readonly List<Func<Incident, Func<int, List<TextObject>>, bool>> _asked =
            new List<Func<Incident, Func<int, List<TextObject>>, bool>>();
        private static Incident _lastOffered;
        private static long _lastOfferedSeed;   // IncidentManager.ActiveIncidentSeed: new at every roll
        private static bool _offering;

        /// <summary>incidents_in_world: native incidents go to the lanes that stage them in the world.</summary>
        public static bool InWorld => BattleSettings.IncidentsInWorld;

        /// <summary>Routed since the game started (every mission): taken by a handler, resolved by a choice, resolved unseen.</summary>
        public static int RoutedTaken { get; private set; }
        public static int RoutedResolved { get; private set; }
        public static int RoutedIgnored { get; private set; }
        public static string LastRouted { get; private set; } = "";

        /// <summary>Registers a lane's handler for a type, a "trigger:" key or an incident id (the agreed interface,
        /// tools/design/CAMP_EVENING.md section 4). Registering the same method again under the same key replaces it. Safe
        /// with the switch off: nothing is offered then.</summary>
        public static void Route(string key, Func<Incident, Func<int, List<TextObject>>, bool> handler)
        {
            if (handler == null) return;
            if (Routes.Add(key, handler.Method, handler))
                Log.Info($"alive: incidents route {key} -> {handler.Method.DeclaringType?.Name}.{handler.Method.Name} ({Routes.Count} routes)");
        }

        /// <summary>Takes a handler off a key (a lane whose switch went off, or a mission that ended).</summary>
        public static void Unroute(string key, Func<Incident, Func<int, List<TextObject>>, bool> handler)
        {
            if (handler != null) Routes.Remove(key, handler.Method);
        }

        /// <summary>The number of handlers registered (tests).</summary>
        public static int RouteCount => Routes.Count;

        /// <summary>A new or loaded campaign (GameplayHost.OnGameStart, before any behaviour is made): the last game's handlers
        /// are bound to its behaviours, so all go; lanes register again from their behaviours.</summary>
        public static void ResetRoutes()
        {
            Routes.Clear();
            _lastOffered = null;
            _lastOfferedSeed = 0L;
            _offering = false;
            RoutedTaken = RoutedResolved = RoutedIgnored = 0;
            LastRouted = "";
        }

        /// <summary>Offers an incident native has just picked to the registered handlers; true if one took it.</summary>
        internal static bool Offer(Incident inc, string via)
        {
            if (inc == null || !InWorld || Routes.Count == 0 || _offering) return false;
            _lastOffered = inc;
            _lastOfferedSeed = Seed();
            _offering = true;   // a handler that resolves at once can make native roll again (IncidentResolved): no re-entry
            try
            {
                Routes.Candidates(inc.StringId, t => inc.Trigger != null && inc.Trigger.HasTrigger(t), inc.TypeId, _asked);
                for (int i = 0; i < _asked.Count; i++)
                {
                    var handler = _asked[i];
                    var once = new IncidentResolveOnce();
                    bool took;
                    try { took = handler(inc, index => Resolve(inc, once, index)); }
                    catch (Exception e)
                    {
                        Log.Info($"alive: incident {inc.StringId}: handler {handler.Method.Name} threw {e.GetType().Name}: {e.Message}");
                        took = false;
                    }
                    if (!took) continue;
                    HoldGlobalCooldown(inc, once.Done);
                    RoutedTaken++;
                    LastRouted = $"{inc.StringId} -> {handler.Method.DeclaringType?.Name}.{handler.Method.Name}";
                    if (Instance != null) Instance.Taken++;
                    Log.Info($"alive: incident {inc.StringId} ({inc.TypeId}) taken by {handler.Method.DeclaringType?.Name}.{handler.Method.Name} via {via}");
                    return true;
                }
                return false;
            }
            finally { _offering = false; _asked.Clear(); }
        }

        /// <summary>A taken incident's one resolution: native's option (its effects, consequence, IncidentResolved) or unseen.</summary>
        private static List<TextObject> Resolve(Incident inc, IncidentResolveOnce once, int index)
        {
            var said = new List<TextObject>();
            if (!once.TryResolve(index, inc.NumOfOptions, out int option))
            {
                Log.Info($"alive: incident {inc.StringId} resolved twice -- the second ({index}) is ignored");
                return said;
            }
            if (option == IncidentResolveOnce.Unseen)
            {
                try { Campaign.Current.IncidentManager.IncidentResolved(inc); } catch (Exception) { }
                RoutedIgnored++;
                if (Instance != null) Instance.Ignored++;
                Log.Info($"alive: incident {inc.StringId} resolved unseen (routed)");
                return said;
            }
            try { said = inc.InvokeOption(option) ?? said; }
            catch (Exception e)
            {
                Log.Info($"alive: incident {inc.StringId} option {option} failed: {e.GetType().Name}: {e.Message}");
                try { Campaign.Current.IncidentManager.IncidentResolved(inc); } catch (Exception) { }   // InvokeOption threw before its own IncidentResolved
            }
            RoutedResolved++;
            if (Instance != null) { Instance.Resolved++; Instance.LastChoice = $"{inc.StringId}: {inc.GetOptionText(option)}"; }
            Log.Info($"alive: incident {inc.StringId} resolved (routed) -- option {option}");
            return said;
        }

        private static AccessTools.FieldRef<IncidentManager, CampaignTime> _globalCooldown;

        /// <summary>Native starts its global cooldown only in IncidentResolved; while a lane holds the incident, every trigger
        /// would roll again (R-89, 12-02). Held IncidentHold.HoldDays from the take, never shortened, untouched once resolved.</summary>
        private static void HoldGlobalCooldown(Incident inc, bool resolved)
        {
            try
            {
                IncidentManager mgr = Campaign.Current?.IncidentManager;
                if (mgr == null || resolved) return;
                if (_globalCooldown == null) _globalCooldown = AccessTools.FieldRefAccess<IncidentManager, CampaignTime>("_lastGlobalIncidentCooldown");
                ref CampaignTime cd = ref _globalCooldown(mgr);
                double now = CampaignTime.Now.ToHours;
                double held = IncidentHold.CooldownAfterTake(cd.ToHours, now, resolved);
                if (held > cd.ToHours) cd = CampaignTime.Now + CampaignTime.Hours((float)(held - now));
            }
            catch (Exception e)
            {
                Log.Info($"alive: incident {inc?.StringId}: global cooldown not held ({e.GetType().Name}: {e.Message})");
            }
        }

        /// <summary>Update's path: the incident native left on the map screen, offered once if the prefix did not offer it.</summary>
        private static bool OfferPending(Incident pending) =>
            pending != null && !(pending == _lastOffered && Seed() == _lastOfferedSeed) && Offer(pending, "map screen");

        private static long Seed()
        {
            try { return Campaign.Current?.IncidentManager?.ActiveIncidentSeed ?? 0L; }
            catch (Exception) { return 0L; }
        }

        // ------------------------------------------------------------------ the prefix (Harmony)

        public static void Patch(Harmony h)
        {
            try
            {
                var target = AccessTools.Method(typeof(IncidentManager), "InvokeIncident", new[] { typeof(Incident) });
                h.Patch(target, prefix: new HarmonyMethod(typeof(PhysicalIncidents), nameof(InvokeIncidentPrefix)));
                GameplayHost.Patched.Add("IncidentManager.InvokeIncident (prefix, incidents_in_world)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"IncidentManager.InvokeIncident: {e.Message}");
            }
        }

        /// <summary>Native has picked <paramref name="incident"/>: a handler that takes it keeps it from the map screen.</summary>
        private static bool InvokeIncidentPrefix(Incident incident)
        {
            try
            {
                if (!InWorld || incident == null) return true;
                return !Offer(incident, "prefix");
            }
            catch (Exception e)
            {
                Log.Info($"alive: the incidents prefix failed ({e.GetType().Name}: {e.Message}) -- native goes ahead");
                return true;
            }
        }
    }
}
