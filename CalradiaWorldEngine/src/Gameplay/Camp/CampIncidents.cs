using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Incidents;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Camp
{
    /// <summary>
    /// R-151 native incidents at the fire (camp_incidents; tools/design/CAMP_EVENING.md section 4). Registers R-151's 30 incident
    /// ids with things-todo-wild's router (<c>PhysicalIncidents.Route</c>, incidents_in_world) at every session's launch, and
    /// holds the one native picks until the next evening at camp, where <see cref="CampEvening"/> plays it at the fire and the
    /// player answers with native's own option texts. Native's roll, chances, conditions, effects and cooldowns are untouched;
    /// while one is held, the router keeps native's global incident cooldown past the hold (Logic.IncidentHold: IncidentManager
    /// only starts it when an incident is resolved, so holding one for an evening would otherwise let it roll again). One held
    /// <see cref="CampIncidentRules.HoldDays"/> days without an evening is resolved unseen (its cooldown, no effect). Takes
    /// nothing unless camp_life_fire is on too (no evening, no fire to play it at). Nothing saved: a held incident lost to a
    /// load is simply never resolved, and native may roll it again.
    /// </summary>
    public sealed class CampIncidents : CampaignBehaviorBase
    {
        public static CampIncidents Current => Campaign.Current?.GetCampaignBehavior<CampIncidents>();

        // counters for the test word and the log (the session's)
        public static int Taken, Played, Answered, Unseen, Displaced, Expired;
        public static string Last = "";

        public sealed class Held
        {
            public Incident Incident;
            public Func<int, List<TextObject>> Resolve;
            public bool Done;
        }

        private readonly CampHold<Held> _hold = new CampHold<Held>();
        private bool _routed;

        /// <summary>The incident held for tonight, or null.</summary>
        public Incident Waiting => _hold.Item?.Incident;

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, _ => RouteAll());
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHour);
        }

        public override void SyncData(IDataStore dataStore) { }

        /// <summary>Registers the routes now if the switch was turned on after the session launched (the test word).</summary>
        public void RouteNow() => RouteAll();

        private void RouteAll()
        {
            if (!BattleSettings.CampIncidents || _routed) return;
            _routed = true;
            int n = 0;
            foreach (string id in CampIncidentRules.Ids) { Alive.PhysicalIncidents.Route(id, Take); n++; }
            Log.Info($"camp incidents: {n} incident ids routed to the evening fire (camp_incidents; incidents_in_world {(BattleSettings.IncidentsInWorld ? 1 : 0)}, camp_life_fire {(BattleSettings.CampLifeFire ? 1 : 0)})");
        }

        /// <summary>The router's handler: one of ours is held for the evening (true), anything else is left to the others.</summary>
        private bool Take(Incident inc, Func<int, List<TextObject>> resolve)
        {
            if (inc == null || resolve == null || !BattleSettings.CampIncidents || !BattleSettings.CampLifeFire) return false;
            if (!CampIncidentRules.Ours(inc.StringId)) return false;
            Held old = _hold.Offer(new Held { Incident = inc, Resolve = resolve }, CampaignTime.Now.ToDays);
            if (old != null)
            {
                Displaced++;
                ResolveUnseen(old, "a newer one took its place");
            }
            Taken++;
            Last = $"{inc.StringId} held for the evening";
            Log.Info($"camp incidents: {inc.StringId} ({inc.TypeId}) held for the next evening at camp (up to {CampIncidentRules.HoldDays:F0} days)");
            return true;
        }

        private void OnHour()
        {
            if (!_routed && BattleSettings.CampIncidents) RouteAll();   // (the switch turned on in play)
            Held old = _hold.Expired(CampaignTime.Now.ToDays);
            if (old == null) return;
            Expired++;
            ResolveUnseen(old, $"held {CampIncidentRules.HoldDays:F0} days without an evening at camp");
        }

        /// <summary>The evening: the held incident, taken for tonight's fire (null if none, or it no longer fits: then resolved unseen).</summary>
        public Held TakeForTonight()
        {
            Held h = _hold.Item;
            if (h == null) return null;
            if (!Alive.PhysicalIncidents.CanInvoke(h.Incident))   // native's own re-check (also sets its text variables again)
            {
                _hold.Take();
                ResolveUnseen(h, "no longer fits");
                return null;
            }
            _hold.Take();
            Played++;
            Last = $"{h.Incident.StringId} played at the fire";
            return h;
        }

        /// <summary>Tonight's incident answered: native's option (index from 0), its effects and cooldowns; returns its texts.</summary>
        public static List<TextObject> Answer(Held h, int option)
        {
            if (h == null || h.Done) return new List<TextObject>();
            h.Done = true;
            Answered++;
            List<TextObject> said;
            try { said = h.Resolve(option) ?? new List<TextObject>(); }
            catch (Exception e) { said = new List<TextObject>(); Log.Info($"camp incidents: {h.Incident?.StringId} option {option} failed: {e.GetType().Name}: {e.Message}"); }
            Last = $"{h.Incident?.StringId} answered: {h.Incident?.GetOptionText(option)}";
            Log.Info($"camp incidents: {h.Incident?.StringId} answered at the fire -- option {option} \"{h.Incident?.GetOptionText(option)}\"; {said.Count} result lines");
            return said;
        }

        /// <summary>Tonight's incident not heard (the player never came, the camp broke): resolved unseen.</summary>
        public static void NotHeard(Held h, string why)
        {
            if (h == null || h.Done) return;
            ResolveUnseen(h, why);
        }

        private static void ResolveUnseen(Held h, string why)
        {
            if (h == null || h.Done) return;
            h.Done = true;
            Unseen++;
            try { h.Resolve(-1); }
            catch (Exception e) { Log.Info($"camp incidents: {h.Incident?.StringId} unseen failed: {e.GetType().Name}: {e.Message}"); }
            Last = $"{h.Incident?.StringId} resolved unseen ({why})";
            Log.Info($"camp incidents: {h.Incident?.StringId} resolved unseen -- {why}");
        }
    }
}
