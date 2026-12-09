using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Audio;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// R-152 the boredom count (the user 12-01, "Just build everything"; BRIEF_R147_ALIVE.md): the ride word "boredom", read-only.
    /// Once a second of the ride tour (ridetour / rideroute, the R1 ride) it notes every interesting thing the rider meets:
    /// <list type="bullet">
    /// <item>"person": a man or woman not of the player's party comes within 50 m ("roadside" when they are a roadside scene's);</item>
    /// <item>"animal": an animal without a rider comes within 150 m and within 50 degrees of where the rider looks;</item>
    /// <item>"sound": an ambient detail loop the rider hears starts (AmbientEmitters' set gains a name);</item>
    /// <item>"crest": a rise crested (8 m up, then 3 m down; <see cref="BoredomRules.Crests"/>);</item>
    /// <item>"sight": a settlement within 2.5 km first seen over the ground (24 height samples on the line, gate + 8 m).</item>
    /// </list>
    /// Logs "boredom: place / ev / at" lines while riding and the gaps at the end (<see cref="BoredomRules.Gaps"/>): the longest,
    /// p90, the gaps over 90 s with where they start. tools/boredom_map.py draws those lines as a map PNG. It changes nothing in
    /// play, so it has no switch; its cost is one sample a second, only on a test ride with the word.
    /// </summary>
    public sealed class BoredomCount
    {
        private const float PersonRadius = 50f, AnimalRadius = 150f, SightRange = 2500f, PlaceRange = 4000f, Every = 1f, TrackEvery = 10f;
        private static readonly float AnimalCos = (float)Math.Cos(50.0 * Math.PI / 180.0);
        private const int SightSamples = 24, SightsPerSample = 3;

        private struct Ev { public float T, X, Y, Ridden; public string Kind, What; }
        private struct Place { public string Id; public Vec2 At; public float Z; public bool Seen; }

        private readonly List<Ev> _ev = new List<Ev>();
        private readonly HashSet<int> _people = new HashSet<int>(), _animals = new HashSet<int>();
        private readonly HashSet<string> _parties = new HashSet<string>();   // war parties whose men came within 50 m
        private readonly HashSet<string> _sounds = new HashSet<string>();
        private readonly MBList<Agent> _near = new MBList<Agent>();
        private readonly float[] _ground = new float[SightSamples];
        private readonly BoredomRules.Crests _crests = new BoredomRules.Crests();
        private List<Place> _places;
        private int _placeNext;
        private float _next, _trackNext, _start = -1f, _last;
        private Vec2 _startAt;
        private int _errors, _idleEvery;
        private readonly BoredomRules.Tally _idle = new BoredomRules.Tally();
        private Vec2 _idleWorstAt;
        private float _idleWorstShare = -1f;
        private int _idleWorstSeen;
        private const float IdleRadius = 100f;
        private const int IdleSampleEvery = 5;

        /// <summary>One frame of the ride: samples once a second; on <paramref name="end"/> logs the gaps.</summary>
        public void Tick(Mission mission, Agent me, Vec2 pos, float t, float ridden, bool end, Action<string> record)
        {
            if (mission == null || me == null) return;
            if (_start < 0f) { _start = t; _next = t; _trackNext = t; _startAt = pos; }
            _last = t;
            if (t >= _next || end)
            {
                _next = t + Every;
                try { Sample(mission, me, pos, t, ridden, record); }
                catch (Exception e) { if (_errors++ < 3) record($"  boredom: sample {e.GetType().Name}: {e.Message}"); }
            }
            if (t >= _trackNext || end)
            {
                _trackNext = t + TrackEvery;
                record($"  boredom: at {t:F0} {pos.x:F0} {pos.y:F0} {ridden:F0}");
            }
            if (end) Report(record);
        }

        private void Note(float t, Vec2 pos, float ridden, string kind, string what, Action<string> record)
        {
            _ev.Add(new Ev { T = t, X = pos.x, Y = pos.y, Ridden = ridden, Kind = kind, What = what });
            record($"  boredom: ev {t:F0} {pos.x:F0} {pos.y:F0} {kind} {what}");
        }

        private void Sample(Mission mission, Agent me, Vec2 pos, float t, float ridden, Action<string> record)
        {
            // People within 50 m, not of the player's own party (the escort rides with him).
            _near.Clear();
            mission.GetNearbyAgents(pos, AnimalRadius, _near);
            Vec2 look = me.LookDirection.AsVec2;
            if (look.Length > 1e-3f) look = look.Normalized();
            foreach (Agent a in _near)
            {
                if (a == null || a == me || a == me.MountAgent || !a.IsActive()) continue;
                Vec2 d = a.Position.AsVec2 - pos;
                float dist = d.Length;
                if (a.IsHuman)
                {
                    if (dist > PersonRadius || _people.Contains(a.Index)) continue;
                    bool own;
                    try { own = ReferenceEquals(a.Origin?.BattleCombatant, PartyBase.MainParty); } catch (Exception) { own = false; }
                    if (own) continue;
                    _people.Add(a.Index);
                    bool roadside = Happenings.Instance?.Of(a) != null;
                    // (12-02) soldiers of campaign parties apart from civilians: party traffic differs run to run (each a new campaign)
                    string occ = "", party = null;
                    bool war = false;
                    try
                    {
                        occ = (a.Character as CharacterObject)?.Occupation.ToString() ?? "";
                        if (a.Origin?.BattleCombatant is PartyBase pb && pb.IsMobile && pb.MobileParty != null)
                        {
                            MobileParty mp = pb.MobileParty;
                            war = mp.IsLordParty || mp.IsBandit || mp.IsGarrison;
                            party = mp.StringId;
                        }
                    }
                    catch (Exception) { }
                    bool soldier = !roadside && BoredomRules.IsSoldier(occ, war);
                    if (soldier && party != null) _parties.Add(party);
                    Note(t, pos, ridden, roadside ? "roadside" : soldier ? "soldier" : "person", $"{Clean(a.Name)} {dist:F0}m", record);
                }
                else if (a.RiderAgent == null && !_animals.Contains(a.Index) && dist > 1f && Vec2.DotProduct(d * (1f / dist), look) >= AnimalCos)
                {
                    _animals.Add(a.Index);
                    Note(t, pos, ridden, "animal", $"{Clean(a.Name)} {dist:F0}m", record);
                }
            }
            // R-157: the idle share of the people within 100 m, every 5 s (standing still, using nothing, not riding).
            if (++_idleEvery >= IdleSampleEvery)
            {
                _idleEvery = 0;
                int seen = 0, idle = 0;
                foreach (Agent a in _near)
                {
                    if (a == null || a == me || !a.IsActive() || !a.IsHuman || a.MountAgent != null) continue;
                    if ((a.Position.AsVec2 - pos).Length > IdleRadius) continue;
                    bool own;
                    try { own = ReferenceEquals(a.Origin?.BattleCombatant, PartyBase.MainParty); } catch (Exception) { own = false; }
                    if (own) continue;
                    seen++;
                    bool still = a.MovementVelocity.Length < 0.2f && a.CurrentlyUsedGameObject == null;
                    // (r144 12-02, D161) busy with a registered activity clip that is really playing (AliveBusy checks the action itself): not idle
                    if (still && Gameplay.Alive.AliveBusy.Is(a)) continue;
                    if (still) idle++;
                }
                _idle.Add(seen, idle);
                if (seen >= 3 && (float)idle / seen > _idleWorstShare) { _idleWorstShare = (float)idle / seen; _idleWorstAt = pos; _idleWorstSeen = seen; }
            }
            // An ambient sound starting.
            string playing = AmbientEmitters.Instance?.Playing;
            if (!string.IsNullOrEmpty(playing))
                foreach (string s in playing.Split(','))
                {
                    string n = s.Trim();
                    if (n.Length > 0 && _sounds.Add(n)) Note(t, pos, ridden, "sound", n, record);
                }
            // A rise crested.
            if (_crests.Feed(me.Position.z)) Note(t, pos, ridden, "crest", $"z {me.Position.z:F0}", record);
            // A settlement first seen.
            if (_places == null) Places(mission, pos, record);
            float eye = me.Position.z + 2.6f;
            for (int k = 0; k < SightsPerSample && _places.Count > 0; k++)
            {
                int i = _placeNext++ % _places.Count;
                Place p = _places[i];
                if (p.Seen || (p.At - pos).Length > SightRange) continue;
                for (int s = 0; s < SightSamples; s++)
                {
                    float f = (s + 1f) / (SightSamples + 1f);
                    _ground[s] = mission.Scene.GetTerrainHeight(pos + (p.At - pos) * f, true);
                }
                if (!BoredomRules.InSight(eye, p.Z + 8f, _ground)) continue;
                p.Seen = true;
                _places[i] = p;
                Note(t, pos, ridden, "sight", $"{p.Id} {(p.At - pos).Length:F0}m", record);
            }
        }

        private void Places(Mission mission, Vec2 pos, Action<string> record)
        {
            _places = new List<Place>();
            foreach (Settlement s in Settlement.All)
            {
                if (s == null || !(s.IsTown || s.IsCastle || s.IsVillage)) continue;
                Vec2 at = LivingWorld.MapToScene(s.GatePosition.ToVec2());
                if ((at - pos).Length > PlaceRange) continue;
                _places.Add(new Place { Id = s.StringId, At = at, Z = mission.Scene.GetTerrainHeight(at, true) });
                record($"  boredom: place {s.StringId} {at.x:F0} {at.y:F0}");
            }
        }

        private static string Clean(string name) => string.IsNullOrEmpty(name) ? "-" : name.Replace(' ', '_');

        private void Report(Action<string> record)
        {
            var times = new List<float>(_ev.Count);
            foreach (Ev e in _ev) times.Add(e.T);
            BoredomRules.GapStats g = BoredomRules.Gaps(times, _start, _last);
            var kinds = new SortedDictionary<string, int>();
            foreach (Ev e in _ev) kinds[e.Kind] = kinds.TryGetValue(e.Kind, out int c) ? c + 1 : 1;
            var parts = new List<string>();
            foreach (var kv in kinds) parts.Add($"{kv.Key} {kv.Value}");
            record($"  boredom: {_ev.Count} interesting things over {g.Ride:F0} s ({string.Join(", ", parts)}); gaps: longest {g.Longest:F0} s, " +
                   $"p90 {g.P90:F0} s, over {BoredomRules.Bar:F0} s: {g.Over} ({g.OverShare * 100f:F0}% of the ride)");
            foreach (BoredomRules.Gap gap in g.Gaps)
            {
                if (gap.Seconds <= BoredomRules.Bar) continue;
                Ev from = gap.After >= 0 ? _ev[gap.After] : default;
                string where = gap.After >= 0 ? $"{from.X:F0} {from.Y:F0} {from.Ridden:F0}" : $"{_startAt.x:F0} {_startAt.y:F0} 0";
                record($"  boredom: gap {gap.Seconds:F0} s from {gap.Start:F0} at {where} after {(gap.After >= 0 ? from.Kind : "the start")}");
            }
            // (12-02) the same gaps with no soldiers: the world's own life, whatever parties the campaign sent down the road
            var kindList = new List<string>(_ev.Count);
            foreach (Ev e in _ev) kindList.Add(e.Kind);
            BoredomRules.GapStats civ = BoredomRules.Gaps(BoredomRules.TimesWithout(times, kindList, "soldier"), _start, _last);
            record($"  boredom civilians: {_ev.Count - (kinds.TryGetValue("soldier", out int ns) ? ns : 0)} things without soldiers; gaps: longest {civ.Longest:F0} s, " +
                   $"p90 {civ.P90:F0} s, over {BoredomRules.Bar:F0} s: {civ.Over} ({civ.OverShare * 100f:F0}% of the ride); war parties met {_parties.Count}" +
                   (_parties.Count > 0 ? $" ({string.Join(", ", _parties)})" : ""));
            if (_errors > 0) record($"  boredom: {_errors} sample errors");
            record($"  idle: {_idle.Idle} of {_idle.Seen} people seen within {IdleRadius:F0} m stood idle ({_idle.Share * 100f:F0}%) over {_idle.Samples} samples" +
                   (_idleWorstShare >= 0f ? $"; worst {_idleWorstShare * 100f:F0}% of {_idleWorstSeen} at {_idleWorstAt.x:F0} {_idleWorstAt.y:F0}" : ""));
            ReportPopups(record);
        }

        /// <summary>R-157: the popups and menus shown on the ride (PopupCount).</summary>
        public static void ReportPopups(Action<string> record)
        {
            record($"  popups: {PopupCount.Seen.Count} popups or menus shown on the ride");
            foreach (string s in PopupCount.Seen) record($"    popup: {s}");
        }
    }
}
