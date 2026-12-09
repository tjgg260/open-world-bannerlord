using System;
using System.Collections.Generic;
using System.Linq;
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
    /// Positional sound of the country (WISHLIST_SOCIETY_WAR 11e; battle_settings ambient_emitters). The world scene has the
    /// settlements' baked emitters but nothing for the open country, so out of doors (not in a settlement, an interior or a fight)
    /// a few looping 3D events of the game's own mission ambience are kept near the player, by what the ground is: the sea's surf
    /// and gulls at a shore, a river's water, a lake's waves and birds, the forest's birds by day and crickets by night, the
    /// plain's distant birds and crickets, the desert's arid birds and wind, the mountains' and snow's wind. The event names are
    /// those the game's own scenes and prefabs use (Native/Sounds MasterBank strings, and the prefab XML: event:/mission/ambient/
    /// detail/...). At most <see cref="Max"/> are alive; each sits 25-110 m off (at the water for water sounds) and is renewed when the
    /// player has moved 150 m from it; rain mutes the birds. An event the engine does not know is dropped for the session.
    /// </summary>
    public class AmbientEmitters : MissionLogic
    {
        public const int Max = 4;
        public const float Every = 3f, Renew = 150f;
        private const string Root = "event:/mission/ambient/detail/";

        private sealed class Loop
        {
            public string Name;
            public SoundEvent Event;
            public Vec3 At;
        }

        private readonly List<Loop> _loops = new List<Loop>();
        private readonly HashSet<string> _bad = new HashSet<string>();
        private float _timer = 4f;
        private int _salt;

        public static AmbientEmitters Instance => Mission.Current?.GetMissionBehavior<AmbientEmitters>();
        public int Alive => _loops.Count;
        public string Playing => string.Join(", ", _loops.Select(l => l.Name.Substring(Root.Length)));
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        protected override void OnEndMission() => StopAll();

        public override void OnMissionTick(float dt)
        {
            if ((_timer -= dt) > 0f) return;
            _timer = Every;
            try { Update(); }
            catch (Exception e)
            {
                Log.Info($"ambient emitters: {e.GetType().Name}: {e.Message}");
                StopAll();
                _timer = 30f;
            }
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            MobileParty party = MobileParty.MainParty;
            bool out_ = BattleSettings.AmbientEmitters && me != null && me.IsActive() && party != null && Campaign.Current != null &&
                        !Interiors.Interiors.IsInside && party.CurrentSettlement == null && !OpenWorldCampaignContext.InPlayerFight && !party.IsCurrentlyAtSea &&
                        Settlements.SettlementPresence.Instance?.Inside == null;
            if (!out_) { StopAll(); return; }
            Vec2 here = me.Position.AsVec2;
            // The sounds this ground asks for.
            var want = new List<(string Event, bool AtWater)>();
            TerrainType terrain = Campaign.Current.MapSceneWrapper.GetFaceTerrainType(party.CurrentNavigationFace);
            bool dark = Darkness.IsDark;
            WeatherEvent w = WeatherEffects.EventAt(party.Position.ToVec2());
            bool wet = w == WeatherEvent.HeavyRain || w == WeatherEvent.Storm || w == WeatherEvent.Blizzard;
            bool seaShore = Water(here, true, out Vec3 seaAt), freshShore = Water(here, false, out Vec3 freshAt);
            if (seaShore) { want.Add((Root + "waves_big", true)); if (!dark && !wet) want.Add((Root + "birds_coastal", false)); }
            if (freshShore) want.Add((Root + (_salt % 2 == 0 ? "river_01" : "river_02"), true));
            switch (terrain)
            {
                case TerrainType.Forest:
                    want.Add((dark ? Root + "crickets_warm" : Root + "birds_forest", false));
                    if (!wet) want.Add((Root + "trees_deciduous", false));
                    break;
                case TerrainType.Plain:
                case TerrainType.Steppe:
                    want.Add((dark ? Root + "crickets_warm" : Root + "distant_birds", false));
                    if (wet) want.Add((Root + "wind_howl", false));
                    break;
                case TerrainType.Desert:
                    want.Add((dark ? Root + "wind_howl" : Root + "birds_arid", false));
                    break;
                case TerrainType.Mountain:
                case TerrainType.Snow:
                    want.Add((Root + "wind_howl", false));
                    break;
                case TerrainType.Water:
                case TerrainType.Lake:
                    want.Add((Root + "waves_lake", true));
                    if (!dark && !wet) want.Add((Root + "birds_lake", false));
                    break;
                default:
                    break;
            }
            if (BattleSettings.AmbientBaseLayer && !wet && (terrain == TerrainType.Plain || terrain == TerrainType.Steppe || terrain == TerrainType.Forest)) want.Add((Root + "vegetation", false));   // R-94: never dead air
            if (wet) want.RemoveAll(x => x.Event.Contains("birds") || x.Event.Contains("crickets"));
            want = want.Where(x => !_bad.Contains(x.Event)).Distinct().Take(Max).ToList();
            // Those no longer wanted, or left far behind, stop.
            foreach (Loop l in _loops.ToList())
            {
                if (!want.Any(x => x.Event == l.Name) || (l.At.AsVec2 - here).Length > Renew) Stop(l);
            }
            foreach (var x in want)
            {
                if (_loops.Any(l => l.Name == x.Event) || _loops.Count >= Max) continue;
                Vec3 at;
                if (x.AtWater) at = x.Event.Contains("waves_big") ? seaAt : x.Event.Contains("waves_lake") ? (freshShore ? freshAt : new Vec3(here.x, here.y, me.Position.z)) : freshAt;
                else
                {
                    // Round the player at 25-70 m, a bearing that stays for the same place (the salt).
                    double a = ((int)(here.x / 120f) * 31 + (int)(here.y / 120f) * 17 + x.Event.Length * 7) % 360 * Math.PI / 180.0;
                    float r = 25f + (x.Event.Length % 5) * 10f;
                    Vec2 p = here + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                    at = new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true) + 1.5f);
                }
                Start(x.Event, at);
            }
        }

        /// <summary>Water within 130 m, sea (at the scene's water level) or fresh; its nearest point.</summary>
        private bool Water(Vec2 here, bool sea, out Vec3 at)
        {
            at = Vec3.Invalid;
            float seaLevel = Mission.Scene.GetWaterLevel();
            foreach (float r in new[] { 25f, 60f, 110f })
            {
                for (int k = 0; k < 8; k++)
                {
                    float ang = k * (float)Math.PI / 4f;
                    Vec2 p = here + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * r;
                    // (campaign land under the sea -- the dry-land table or the water field's DRY -- holds no water to hear)
                    if (Naval.WorldWater.SeaLevelAt(Mission.Scene, p) <= -1000f) continue;
                    float level = Mission.Scene.GetWaterLevelAtPosition(p, true, true);
                    float ground = Mission.Scene.GetTerrainHeight(p, true);
                    if (!(level > -1000f) || level < ground + 0.3f) continue;
                    bool isSea = Math.Abs(level - seaLevel) < 0.6f;
                    if (isSea != sea) continue;
                    at = new Vec3(p.x, p.y, level + 1f);
                    return true;
                }
            }
            return false;
        }

        private void Start(string name, Vec3 at)
        {
            try
            {
                SoundEvent e = SoundEvent.CreateEventFromString(name, Mission.Scene);
                if (e == null || !e.IsValid) { _bad.Add(name); Log.Info($"ambient emitters: the engine has no {name}"); return; }
                e.SetPosition(at);
                if (!e.Play()) { _bad.Add(name); e.Release(); Log.Info($"ambient emitters: {name} would not play"); return; }
                _loops.Add(new Loop { Name = name, Event = e, At = at });
                _salt++;
                Log.Info($"ambient emitters: {name.Substring(Root.Length)} at ({at.x:F0},{at.y:F0}), {_loops.Count} alive");
            }
            catch (Exception ex)
            {
                _bad.Add(name);
                Log.Info($"ambient emitters: {name} failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private void Stop(Loop l)
        {
            try { l.Event?.Stop(); l.Event?.Release(); } catch (Exception) { }
            _loops.Remove(l);
        }

        private void StopAll()
        {
            foreach (Loop l in _loops.ToList()) Stop(l);
        }
    }
}
