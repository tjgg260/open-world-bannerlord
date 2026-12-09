using System.Collections.Generic;

namespace CalradiaWorldEngine
{
    /// <summary>What one look at a tracked shape set found (PhysxShapeSets.Probe).</summary>
    internal enum ShapeSetLook
    {
        /// <summary>An actor still holds at least one of its shapes.</summary>
        InUse,
        /// <summary>Every shape has only the set's own reference: no actor uses it.</summary>
        Unused,
        /// <summary>No longer a set of a live cache (the engine freed it, its world ended, or it failed a sanity check).</summary>
        Gone,
    }

    /// <summary>
    /// physx_uncached_sets (the whole map's memory climb, 12-08; roadmap/WHOLE_MAP_STREAMING_1207.md): which of the engine's
    /// un-cached physics shape sets may be released, and when. No engine calls here: PhysxShapeSets feeds it the engine's
    /// "made" and "destroyed" events and its looks, and does what <see cref="Look"/> answers.
    /// A set is released only when it is older than <see cref="GraceMs"/> (the engine makes a set a moment before it
    /// attaches the shapes to an actor) and two looks at least <see cref="ConfirmMs"/> apart both found it unused.
    /// In observe mode nothing is ever released; the same moment is only counted, and a set seen in use again afterwards
    /// counts as "back in use" (the number that says whether releasing is safe).
    /// </summary>
    internal sealed class PhysxShapeSetRules
    {
        public const int GraceMs = 20000, ConfirmMs = 10000;

        private struct Entry
        {
            public long Cache, Body;
            public int MadeAt, UnusedSince;
            public bool Unused, Counted, Cooked;
            // The owner (12-08 redesign): the actors the set was given to (world vt+0x200, 0xFE880), the last of them, and
            // whether that actor's destructor (0x374E00) has run, with or without a bone's actor (+0x68).
            public int Given;
            public long Owner;
            public bool OwnerDead, OwnerBone, Candidate;
            public int DiedAt;   // Environment.TickCount at the owner's death (the Drain's now)
        }

        private readonly Dictionary<long, Entry> _sets = new Dictionary<long, Entry>();
        private readonly List<long> _round = new List<long>();
        private int _next;
        private bool _roundOpen;
        private readonly bool _observe;

        public PhysxShapeSetRules(bool observeOnly) { _observe = observeOnly; }

        /// <summary>Sets the engine made, sets it destroyed itself, sets we released (or, observing, would have), sets seen
        /// in use again after being unused, and sets dropped from tracking as Gone.</summary>
        public long Made, EngineFreed, Released, ReleasedShapes, BackInUse, Dropped;
        /// <summary>The longest a set was unused before it was seen in use again, ms.</summary>
        public int BackInUseLongestMs;
        public int Tracked => _sets.Count;
        /// <summary>The cached kind (a body with cooked data): sets made, look-ups that found a set we track again, sets that
        /// passed the unused test while observing, sets used again after passing it, sets released, and sets left alone because
        /// their look-up record was not found.</summary>
        public long CookedMade, CookedHits, CookedUnused, CookedBackInUse, CookedReleased, CookedNoRecord;
        /// <summary>A cached set was made for this body in this cache (PhysxShapeSets counts the body's records: the diagnostic).</summary>
        public System.Action<long, long> OnCookedMade;

        /// <summary>The engine made an un-cached set in this cache. A set made again at an address we still track replaces it.</summary>
        public void OnMade(long set, long cache, int now) => OnMade(set, cache, 0, false, now);

        /// <summary>The engine handed a set to a cache: an un-cached one it just made, or (cooked) a cached one it made or
        /// found again by look-up.</summary>
        public void OnMade(long set, long cache, long body, bool cooked, int now)
        {
            if (set == 0) return;
            if (cooked)
            {
                if (_sets.TryGetValue(set, out Entry old) && old.Cooked && old.Cache == cache) { CookedHits++; return; }
                CookedMade++;
                _sets[set] = new Entry { Cache = cache, Body = body, MadeAt = now, Cooked = true };
                OnCookedMade?.Invoke(cache, body);
                return;
            }
            Made++;
            _sets[set] = new Entry { Cache = cache, MadeAt = now };
        }

        /// <summary>The owner probe: hand-overs seen, those of sets we track, the most actors one un-cached / cached set was
        /// given to, actor deaths, deaths with a bone's actor, deaths whose set we track but whose hand-over we never saw.</summary>
        public long Given, GivenTracked, ActorDeaths, BoneDeaths, DeathsOwnerUnseen;
        public int MostGiven, MostGivenCooked;
        /// <summary>Un-cached sets that pass the new rule (given once, that actor dead, no bone actor).</summary>
        public long NewRuleCandidates;
        /// <summary>Sets the old rule (unused twice) would release, by their owner at that moment: alive, dead, never seen.</summary>
        public long OldRuleOwnerAlive, OldRuleOwnerDead, OldRuleOwnerUnseen;

        /// <summary>The engine gave a set to an actor (the actor's +0x38).</summary>
        public void OnGiven(long actor, long set)
        {
            Given++;
            if (set == 0 || !_sets.TryGetValue(set, out Entry e)) return;
            GivenTracked++;
            e.Given++;
            e.Owner = actor;
            e.OwnerDead = false;
            if (e.Cooked) { if (e.Given > MostGivenCooked) MostGivenCooked = e.Given; }
            else if (e.Given > MostGiven) MostGiven = e.Given;
            _sets[set] = e;
        }

        /// <summary>An actor object died (its destructor ran): its set, and its bone's actor (non-zero = the skeleton kind).</summary>
        public void OnActorDied(long actor, long set, long bone)
        {
            ActorDeaths++;
            if (bone != 0) BoneDeaths++;
            if (set == 0 || !_sets.TryGetValue(set, out Entry e)) return;
            if (e.Owner == 0) { DeathsOwnerUnseen++; return; }
            if (e.Owner != actor) return;
            e.OwnerDead = true;
            e.OwnerBone = bone != 0;
            e.DiedAt = _now;
            if (!e.Cooked && e.Given == 1 && bone == 0 && !e.Candidate) { e.Candidate = true; NewRuleCandidates++; }
            _sets[set] = e;
        }

        /// <summary>The new rule's answer for a set: un-cached, given to exactly one actor, that actor dead, no bone actor.</summary>
        public bool PassesNewRule(long set) => _sets.TryGetValue(set, out Entry e) && e.Candidate;

        /// <summary>The engine destroyed a set (any set: ones we do not track are ignored).</summary>
        public void OnDestroyed(long set)
        {
            if (_sets.Remove(set)) EngineFreed++;
        }

        /// <summary>The next tracked set that is old enough to look at, and its cache; 0 when none is due on this call.
        /// Walks every tracked set once per round, at the caller's pace.</summary>
        public long NextDue(int now, out long cache)
        {
            cache = 0;
            if (_next >= _round.Count)
            {
                if (_roundOpen) { _roundOpen = false; return 0; }               // the round just ended: 0 once, a new round on the next call
                _round.Clear();
                _round.AddRange(_sets.Keys);
                _next = 0;
                _roundOpen = true;
            }
            while (_next < _round.Count)
            {
                long set = _round[_next++];
                if (!_sets.TryGetValue(set, out Entry e)) continue;            // destroyed or released since the round began
                if (unchecked(now - e.MadeAt) < GraceMs) continue;
                cache = e.Cache;
                return set;
            }
            _roundOpen = false;
            return 0;
        }

        /// <summary>One look at a set. True = release it now (never in observe mode); the caller then calls
        /// <see cref="OnReleased"/>.</summary>
        public bool Look(long set, ShapeSetLook look, int now)
        {
            if (!_sets.TryGetValue(set, out Entry e)) return false;
            if (unchecked(now - e.MadeAt) < GraceMs) return false;
            switch (look)
            {
                case ShapeSetLook.Gone:
                    _sets.Remove(set);
                    Dropped++;
                    return false;
                case ShapeSetLook.InUse:
                    if (e.Unused)
                    {
                        // Only a set that had passed the confirm time counts: a short unused spell is the engine's own
                        // make-then-attach gap, which the confirm time exists to cover.
                        int was = unchecked(now - e.UnusedSince);
                        if (e.Cooked) { if (e.Counted) CookedBackInUse++; }
                        else if (e.Counted || was >= ConfirmMs)
                        {
                            BackInUse++;
                            if (was > BackInUseLongestMs) BackInUseLongestMs = was;
                        }
                        e.Counted = false;
                        e.Unused = false;
                        _sets[set] = e;
                    }
                    return false;
                default:
                    if (!e.Unused)
                    {
                        e.Unused = true;
                        e.UnusedSince = now;
                        _sets[set] = e;
                        return false;
                    }
                    if (unchecked(now - e.UnusedSince) < ConfirmMs) return false;
                    if (!_observe) return true;
                    if (!e.Counted)
                    {
                        e.Counted = true;
                        _sets[set] = e;
                        if (e.Cooked) CookedUnused++;
                        else
                        {
                            Released++;                                          // (observing: "would have been released")
                            if (e.Owner == 0) OldRuleOwnerUnseen++;
                            else if (e.OwnerDead) OldRuleOwnerDead++;
                            else OldRuleOwnerAlive++;
                        }
                    }
                    return false;
            }
        }

        /// <summary>The set's shapes were released and its list emptied: it is no longer tracked.</summary>
        public void OnReleased(long set, int shapes)
        {
            if (!_sets.TryGetValue(set, out Entry e)) return;
            _sets.Remove(set);
            if (e.Cooked) CookedReleased++; else Released++;
            ReleasedShapes += shapes;
        }

        /// <summary>The body a cached set was made for (its look-up record is found through it); 0 for the un-cached kind.</summary>
        public long BodyOf(long set) => _sets.TryGetValue(set, out Entry e) && e.Cooked ? e.Body : 0;
        private int _now;

        /// <summary>One line on a set for the release log (mode 3's shard hunt): made when, given how often, its owner, dead
        /// how long ago, with a bone's actor or not.</summary>
        public string Describe(long set, int now)
        {
            if (!_sets.TryGetValue(set, out Entry e)) return "untracked";
            return $"{(e.Cooked ? "cached" : "un-cached")}, made {(now - e.MadeAt) / 1000} s ago, given {e.Given}, owner {e.Owner:X}" +
                   (e.Owner == 0 ? " never seen" : e.OwnerDead ? $" dead {(now - e.DiedAt) / 1000} s{(e.OwnerBone ? " (bone)" : "")}" : " ALIVE");
        }

        public bool IsCooked(long set) => _sets.TryGetValue(set, out Entry e) && e.Cooked;

        /// <summary>A cached set whose look-up record was not found is left as it is and no longer tracked.</summary>
        public void OnNoRecord(long set)
        {
            if (_sets.Remove(set)) CookedNoRecord++;
        }

        /// <summary>Sets unused at their last look (a count for the log; walks the table).</summary>
        public int UnusedNow()
        {
            int n = 0;
            foreach (KeyValuePair<long, Entry> kv in _sets) if (kv.Value.Unused && !kv.Value.Cooked) n++;
            return n;
        }

        /// <summary>Slots of one ring event. Slot 0's low two bits name it: 0 = made (the set, the cache, the body, the body's
        /// cooked-data byte); 1 = the set destroyed; 2 = an actor died (the actor, its set, its bone's actor); 3 = a set given
        /// (the actor, the set). Sets and actors are at least 8-byte aligned, so the bits are free.</summary>
        public const int EventSlots = 4;

        /// <summary>Decodes the stubs' ring from <paramref name="read"/> up to <paramref name="upTo"/> (slot counts).
        /// Returns the new read position. Events more than a ring behind are lost and skipped (their sets stay untracked,
        /// so are simply not released).</summary>
        public long Drain(System.Func<long, long> slot, long read, long upTo, int slots, int now, out long lost)
        {
            lost = 0;
            _now = now;
            if (upTo - read > slots) { lost = (upTo - read - slots) / EventSlots; read = upTo - slots; }
            for (; read + EventSlots - 1 < upTo; read += EventSlots)
            {
                long a = slot(read & (slots - 1));
                long kind = a & 3;
                if (kind == 1) OnDestroyed(a & ~3L);
                else if (kind == 2) OnActorDied(a & ~3L, slot((read + 1) & (slots - 1)), slot((read + 2) & (slots - 1)));
                else if (kind == 3) OnGiven(a & ~3L, slot((read + 1) & (slots - 1)));
                else OnMade(a, slot((read + 1) & (slots - 1)), slot((read + 2) & (slots - 1)), (slot((read + 3) & (slots - 1)) & 0xFF) != 0, now);
            }
            return read;
        }
    }
}
