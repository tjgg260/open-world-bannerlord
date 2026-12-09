using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Audio
{
    // R-149, life you hear from far off (far_sounds; tools/design/FAR_SOUNDS.md; owner ambient-talk). The rules, with no game types, so the offline
    // tests compile this file as it is. FarSounds (the mission logic) feeds it the settlements and the player and plays what it decides.
    //
    // The player moment: "Over the rise I hear a bell and a smith's hammer before I see the village; dogs bark as I come close; at dusk the castle's
    // bell calls the gate shut."
    //
    // A native 3D event fades out over its own short range (tens of metres), so a source 600 m off placed where it is would be silent. Each sound
    // is played at a stand-in point on the line from the player towards the source: the true distance squeezed into the event's own range
    // (Proxy), so it comes from the right way and grows louder as the player nears. A rise between the two pushes the stand-in further
    // (Muffled): heard less over a hill, as it should be.

    public enum FarKind { Bell, Forge, Woodcut, Dogs, GateCall }

    /// <summary>One kind of far sound: the native events it uses, when and how far it is heard.</summary>
    public sealed class FarSoundSpec
    {
        public FarKind Kind;
        public string[] Events;
        /// <summary>The metres within which it is heard at all.</summary>
        public float Reach;
        /// <summary>The furthest stand-in distance (the event's own audible edge, a little inside it).</summary>
        public float ProxyFar;
        /// <summary>Hours of the day it works (From &gt; To wraps midnight). Rung kinds (bells, the gate) use RingHours instead.</summary>
        public float FromHour, ToHour;
        /// <summary>Bells and the gate: the clock hours it sounds at, once each.</summary>
        public float[] RingHours;
        /// <summary>Worked sounds: seconds between two from one source.</summary>
        public float MinGap, MaxGap;
        /// <summary>Seconds a played event is kept before release.</summary>
        public float Life;
        public bool NotWet;

        public bool Rung => RingHours != null;
        public bool HourFits(float hour) => FromHour <= ToHour ? hour >= FromHour && hour < ToHour : hour >= FromHour || hour < ToHour;
    }

    /// <summary>A settlement as the far sounds see it (scene metres).</summary>
    public struct FarSource
    {
        public string Id;
        public float X, Y;
        public bool Town, Castle, Village;
        /// <summary>A village whose work is iron or tools: a forge.</summary>
        public bool Smithy;
        /// <summary>A village whose work is timber: woodcutting in the day.</summary>
        public bool Timber;
        /// <summary>Raided, burned or under siege: no bells, no work, no dogs at ease.</summary>
        public bool Ruined;
    }

    public struct FarContext
    {
        public float Hour;
        public bool Wet;
    }

    /// <summary>A far sound to play now.</summary>
    public struct FarWant
    {
        public FarSource Source;
        public FarSoundSpec Spec;
        public string Event;
        public float Distance;
    }

    public static class FarSoundTable
    {
        private const string Detail = "event:/mission/ambient/detail/";
        private const string Foley = "event:/mission/movement/foley/";

        /// <summary>Matins (6), noon (12), vespers (18).</summary>
        public static readonly float[] BellHours = { 6f, 12f, 18f };
        /// <summary>The gate opens at dawn and shuts at dusk. R-146 (realistic sieges, gates close) may own these hours later; it shares the bell.</summary>
        public static readonly float[] GateHours = { 6f, 20f };

        public static readonly FarSoundSpec Bell = new FarSoundSpec
        {
            Kind = FarKind.Bell, Events = new[] { Detail + "distant_bells" }, Reach = 800f, ProxyFar = 70f, RingHours = BellHours, Life = 25f,
        };
        public static readonly FarSoundSpec Forge = new FarSoundSpec
        {
            Kind = FarKind.Forge,
            Events = new[] { Foley + "blacksmith/01", Foley + "blacksmith/02", Foley + "blacksmith/03", Foley + "blacksmith/04", Foley + "blacksmith/05" },
            Reach = 400f, ProxyFar = 35f, FromHour = 7f, ToHour = 18f, MinGap = 5f, MaxGap = 14f, Life = 6f,
        };
        public static readonly FarSoundSpec Woodcut = new FarSoundSpec
        {
            Kind = FarKind.Woodcut, Events = new[] { Foley + "villager/villager_lumberjack", Foley + "shipyard_worker/villager_sawing" },
            Reach = 350f, ProxyFar = 30f, FromHour = 7f, ToHour = 17f, MinGap = 6f, MaxGap = 16f, Life = 6f, NotWet = true,
        };
        public static readonly FarSoundSpec Dogs = new FarSoundSpec
        {
            Kind = FarKind.Dogs, Events = new[] { "event:/mission/ambient/shybient/distant_dogs" }, Reach = 300f, ProxyFar = 45f, FromHour = 0f, ToHour = 24f, Life = 12f,
        };
        public static readonly FarSoundSpec GateCall = new FarSoundSpec
        {
            Kind = FarKind.GateCall, Events = new[] { Detail + "warning_bells" }, Reach = 700f, ProxyFar = 70f, RingHours = GateHours, Life = 20f,
        };

        public static readonly FarSoundSpec[] All = { Bell, Forge, Woodcut, Dogs, GateCall };

        /// <summary>The kinds a source makes. Towns: bells, forge, the gate. Castles: bells, the gate. Villages: dogs, and a forge or woodcutting by
        /// their work, and a bell at one village in two (a chapel; by a hash of its id). Nothing while ruined but the dogs.</summary>
        public static bool Makes(FarSource s, FarKind k)
        {
            if (s.Ruined) return k == FarKind.Dogs && s.Village;
            switch (k)
            {
                case FarKind.Bell: return s.Town || s.Castle || (s.Village && PlaceSoundTable.Hash(s.Id + "|chapel") % 2u == 0u);
                case FarKind.Forge: return s.Town || (s.Village && s.Smithy);
                case FarKind.Woodcut: return s.Village && s.Timber;
                case FarKind.Dogs: return s.Village;
                case FarKind.GateCall: return s.Town || s.Castle;
            }
            return false;
        }

        /// <summary>Whether a clock hour in (prev, now] crosses one of the ring hours (wrapping midnight). The first tick (prev NaN) crosses none.</summary>
        public static bool Crossed(float prev, float now, float[] hours, out float hour)
        {
            hour = float.NaN;
            if (float.IsNaN(prev) || prev == now) return false;
            foreach (float h in hours)
            {
                bool hit = prev < now ? (h > prev && h <= now) : (h > prev || h <= now);
                if (hit) { hour = h; return true; }
            }
            return false;
        }

        /// <summary>The stand-in distance for a true distance: unchanged up close, then the rest of the reach squeezed into [Near, ProxyFar].</summary>
        public static float Proxy(FarSoundSpec s, float d)
        {
            const float Near = 20f;
            if (d <= Near) return d;
            if (d >= s.Reach) return s.ProxyFar;
            return Near + (d - Near) * (s.ProxyFar - Near) / (s.Reach - Near);
        }

        /// <summary>
        /// How far the ground between player and source rises above the straight line (metres, 0 = open). <paramref name="heights"/> are the
        /// ground heights sampled evenly along the way, the first at the player's ear, the last at the source (both already at ear height).
        /// </summary>
        public static float Blocked(IList<float> heights)
        {
            int n = heights.Count;
            if (n < 3) return 0f;
            float a = heights[0], b = heights[n - 1], worst = 0f;
            for (int i = 1; i < n - 1; i++)
            {
                float line = a + (b - a) * i / (n - 1);
                float over = heights[i] - line;
                if (over > worst) worst = over;
            }
            return worst;
        }

        /// <summary>A rise in the way muffles: a stand-in half as far again for a rise of 10 m or more, a little for less. Never past the event's edge
        /// by more than a quarter, so a bell over a hill is faint, not gone.</summary>
        public static float Muffled(FarSoundSpec s, float proxy, float blocked)
        {
            if (blocked <= 1f) return proxy;
            float f = 1f + 0.5f * Math.Min(1f, blocked / 10f);
            return Math.Min(proxy * f, s.ProxyFar * 1.25f);
        }
    }

    /// <summary>
    /// Which far sound to play next. The sources are given once a world; a call every second allocates nothing. Rung kinds (bells, the gate)
    /// sound once per ring hour at the nearest source in reach, a source's own few seconds' delay after the hour (by its id) so two towns are
    /// not in step. Worked kinds (the forge, woodcutting) come from the nearest working source, each its own gap. Dogs bark once as the player
    /// comes within reach of a village, and again only after the player has left it (beyond reach x 1.6). At most <see cref="MaxAlive"/> at
    /// once and one new sound every <see cref="Gap"/> seconds, bells excepted (a bell is never held back by a hammer).
    /// </summary>
    public sealed class FarSoundPlan
    {
        public const int MaxAlive = 2;
        public const float Gap = 4f;
        public const float DogsRearm = 1.6f;

        private readonly Random _rng;
        private FarSource[] _sources = new FarSource[0];
        private float[] _forgeNext = new float[0], _woodNext = new float[0];
        private bool[] _dogsArmed = new bool[0];
        private float _prevHour = float.NaN, _last = -100f;
        // A ring waiting for its delay: the spec, the source index, when.
        private FarSoundSpec _ringSpec;
        private int _ringAt = -1;
        private float _ringWhen;

        private static readonly FarSoundSpec[] Rungs = { FarSoundTable.GateCall, FarSoundTable.Bell };

        public FarSoundPlan(int seed = 149) { _rng = new Random(seed); }

        public int SourceCount => _sources.Length;

        public void SetSources(IList<FarSource> sources)
        {
            _sources = new FarSource[sources.Count];
            for (int i = 0; i < sources.Count; i++) _sources[i] = sources[i];
            _forgeNext = new float[_sources.Length];
            _woodNext = new float[_sources.Length];
            _dogsArmed = new bool[_sources.Length];
            for (int i = 0; i < _sources.Length; i++) { _forgeNext[i] = float.NaN; _woodNext[i] = float.NaN; _dogsArmed[i] = true; }
            _prevHour = float.NaN;
            _ringAt = -1;
        }

        /// <summary>The same sources again with their state now (raided, besieged), keeping every timer. A list of another length is taken whole.</summary>
        public void UpdateRuined(IList<FarSource> sources)
        {
            if (sources.Count != _sources.Length) { SetSources(sources); return; }
            for (int i = 0; i < _sources.Length; i++)
                if (sources[i].Id == _sources[i].Id) _sources[i].Ruined = sources[i].Ruined;
        }

        /// <summary>A source's delay after the hour, 0-30 s, fixed by its id.</summary>
        public static float RingDelay(string id) => PlaceSoundTable.Hash(id + "|ring") % 31u;

        private int Nearest(FarSoundSpec spec, float px, float py, out float best)
        {
            best = float.MaxValue;
            int at = -1;
            for (int i = 0; i < _sources.Length; i++)
            {
                if (!FarSoundTable.Makes(_sources[i], spec.Kind)) continue;
                float d = D(_sources[i], px, py);
                if (d <= spec.Reach && d < best) { best = d; at = i; }
            }
            return at;
        }

        public static float D(FarSource s, float px, float py)
        {
            float dx = s.X - px, dy = s.Y - py;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private FarWant Want(int i, FarSoundSpec spec, float d)
        {
            string ev = spec.Events.Length == 1 ? spec.Events[0] : spec.Events[_rng.Next(spec.Events.Length)];
            return new FarWant { Source = _sources[i], Spec = spec, Event = ev, Distance = d };
        }

        /// <summary>The next far sound at <paramref name="now"/> (seconds of play) with <paramref name="alive"/> already sounding, or false.</summary>
        public bool Next(float px, float py, FarContext c, float now, int alive, out FarWant want)
        {
            want = default(FarWant);
            // Rings: the hour crossed arms the nearest source in reach; it sounds after its own delay.
            float prev = _prevHour;
            _prevHour = c.Hour;
            // The gate first: at dawn, when both fall on one hour, the gate's call is the one heard.
            foreach (FarSoundSpec rung in Rungs)
            {
                if (_ringAt >= 0) break;
                if (!FarSoundTable.Crossed(prev, c.Hour, rung.RingHours, out _)) continue;
                int at = Nearest(rung, px, py, out _);
                if (at < 0) continue;
                _ringSpec = rung; _ringAt = at; _ringWhen = now + RingDelay(_sources[at].Id);
            }
            if (_ringAt >= 0 && now >= _ringWhen)
            {
                int at = _ringAt;
                _ringAt = -1;
                float d = D(_sources[at], px, py);
                if (d <= _ringSpec.Reach * 1.2f && alive < MaxAlive + 1)
                {
                    want = Want(at, _ringSpec, d);
                    _last = now;
                    return true;
                }
            }
            // Dogs re-arm once the player has gone well away; bark once as the player comes in.
            for (int i = 0; i < _sources.Length; i++)
            {
                if (_dogsArmed[i] || !FarSoundTable.Makes(_sources[i], FarKind.Dogs)) continue;
                if (D(_sources[i], px, py) > FarSoundTable.Dogs.Reach * DogsRearm) _dogsArmed[i] = true;
            }
            if (alive >= MaxAlive || now - _last < Gap) return false;
            {
                int at = -1;
                float best = float.MaxValue;
                for (int i = 0; i < _sources.Length; i++)
                {
                    if (!_dogsArmed[i] || !FarSoundTable.Makes(_sources[i], FarKind.Dogs)) continue;
                    float d = D(_sources[i], px, py);
                    if (d <= FarSoundTable.Dogs.Reach && d < best) { best = d; at = i; }
                }
                if (at >= 0)
                {
                    _dogsArmed[at] = false;
                    want = Want(at, FarSoundTable.Dogs, best);
                    _last = now;
                    return true;
                }
            }
            // Work: the nearest forge or woodcutting due.
            if (Worked(FarSoundTable.Forge, _forgeNext, px, py, c, now, out want)) return true;
            if (Worked(FarSoundTable.Woodcut, _woodNext, px, py, c, now, out want)) return true;
            return false;
        }

        private bool Worked(FarSoundSpec spec, float[] next, float px, float py, FarContext c, float now, out FarWant want)
        {
            want = default(FarWant);
            if (!spec.HourFits(c.Hour) || (spec.NotWet && c.Wet)) return false;
            int at = Nearest(spec, px, py, out float d);
            if (at < 0) return false;
            if (float.IsNaN(next[at])) { next[at] = now + (float)(_rng.NextDouble() * spec.MaxGap); return false; }
            if (now < next[at]) return false;
            next[at] = now + spec.MinGap + (float)(_rng.NextDouble() * (spec.MaxGap - spec.MinGap));
            want = Want(at, spec, d);
            _last = now;
            return true;
        }
    }
}
