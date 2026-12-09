using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// "facecensus" on a livingnew mode line (test only): every 2 s, the human agents by how the engine holds them on the
    /// navmesh -- on a face; off their tracked face's height window (GetNavMesh null, GetNearestNavMesh not: the hill
    /// walk's jitter, NavFaceWindowPatch); with no face at all -- and those more than 0.8 m under the water there (snapped
    /// into the sea). A total at the end. For the face-window patch's smokes, run with the patch on and off.
    /// </summary>
    public class NavFaceCensus : MissionBehavior
    {
        private float _timer = 5f, _t;
        private long _samples, _off, _none, _sea;
        private int _worstOff;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f || Mission.Scene == null) return;
            _timer = 2f;
            int n = 0, off = 0, none = 0, sea = 0;
            var offAt = new List<string>();
            foreach (Agent a in Mission.Agents)
            {
                if (!a.IsActive() || !a.IsHuman) continue;
                n++;
                UIntPtr face = UIntPtr.Zero, near = UIntPtr.Zero;
                try
                {
                    WorldPosition wp = a.GetWorldPosition();
                    face = wp.GetNavMesh();
                    near = wp.GetNearestNavMesh();
                }
                catch (Exception)
                {
                }
                if (face != UIntPtr.Zero) continue;
                Vec3 p = a.Position;
                if (near != UIntPtr.Zero)
                {
                    off++;
                    if (offAt.Count < 3) offAt.Add($"({p.x:F0},{p.y:F0},{p.z:F1})");
                }
                else
                {
                    none++;
                }
                float water = Mission.Scene.GetWaterLevelAtPosition(p.AsVec2, true, true);
                if (p.z < water - 0.8f) sea++;
            }
            _samples += n;
            _off += off;
            _none += none;
            _sea += sea;
            _worstOff = Math.Max(_worstOff, off);
            if (n > 0)
                Log.Info($"face census t+{_t:F0}s: {n} humans; off their face's window {off}{(offAt.Count > 0 ? " e.g. " + string.Join(" ", offAt) : "")}; " +
                         $"no face {none}; under the water {sea} | so far {Total()}");
        }

        private string Total() => $"{_samples} human samples, off the window {_off} ({(_samples > 0 ? 100.0 * _off / _samples : 0):F2} %), " +
                                  $"worst sample {_worstOff}, no face {_none}, under the water {_sea}";

        /// <summary>(A test quits with the world up: no EndMission, only OnRemoveBehavior.)</summary>
        public override void OnRemoveBehavior()
        {
            Log.Info($"face census total: {Total()}; window {NavFaceWindowPatch.Status}");
            base.OnRemoveBehavior();
        }
    }
}
