using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// "ringhop[:hops,seconds]" (the living test, with set:terrain_ring_demote_at=2): the terrain ring's demotions, which
    /// crashed the game on their first real ride (playtest 2026-10-24 14:20, Epicrotea to Marathea, a call through a null
    /// pointer ~1 s after the first three demotions). Once the ring has its first 9 fine nodes, the player is teleported two
    /// nodes north and back, <c>hops</c> times (4), <c>seconds</c> apart (25): each hop promotes the new ring and demotes
    /// the old one. The living test waits for it; the log has every swap.
    /// </summary>
    public class RingHop : MissionBehavior
    {
        public static bool Running { get; private set; }
        private readonly int _hops = 4;
        private readonly float _period = 25f;
        private int _done;
        private float _t, _next = -1f;
        private Vec2 _home;

        public RingHop()
        {
            Running = true;   // (here: OnBehaviorInitialize is not called for a behaviour added at mission set-up -- run 20261024_145453)
            string arg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("ringhop:"));
            if (arg != null)
            {
                string[] f = arg.Substring(8).Split(',');
                if (f.Length > 0 && int.TryParse(f[0], out int h)) _hops = h;
                if (f.Length > 1 && float.TryParse(f[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float p)) _period = p;
            }
        }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!Running) return;
            _t += dt;
            Agent me = Mission.MainAgent;
            if (me == null) return;
            if (_next < 0f)
            {
                if (_t < 30f || TerrainRing.FineNodes < 9) return;
                _home = me.Position.AsVec2;
                _next = _t;
                Log.Info($"autotest: ring hop: start at ({_home.x:F0},{_home.y:F0}), {TerrainRing.FineNodes} fine nodes, node {TerrainRing.NodeSize:F0} m, demote at {BattleSettings.TerrainRingDemoteAt}");
            }
            if (_t < _next) return;
            if (_done >= _hops)
            {
                Log.Info($"autotest: ring hop: done -- {_done} hops, {TerrainRing.Swaps} swaps, {TerrainRing.Demotions} demotions, {TerrainRing.FineNodes} fine nodes now");
                Running = false;
                return;
            }
            Vec2 to = _done % 2 == 0 ? _home + new Vec2(0f, 2f * TerrainRing.NodeSize) : _home;
            float z = Mission.Scene.GetTerrainHeight(to, true);
            me.TeleportToPosition(new Vec3(to.x, to.y, z + 0.5f));
            _done++;
            _next = _t + _period;
            Log.Info($"autotest: ring hop {_done}: to ({to.x:F0},{to.y:F0}); so far {TerrainRing.Swaps} swaps, {TerrainRing.Demotions} demotions, {TerrainRing.FineNodes} fine");
        }
    }
}
