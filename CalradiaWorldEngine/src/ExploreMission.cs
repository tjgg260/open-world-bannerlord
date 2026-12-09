using System;
using System.IO;
using System.Linq;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Free-play: once the custom battle has spawned, turns it into open-world exploration. The battle can no longer
    /// end, other agents are removed, the streamed world starts under the player (map centre, or a world point given
    /// as "explore x y" in metres), and the player is free. The autotest flag is deleted so normal launches are unaffected.
    /// </summary>
    public class ExploreMission : MissionBehavior
    {
        private float _t;
        private bool _started, _deployFinishRequested;

        private bool _endCheckDisabled;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!_endCheckDisabled)
            {
                // First frame: the open world must not end when the lone test enemy dies or wanders off.
                BattleEndLogic end = Mission.GetMissionBehavior<BattleEndLogic>();
                if (end != null)
                {
                    end.ChangeCanCheckForEndCondition(false);
                    _endCheckDisabled = true;
                }
            }
            if (!Mission.IsDeploymentFinished && _t > 8f && !_deployFinishRequested)
            {
                _deployFinishRequested = true;
                Mission.GetMissionBehavior<DeploymentHandler>()?.FinishDeployment();
            }
            Agent player = Mission.MainAgent;
            if (_started || player == null || !player.IsActive() || _t < 6f)
            {
                return;
            }
            _started = true;
            try
            {
                Mission.GetMissionBehavior<BattleEndLogic>()?.ChangeCanCheckForEndCondition(false);
                // Open world: no battle boundary (otherwise "You are leaving the area!" ends the mission).
                Mission.Boundaries.Clear();
                foreach (Agent a in Mission.Agents.ToList())
                {
                    if (a != player && a != player.MountAgent && a.IsActive() && Mission.GetMissionBehavior<Townsfolk>()?.Owns(a) != true)
                    {
                        a.FadeOut(true, true);
                    }
                }
                if (AutoTest.Mode == "explorenative")
                {
                    // Native giant scene: everything is in the scene; optionally start at "explorenative scene x y".
                    string[] a = AutoTest.Arguments;
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    if (a.Length >= 3 && float.TryParse(a[1], System.Globalization.NumberStyles.Float, inv, out float sx)
                        && float.TryParse(a[2], System.Globalization.NumberStyles.Float, inv, out float sy))
                    {
                        Vec2 at = new Vec2(sx, sy);
                        Agent mount = player.MountAgent;
                        player.TeleportToPosition(new Vec3(sx, sy, Mission.Scene.GetTerrainHeight(at, true) + 1f));
                        Log.Info($"Explore mode: started at ({sx:F0},{sy:F0}){(mount != null ? " on horseback" : "")}");
                    }
                    Log.Info("Explore mode: native Calradia scene. Walk or ride anywhere.", onScreen: true);
                    return;
                }
                CellStreamer streamer = Mission.GetMissionBehavior<CellStreamer>();
                string[] args = AutoTest.Arguments;
                if (args.Length >= 2 && float.TryParse(args[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x)
                    && float.TryParse(args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y))
                {
                    streamer.StartWorldPoint = new Vec2(x, y);
                }
                streamer.StartStreaming(150f);
                player.TeleportToPosition(player.Position + new Vec3(0f, 0f, 150.5f));
                Log.Info("Explore mode: Calradia is streaming around you. Walk or ride anywhere; F10 stops streaming.", onScreen: true);
            }
            catch (Exception e)
            {
                Log.Info("explore start failed: " + e, onScreen: true);
            }
            finally
            {
                try
                {
                    File.Delete(Path.Combine(ModulePaths.Own, "autotest.txt"));
                }
                catch
                {
                }
                AutoTest.Forget();
            }
        }
    }
}
