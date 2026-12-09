using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Weather;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using static TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel;

namespace CalradiaWorldEngine.Gameplay.Audio
{
    /// <summary>
    /// R-149, life you hear from far off (far_sounds, 0; tools/design/FAR_SOUNDS.md; owner ambient-talk). Bells at the hours from towns, castles
    /// and village chapels, a forge's hammer by day, woodcutting from timber villages, dogs as the player comes near a village, a castle's call
    /// at the gate's opening and closing: native events only, from 300 to 800 m. The rules are FarSoundPlan's (offline tests); this logic feeds
    /// it the settlements and the player, and plays each sound at a stand-in point towards its source, nearer the further off it is, pushed
    /// back by a rise in the way. Once a second; at most two alive; none indoors, in a fight or at sea.
    /// </summary>
    public class FarSounds : MissionLogic
    {
        public const float Every = 1f;

        private readonly FarSoundPlan _plan = new FarSoundPlan();
        private readonly List<KeyValuePair<SoundEvent, float>> _alive = new List<KeyValuePair<SoundEvent, float>>(4);
        private readonly HashSet<string> _bad = new HashSet<string>();
        private readonly float[] _heights = new float[6];
        private readonly List<FarSource> _sources = new List<FarSource>(64);
        private float _timer = 4f, _reloadAt;
        private int _logged, _gateLogs;

        // Tests and the log.
        public int Played, Dropped;
        public readonly Dictionary<FarKind, int> PlayedBy = new Dictionary<FarKind, int>();
        public string LastPlayed = "";
        public FarWant Last;
        public float LastProxy, LastBlocked;
        public string Gate = "not run yet";
        public readonly CostMeter Cost = new CostMeter();

        public static FarSounds Instance => Mission.Current?.GetMissionBehavior<FarSounds>();
        public int SourceCount => _plan.SourceCount;
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        protected override void OnEndMission() => StopAll();

        public override void OnMissionTick(float dt)
        {
            Cost.Frame();
            if ((_timer -= dt) > 0f) return;
            _timer = Every;
            Cost.Begin();
            try { Update(); }
            catch (Exception e)
            {
                Log.Info($"far sounds: {e.GetType().Name}: {e.Message}");
                StopAll();
                _timer = 30f;
            }
            Cost.End();
            string line = Cost.Report("far sounds", Mission.CurrentTime);
            if (line != null) Log.Info(line);
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            MobileParty party = MobileParty.MainParty;
            string why = PlaceSoundGate.Reason(BattleSettings.FarSounds, me != null && me.IsActive(), party != null && Campaign.Current != null,
                Interiors.Interiors.IsInside, OpenWorldCampaignContext.InPlayerFight, party != null && party.IsCurrentlyAtSea);
            if (why != Gate && _gateLogs++ < 40) Log.Info($"far sounds: {(why == null ? "open" : "closed (" + why + ")")}");
            Gate = why;
            if (why != null) { StopAll(); return; }
            float now = Mission.CurrentTime;
            // The settlements' state (raided, besieged) is read again every game minute or so of play; positions never move.
            if (now >= _reloadAt) { Load(); _reloadAt = now + 60f; }
            Release(now);
            WeatherEvent w = WeatherEffects.EventAt(party.Position.ToVec2());
            var c = new FarContext { Hour = WorkCalendar.Hour, Wet = w == WeatherEvent.HeavyRain || w == WeatherEvent.Storm || w == WeatherEvent.Blizzard };
            Vec3 ear = me.Position + new Vec3(0f, 0f, 1.6f);
            if (!_plan.Next(ear.x, ear.y, c, now, _alive.Count, out FarWant want)) return;
            Play(want, ear, now);
        }

        /// <summary>The towns, castles and villages, as scene points with what they make.</summary>
        private void Load()
        {
            bool first = _plan.SourceCount == 0;
            _sources.Clear();
            foreach (Settlement s in Settlement.All)
            {
                if (!(s.IsTown || s.IsCastle || s.IsVillage)) continue;
                Vec2 at = LivingWorld.MapToScene(s.Position.ToVec2());
                string type = s.IsVillage ? s.Village?.VillageType?.StringId ?? "" : "";
                string makes = s.IsVillage ? s.Village?.VillageType?.PrimaryProduction?.StringId ?? "" : "";
                _sources.Add(new FarSource
                {
                    Id = s.StringId, X = at.x, Y = at.y, Town = s.IsTown, Castle = s.IsCastle, Village = s.IsVillage,
                    Smithy = type.IndexOf("iron", StringComparison.OrdinalIgnoreCase) >= 0 || makes == "iron" || makes == "tools",
                    Timber = type.IndexOf("lumber", StringComparison.OrdinalIgnoreCase) >= 0 || makes == "hardwood",
                    Ruined = s.IsUnderSiege || (s.IsVillage && s.Village != null && s.Village.VillageState != Village.VillageStates.Normal),
                });
            }
            if (first) { _plan.SetSources(_sources); Log.Info($"far sounds: {_sources.Count} towns, castles and villages"); }
            else _plan.UpdateRuined(_sources);
        }

        private void Play(FarWant want, Vec3 ear, float now)
        {
            if (_bad.Contains(want.Event)) return;
            var toward = new Vec2(want.Source.X - ear.x, want.Source.Y - ear.y);
            float d = toward.Length;
            if (d < 0.1f) return;
            toward = toward * (1f / d);
            // The ground along the way, at ear height: a rise in between muffles.
            Scene scene = Mission.Scene;
            for (int i = 0; i < _heights.Length; i++)
            {
                float f = i / (float)(_heights.Length - 1);
                Vec2 p = new Vec2(ear.x + toward.x * d * f, ear.y + toward.y * d * f);
                _heights[i] = i == 0 ? ear.z : scene.GetTerrainHeight(p, true) + (i == _heights.Length - 1 ? 8f : 0f);
            }
            float blocked = FarSoundTable.Blocked(_heights);
            float proxy = FarSoundTable.Muffled(want.Spec, FarSoundTable.Proxy(want.Spec, d), blocked);
            Vec2 pxy = new Vec2(ear.x + toward.x * proxy, ear.y + toward.y * proxy);
            var at = new Vec3(pxy.x, pxy.y, Math.Max(ear.z, scene.GetTerrainHeight(pxy, true) + 2f));
            SoundEvent e;
            try
            {
                e = SoundEvent.CreateEventFromString(want.Event, scene);
                if (e == null || !e.IsValid) { _bad.Add(want.Event); Dropped++; Log.Info($"far sounds: the engine has no {want.Event}"); return; }
                e.SetPosition(at);
                if (!e.Play()) { _bad.Add(want.Event); Dropped++; e.Release(); Log.Info($"far sounds: {want.Event} would not play"); return; }
            }
            catch (Exception ex)
            {
                _bad.Add(want.Event);
                Dropped++;
                Log.Info($"far sounds: {want.Event} failed: {ex.GetType().Name}: {ex.Message}");
                return;
            }
            _alive.Add(new KeyValuePair<SoundEvent, float>(e, now + want.Spec.Life));
            Played++;
            PlayedBy.TryGetValue(want.Spec.Kind, out int n);
            PlayedBy[want.Spec.Kind] = n + 1;
            Last = want; LastProxy = proxy; LastBlocked = blocked;
            LastPlayed = want.Spec.Kind + "@" + want.Source.Id;
            if (_logged++ < 80)
                Log.Info($"far sounds: {want.Spec.Kind} from {want.Source.Id}, {d:F0} m (stand-in {proxy:F0} m, rise {blocked:F1} m) at {WorkCalendar.Hour:F2}h: {want.Event}");
        }

        private void Release(float now)
        {
            for (int i = _alive.Count - 1; i >= 0; i--)
            {
                if (now < _alive[i].Value) continue;
                try { _alive[i].Key.Stop(); _alive[i].Key.Release(); } catch (Exception) { }
                _alive.RemoveAt(i);
            }
        }

        private void StopAll()
        {
            foreach (var kv in _alive) { try { kv.Key.Stop(); kv.Key.Release(); } catch (Exception) { } }
            _alive.Clear();
        }
    }
}
