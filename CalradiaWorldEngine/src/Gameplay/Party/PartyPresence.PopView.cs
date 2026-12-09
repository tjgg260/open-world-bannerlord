using System;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// pop_view (D069, D075): the camera side of <see cref="PopView"/>. <see cref="Hidden(Vec3, float)"/> is what every spawner asks
    /// (parties, townsfolk through AlivePeople.Hidden, dogs, hideout men, animals, bird flocks). With pop_view on, a spot past 200 m
    /// in the view cone is unseen only when the thing would be under 4 px tall, or the land hides its top (a solid body must hide its
    /// top and its middle). The rays are kept a moment and held to <see cref="PopRaysPerTick"/> a tick (Logic/PopRays); over the
    /// budget a spot counts as seen and the spawn waits. What still pops in view is look-qa's gate to find (PopIn/PopLog,
    /// pop_gate_log, R-129): an independent judge, so this file keeps no in-view count of its own.
    /// </summary>
    public partial class PartyPresence
    {
        /// <summary>Line-of-sight rays a tick at most (the budget perf's frame check reads).</summary>
        public const int PopRaysPerTick = 16;
        /// <summary>A man on foot.</summary>
        public const float WalkerMetres = 1.8f;

        private readonly PopRays _popRays = new PopRays(PopRaysPerTick);
        private float _camVFov = (float)(PopView.DefaultVerticalFovDegrees * Math.PI / 180.0), _camAspect = 16f / 9f;
        private float _popLogAt = 60f;
        private int _popCastLogged, _popRefusedLogged;

        /// <summary>The camera's vertical field of view in radians (zoom included), as last read.</summary>
        public float CameraVerticalFov => _camVFov;
        public int PopRaysCast => _popRays.Cast;
        public int PopRaysRefused => _popRays.Refused;

        /// <summary>The camera's real field of view and shape (zoom included), read with its position each tick.</summary>
        private void ReadCameraLens(Camera cam)
        {
            try
            {
                _camVFov = cam.GetFovVertical();
                float a = cam.GetAspectRatio();
                if (a > 0.1f && a < 10f) _camAspect = a;
            }
            catch (Exception) { }
        }

        /// <summary>Whether a thing <paramref name="metres"/> tall standing at p can appear or vanish unseen now. pop_view off: the
        /// old rule (<see cref="HiddenByOldRule"/>).</summary>
        public bool Hidden(Vec3 p, float metres)
        {
            if (!BattleSettings.PopView) return HiddenByOldRule(p);
            if (TestAllInView) return false;
            if (!_camKnown || TestIgnoreView) return true;
            Vec3 d = p - _camPos;
            float dist = d.Length;
            float cos = dist < 0.5f ? 1f : Vec3.DotProduct(d * (1f / dist), _camDir);
            switch (PopView.Judge(dist, cos, metres, _camVFov, _camAspect))
            {
                case PopView.Verdict.Seen: return false;
                case PopView.Verdict.OutOfView:
                case PopView.Verdict.Tiny: return true;
            }
            return Covered(p, metres);
        }

        /// <summary>The rays: hidden by the land, or by a solid body at its top and its middle; kept a moment (Logic/PopRays).</summary>
        private bool Covered(Vec3 p, float metres)
        {
            Scene scene = Mission?.Scene;
            if (scene == null) return false;
            float now = Mission.CurrentTime;
            _popRays.Tick(now);
            long key = PopRays.Key(p.x, p.y, p.z);
            if (_popRays.TryGet(key, now, out bool kept)) return kept;
            if (!_popRays.TakeRay()) return false;   // (over the budget: seen, it waits)
            bool hidden = false;
            try
            {
                Vec3 top = p + new Vec3(0f, 0f, metres);
                float topLength = (top - _camPos).Length;
                bool topHit = scene.RayCastForClosestEntityOrTerrain(_camPos, top, out float topAt, out WeakGameEntity what, 0.01f, BodyFlags.CameraCollisionRayCastExludeFlags);
                bool land = topHit && !what.IsValid;
                bool midHit = false;
                float midAt = 0f, midLength = 0f;
                if (topHit && !land && topAt < topLength - 1f && _popRays.TakeRay())
                {
                    Vec3 mid = p + new Vec3(0f, 0f, metres * 0.5f);
                    midLength = (mid - _camPos).Length;
                    midHit = scene.RayCastForClosestEntityOrTerrain(_camPos, mid, out midAt, 0.01f, BodyFlags.CameraCollisionRayCastExludeFlags);
                }
                hidden = PopView.Occluded(topHit, topAt, land, topLength, midHit, midAt, midLength);
            }
            catch (Exception) { hidden = false; }
            _popRays.Put(key, now, hidden);
            return hidden;
        }

        /// <summary>pop_view, once a minute when it cast any: its rays (cast, refused by the budget, answers kept) and the lens, for the
        /// frame check.</summary>
        private void LogPopRays()
        {
            if (_now < _popLogAt) return;
            _popLogAt = _now + 60f;
            if (!BattleSettings.PopView || _popRays.Cast == _popCastLogged) return;
            Log.Info($"pop view: {_popRays.Cast - _popCastLogged} rays in the last minute ({_popRays.Refused - _popRefusedLogged} refused by the budget of {PopRaysPerTick} a tick), " +
                     $"{_popRays.Cast} in all, {_popRays.Reused} answers kept; lens {_camVFov * 180f / Math.PI:F0} deg x {_camAspect:F2}");
            _popCastLogged = _popRays.Cast;
            _popRefusedLogged = _popRays.Refused;
        }

        /// <summary>A man's height for <see cref="Hidden(Vec3, float)"/>: mounted or on foot.</summary>
        private static float MetresOf(TaleWorlds.CampaignSystem.CharacterObject c) => c != null && c.HasMount() ? PopView.RiderMetres : WalkerMetres;
    }
}
