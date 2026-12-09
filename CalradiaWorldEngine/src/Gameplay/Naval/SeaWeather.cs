using System;
using NavalDLC;
using NavalDLC.Map;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// War Sails' storms felt on the water (battle_settings naval_sea_weather). The campaign already has them
    /// (NavalDLCManager.StormManager: storms that move over the sea, with an effect radius and an intensity; the campaign
    /// side -- hull wear, speed -- is War Sails' own). Here, where the player is inside one, the sea rises and the wind
    /// freshens with how deep in and how strong it is: the water strength (the swell the hulls ride and the renderer
    /// draws) eases from the calm toward <see cref="StormStrength"/>, and the scene wind the sails read toward
    /// <see cref="StormWind"/> times the calm wind. Out of the storm both ease back. Not on a river (RiverShips keeps its
    /// calm water there).
    /// </summary>
    public class SeaWeather : MissionLogic
    {
        public const float StormStrength = 3.0f, StormWind = 2.2f;

        private float _next, _calmStrength = -1f, _now, _was;
        private Vec2 _calmWind;
        private bool _inStorm;

        public float Storminess => _now;
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.NavalSeaWeather || Campaign.Current == null || Mission.CurrentTime < _next) return;
            _next = Mission.CurrentTime + 2f;
            try { Tick(); }
            catch (Exception e)
            {
                Log.Info($"sea weather: {e.GetType().Name}: {e.Message}");
                _next = Mission.CurrentTime + 30f;
            }
        }

        private void Tick()
        {
            Scene scene = Mission.Scene;
            if (RiverShips.Instance?.OnRiver == true) return;
            if (_calmStrength < 0f)
            {
                // The calm as NavalWorldLogic set it (the campaign's wind), taken once the world has started.
                if (Mission.CurrentTime < 5f) return;
                _calmStrength = scene.GetWaterStrength();
                _calmWind = scene.GetGlobalWindVelocity();
            }
            float want = 0f;
            Vec2 at = MobileParty.MainParty?.Position.ToVec2() ?? Vec2.Invalid;
            var storms = NavalDLCManager.Instance?.StormManager?.SpawnedStorms;
            if (storms != null && at.IsValid)
            {
                foreach (Storm s in storms)
                {
                    if (s == null || !s.IsActive) continue;
                    float r = s.EffectRadius;
                    if (r <= 0f) continue;
                    float d = (s.CurrentPosition - at).Length;
                    if (d >= r) continue;
                    want = Math.Max(want, s.Intensity * MBMath.ClampFloat(1f - d / r, 0f, 1f) * 1.4f);
                }
            }
            want = MBMath.ClampFloat(want, 0f, 1f);
            _now += (want - _now) * 0.15f;   // eases in over half a minute
            if (Math.Abs(_now - _was) < 0.01f && want == 0f && _now < 0.01f) return;
            _was = _now;
            scene.SetWaterStrength(_calmStrength + (StormStrength - _calmStrength) * _now);
            Vec2 wind = _calmWind * (1f + (StormWind - 1f) * _now);
            scene.SetGlobalWindVelocity(in wind);
            bool storm = _now > 0.25f;
            if (storm != _inStorm)
            {
                _inStorm = storm;
                InformationManager.DisplayMessage(new InformationMessage(storm ? "Storm clouds close over the sea. The swell builds and the wind sings in the rigging." : "The storm passes astern; the sea settles.", Colors.Yellow));
                Log.Info($"sea weather: {(storm ? "into" : "out of")} a storm (storminess {_now:F2}, water strength {scene.GetWaterStrength():F2}, wind {wind.Length:F1} m/s)");
            }
        }

        protected override void OnEndMission()
        {
            if (_calmStrength >= 0f && Mission?.Scene != null)
            {
                Mission.Scene.SetWaterStrength(_calmStrength);
                Mission.Scene.SetGlobalWindVelocity(in _calmWind);
            }
        }
    }
}
