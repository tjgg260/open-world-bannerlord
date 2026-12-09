using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// The incidents router's table (incidents_in_world; tools/design/INCIDENTS_IN_WORLD.md; R-147 addendum, D153). Lanes
    /// register a handler for the native incidents they stage in the world: R-151's camp evening, R-146's siege, R-147's
    /// road. A key is an incident id ("incident_broken_wagon"), a trigger ("trigger:DuringSiege") or an incident type
    /// ("PartyCampLife"). Handlers are asked most specific first (id, then trigger, then type), and within a key in the
    /// order they registered; each handler at most once per incident. Registering again under the same key and owner
    /// replaces the earlier handler (a campaign reload registers again). Game-free, so the rules are tested without the game.
    /// </summary>
    public sealed class IncidentRoutes<THandler> where THandler : class
    {
        /// <summary>A key that names a trigger starts with this.</summary>
        public const string TriggerPrefix = "trigger:";

        private struct Entry
        {
            public object Owner;
            public THandler Handler;
        }

        private readonly Dictionary<string, List<Entry>> _byKey = new Dictionary<string, List<Entry>>(StringComparer.Ordinal);
        private readonly List<string> _triggerKeys = new List<string>();

        /// <summary>Handlers registered, over all keys.</summary>
        public int Count { get; private set; }

        /// <summary>Registers a handler under a key; the same owner under the same key replaces its earlier handler.
        /// Returns false for an empty key, owner or handler.</summary>
        public bool Add(string key, object owner, THandler handler)
        {
            if (string.IsNullOrEmpty(key) || owner == null || handler == null) return false;
            if (key.StartsWith(TriggerPrefix, StringComparison.Ordinal) && key.Length == TriggerPrefix.Length) return false;
            if (!_byKey.TryGetValue(key, out List<Entry> list))
            {
                list = new List<Entry>();
                _byKey[key] = list;
                if (key.StartsWith(TriggerPrefix, StringComparison.Ordinal)) _triggerKeys.Add(key);
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (!Equals(list[i].Owner, owner)) continue;
                list[i] = new Entry { Owner = owner, Handler = handler };
                return true;
            }
            list.Add(new Entry { Owner = owner, Handler = handler });
            Count++;
            return true;
        }

        /// <summary>Removes the owner's handler under the key; false if there was none.</summary>
        public bool Remove(string key, object owner)
        {
            if (string.IsNullOrEmpty(key) || owner == null || !_byKey.TryGetValue(key, out List<Entry> list)) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (!Equals(list[i].Owner, owner)) continue;
                list.RemoveAt(i);
                Count--;
                return true;
            }
            return false;
        }

        public void Clear()
        {
            _byKey.Clear();
            _triggerKeys.Clear();
            Count = 0;
        }

        /// <summary>The handlers to ask for an incident, in order, each once: those under its id, then under each of its
        /// triggers (asked through <paramref name="hasTrigger"/>, in the order the trigger keys were first registered), then
        /// under its type. <paramref name="into"/> is cleared first.</summary>
        public void Candidates(string incidentId, Func<string, bool> hasTrigger, string typeId, List<THandler> into)
        {
            into.Clear();
            if (Count == 0) return;
            Append(incidentId, into);
            if (hasTrigger != null)
            {
                for (int i = 0; i < _triggerKeys.Count; i++)
                {
                    string key = _triggerKeys[i];
                    if (hasTrigger(key.Substring(TriggerPrefix.Length))) Append(key, into);
                }
            }
            Append(typeId, into);
        }

        private void Append(string key, List<THandler> into)
        {
            if (string.IsNullOrEmpty(key) || !_byKey.TryGetValue(key, out List<Entry> list)) return;
            for (int i = 0; i < list.Count; i++)
            {
                THandler h = list[i].Handler;
                bool seen = false;
                for (int j = 0; j < into.Count; j++) if (ReferenceEquals(into[j], h)) { seen = true; break; }
                if (!seen) into.Add(h);
            }
        }
    }

    /// <summary>Native starts its global incident cooldown only in IncidentResolved (1.5.6 IncidentManager), so while a lane
    /// holds a taken incident unresolved, every trigger would roll again. The router holds the cooldown for that time: it is
    /// only ever lengthened, and not at all once the incident is resolved (IncidentResolved has set native's own). Game-free.</summary>
    public static class IncidentHold
    {
        /// <summary>How long a held incident keeps native from rolling another (campaign days): R-151 holds one up to two
        /// days for the evening; a road or siege staging resolves within the hour.</summary>
        public const double HoldDays = 2.1;

        /// <summary>The global cooldown (in hours) after an incident is taken at <paramref name="nowHours"/>.</summary>
        public static double CooldownAfterTake(double cooldownHours, double nowHours, bool resolved)
        {
            if (resolved) return cooldownHours;
            double hold = nowHours + HoldDays * 24.0;
            return cooldownHours < hold ? hold : cooldownHours;
        }
    }

    /// <summary>The one resolution a taken incident gets (the handler's resolve callback). The first call wins: an option
    /// index runs that native option (clamped to the incident's options), -1 resolves it unseen (native's cooldown, no
    /// effect); any later call does nothing. Game-free.</summary>
    public sealed class IncidentResolveOnce
    {
        public const int Unseen = -1;

        /// <summary>The option chosen (or <see cref="Unseen"/>); null until resolved.</summary>
        public int? Chosen { get; private set; }

        public bool Done => Chosen.HasValue;

        /// <summary>True the first time, with the option to run (<see cref="Unseen"/> for none). A negative index is unseen;
        /// an index past the last option is the last option; an incident without options resolves unseen.</summary>
        public bool TryResolve(int index, int numOptions, out int option)
        {
            option = Unseen;
            if (Chosen.HasValue) return false;
            if (index >= 0 && numOptions > 0) option = Math.Min(index, numOptions - 1);
            Chosen = option;
            return true;
        }
    }
}
