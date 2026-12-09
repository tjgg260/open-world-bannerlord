using System;
using System.IO;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// R-157 the virtual playtest (tools/design/VIRTUAL_PLAYTEST.md): the ride word "playeye". Every <see cref="EveryMetres"/> of the
    /// ride tour the rider halts and the player's own camera, turned along the ride, takes one shot at each of dawn, noon and dusk
    /// (CampaignTicker.ForcedHour, the sky eased in, then <see cref="SettleSeconds"/> for the probes), named
    /// playeye_&lt;stop&gt;_&lt;hour&gt;h_&lt;metres&gt;m.png in the module's screens folder, and logs "playeye: stop" with the place. It
    /// takes the shots a reviewer judges; the R1 frame ride runs without it (the stops and the captures cost frames).
    /// </summary>
    public sealed class PlayEye
    {
        public const float EveryMetres = 240f, SettleSeconds = 3f;
        public static readonly float[] Hours = { 6f, 12f, 19f };

        private float _next = EveryMetres, _wait;
        private int _stop, _hour = -1;
        private float _savedHour = -1f;
        private Vec2 _at;
        private float _ridden;
        private int _shots;

        public bool Holding => _hour >= 0;

        /// <summary>One frame of the ride. True while the rider must hold (a stop under way).</summary>
        public bool Tick(float dt, float ridden, Vec2 pos, Vec2 dir, Action<Vec2> aim, Action<string> shot, Action<string> record)
        {
            if (_hour < 0)
            {
                if (ridden < _next) return false;
                _next = ridden + EveryMetres;
                _stop++;
                _hour = 0;
                _at = pos;
                _ridden = ridden;
                _savedHour = CampaignTicker.ForcedHour;
                Begin();
                int faded = ShotHud.Hide();   // (the relay 12-02) store-page shots: no HUD; back when the stop ends
                record($"  playeye: stop {_stop} at {pos.x:F0} {pos.y:F0} {ridden:F0} heading {Math.Atan2(dir.x, dir.y) * 180.0 / Math.PI:F0}; HUD hidden ({faded} layers)");
            }
            if (dir.IsNonZero()) aim(dir);
            if ((_wait -= dt) > 0f) return true;
            string name = $"playeye_{_stop:000}_{Hours[_hour]:00}h_{_ridden:00000}m";
            shot(name);
            _shots++;
            _hour++;
            if (_hour < Hours.Length) { Begin(); return true; }
            CampaignTicker.ForcedHour = _savedHour;   // the ride goes on at its own hour
            ShotHud.Restore();
            _hour = -1;
            return false;
        }

        private void Begin()
        {
            CampaignTicker.ForcedHour = Hours[_hour];
            _wait = BattleSettings.SkyEaseSeconds + SettleSeconds;
        }

        public string Summary() => $"  playeye: {_stop} stops, {_shots} shots ({Hours.Length} hours a stop, every {EveryMetres:F0} m)";

        /// <summary>The shots' folder (as the ride's Shot writes them).</summary>
        public static string Folder => System.IO.Path.Combine(WorldData.Root, "screens");
    }
}
