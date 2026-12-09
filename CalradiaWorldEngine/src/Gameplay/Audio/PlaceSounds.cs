using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Weather;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using static TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel;

namespace CalradiaWorldEngine.Gameplay.Audio
{
    /// <summary>
    /// The sound of the land's own places (R-94, the valley's "no silence" pillar; tools/design/VALLEY_SOUND_TALK.md; battle_settings place_sounds and
    /// place_sounds_flocks, both 0). The land places table (land_places_&lt;world&gt;.tsv, the one LandMeetings reads) lists the valley's inns and alehouses,
    /// mills and windmills, farms, hamlets and deserted holdings; none of the code that reads it made a sound, and R-116's zone loops leave villages and
    /// places to a layer of their own. This is that layer, native events only (PlaceSoundTable): loops near a mill, an inn, a hive; accents (a hen, a dog,
    /// a crow) at the nearest farms. The rules are PlaceSoundPlan's (offline tests); this logic feeds it the places, the player and the hour, season,
    /// rain and dark, and plays what it says. Every 2 s; at most 3 loops and 2 accents alive; none indoors, in a fight or at sea. An event the engine does
    /// not know is dropped for the session (as AmbientEmitters does).
    /// </summary>
    public class PlaceSounds : MissionLogic
    {
        public const float Every = 2f, AccentLife = 14f;
        public const int MaxAccentsAlive = 2;

        private sealed class Loop
        {
            public string Key, Name;
            public SoundEvent Event;
            public Vec3 At;
        }

        private readonly Dictionary<string, Loop> _loops = new Dictionary<string, Loop>();
        private readonly List<KeyValuePair<SoundEvent, float>> _accents = new List<KeyValuePair<SoundEvent, float>>();
        private readonly HashSet<string> _bad = new HashSet<string>();
        private readonly List<PlaceWant> _wants = new List<PlaceWant>(8);
        private readonly HashSet<string> _wantKeys = new HashSet<string>();
        private readonly List<string> _stale = new List<string>(4);
        private readonly PlaceSoundPlan _plan = new PlaceSoundPlan();
        private string _loadedFor;
        private float _timer = 5f;
        private int _logged;

        // Tests and the log.
        public int LoopsStarted, AccentsPlayed, FlockBleats, Dropped;
        public readonly Dictionary<string, int> PlayedBy = new Dictionary<string, int>();
        public string LastPlayed = "";
        /// <summary>Why the sounds are closed now (null: open), see PlaceSoundGate.</summary>
        public string Gate = "not run yet";
        private int _gateLogs;

        public static PlaceSounds Instance => Mission.Current?.GetMissionBehavior<PlaceSounds>();
        public int LoopsAlive => _loops.Count;
        public int PlacesWithSound => _plan.Sounding;
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        protected override void OnEndMission() => StopAll();

        public readonly CostMeter Cost = new CostMeter();

        public override void OnMissionTick(float dt)
        {
            Cost.Frame();
            if ((_timer -= dt) > 0f) return;
            _timer = Every;
            Cost.Begin();
            try { Update(); }
            catch (Exception e)
            {
                Log.Info($"place sounds: {e.GetType().Name}: {e.Message}");
                StopAll();
                _timer = 30f;
            }
            Cost.End();
            string line = Cost.Report("place sounds", Mission.CurrentTime);
            if (line != null) Log.Info(line);
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            MobileParty party = MobileParty.MainParty;
            bool on = BattleSettings.PlaceSounds || BattleSettings.PlaceSoundsFlocks;
            string why = PlaceSoundGate.Reason(on, me != null && me.IsActive(), party != null && Campaign.Current != null, Interiors.Interiors.IsInside, OpenWorldCampaignContext.InPlayerFight, party != null && party.IsCurrentlyAtSea);
            if (why != Gate && _gateLogs++ < 40) Log.Info($"place sounds: {(why == null ? "open" : "closed (" + why + ")")}");
            Gate = why;
            if (why != null) { StopAll(); return; }
            EnsureLoaded();
            float now = Mission.CurrentTime;
            float px = me.Position.x, py = me.Position.y;
            WeatherEvent w = WeatherEffects.EventAt(party.Position.ToVec2());
            CampaignTime.Seasons season = WorkCalendar.Season;
            var c = new SoundContext
            {
                Hour = WorkCalendar.Hour,
                Warm = season == CampaignTime.Seasons.Spring || season == CampaignTime.Seasons.Summer,
                Wet = w == WeatherEvent.HeavyRain || w == WeatherEvent.Storm || w == WeatherEvent.Blizzard,
                Dark = Darkness.IsDark,
            };
            ReleaseAccents(now);
            if (BattleSettings.PlaceSounds)
            {
                _plan.Loops(px, py, c, _loops.Keys, _wants);
                _wantKeys.Clear();
                foreach (PlaceWant want in _wants) _wantKeys.Add(want.Key);
                _stale.Clear();
                foreach (string k in _loops.Keys) if (!_wantKeys.Contains(k)) _stale.Add(k);
                foreach (string k in _stale) StopLoop(k);
                foreach (PlaceWant want in _wants) if (!_loops.ContainsKey(want.Key)) StartLoop(want);
                if (_accents.Count < MaxAccentsAlive && _plan.NextAccent(px, py, c, now, out PlaceWant accent)) PlayAccent(accent);
            }
            else if (_loops.Count > 0) StopAll();
            if (BattleSettings.PlaceSoundsFlocks && _accents.Count < MaxAccentsAlive) Flocks(px, py, c, now);
        }

        /// <summary>The land places table of this world, read once (and again if the world changes).</summary>
        private void EnsureLoaded()
        {
            string scene = LivingWorld.Scene;
            if (scene == _loadedFor) return;
            _loadedFor = scene;
            List<SoundPlace> places = ValleyPlaces.Get();
            _plan.SetPlaces(places);
            Log.Info($"place sounds: {places.Count} places in {scene}, {_plan.Sounding} of them with a sound");
        }

        private SoundEvent Make(string name, Vec3 at)
        {
            if (_bad.Contains(name)) return null;
            try
            {
                SoundEvent e = SoundEvent.CreateEventFromString(name, Mission.Scene);
                if (e == null || !e.IsValid) { _bad.Add(name); Dropped++; Log.Info($"place sounds: the engine has no {name}"); return null; }
                e.SetPosition(at);
                if (!e.Play()) { _bad.Add(name); Dropped++; e.Release(); Log.Info($"place sounds: {name} would not play"); return null; }
                return e;
            }
            catch (Exception ex)
            {
                _bad.Add(name);
                Dropped++;
                Log.Info($"place sounds: {name} failed: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        private Vec3 At(SoundPlace p) => new Vec3(p.X, p.Y, Mission.Scene.GetTerrainHeight(new Vec2(p.X, p.Y), true) + 1.5f);

        private void Count(string id)
        {
            PlayedBy.TryGetValue(id, out int n);
            PlayedBy[id] = n + 1;
            LastPlayed = id;
        }

        private void StartLoop(PlaceWant want)
        {
            Vec3 at = At(want.Place);
            SoundEvent e = Make(want.Spec.Event, at);
            if (e == null) return;
            _loops[want.Key] = new Loop { Key = want.Key, Name = want.Spec.Event, Event = e, At = at };
            LoopsStarted++;
            Count(want.Spec.Id);
            if (_logged++ < 60) Log.Info($"place sounds: {want.Spec.Id} loop at {want.Place.Id} ({want.Place.X:F0},{want.Place.Y:F0}), {want.Distance:F0} m; {_loops.Count} alive");
        }

        private void StopLoop(string key)
        {
            if (!_loops.TryGetValue(key, out Loop l)) return;
            try { l.Event?.Stop(); l.Event?.Release(); } catch (Exception) { }
            _loops.Remove(key);
        }

        private void PlayAccent(PlaceWant want)
        {
            SoundEvent e = Make(want.Spec.Event, At(want.Place));
            if (e == null) return;
            _accents.Add(new KeyValuePair<SoundEvent, float>(e, Mission.CurrentTime + AccentLife));
            AccentsPlayed++;
            Count(want.Spec.Id);
            if (_logged++ < 60) Log.Info($"place sounds: {want.Spec.Id} at {want.Place.Id}, {want.Distance:F0} m");
        }

        private void ReleaseAccents(float now)
        {
            for (int i = _accents.Count - 1; i >= 0; i--)
            {
                if (now < _accents[i].Value) continue;
                try { _accents[i].Key.Stop(); _accents[i].Key.Release(); } catch (Exception) { }
                _accents.RemoveAt(i);
            }
        }

        /// <summary>The flocks the shepherds have out (WorkLife): a bleat now and then from the middle of the flock, when it is near.</summary>
        private void Flocks(float px, float py, SoundContext c, float now)
        {
            WorkLife life = WorkLife.Instance;
            if (life == null) return;
            foreach (WorkLife.Place p in life.Places)
            {
                if (p.Herd == null || p.Herd.Flock.Count == 0) continue;
                float sx = 0f, sy = 0f, sz = 0f;
                int n = 0;
                foreach (Agent s in p.Herd.Flock)
                {
                    if (s == null || !s.IsActive()) continue;
                    sx += s.Position.x; sy += s.Position.y; sz += s.Position.z; n++;
                }
                if (n == 0) continue;
                var centre = new Vec3(sx / n, sy / n, sz / n + 0.6f);
                float d = (float)Math.Sqrt((centre.x - px) * (centre.x - px) + (centre.y - py) * (centre.y - py));
                if (!_plan.FlockDue(p.Id ?? p.Settlement?.StringId ?? "flock", d, c, now)) continue;
                SoundEvent e = Make(PlaceSoundTable.Flock.Event, centre);
                if (e == null) return;
                _accents.Add(new KeyValuePair<SoundEvent, float>(e, now + AccentLife));
                FlockBleats++;
                Count("flock:sheep/idle");
                if (_logged++ < 60) Log.Info($"place sounds: a flock of {n} bleats, {d:F0} m");
                return;
            }
        }

        private void StopAll()
        {
            _stale.Clear();
            foreach (string k in _loops.Keys) _stale.Add(k);
            foreach (string k in _stale) StopLoop(k);
            foreach (var a in _accents) { try { a.Key.Stop(); a.Key.Release(); } catch (Exception) { } }
            _accents.Clear();
        }
    }
}
