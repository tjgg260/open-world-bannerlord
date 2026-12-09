using System;
using System.Collections.Generic;
using System.Diagnostics;
using CalradiaWorldEngine.Gameplay.Weather;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using static TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// Birds in the valley sky (R-127, the relay 11-24; the pillar "light and air": no empty sky). Native birds on the native
    /// rig, as plain entities (no agents, no physics, no scripts): bird_skeleton with crow_mesh or hawk_mesh and the native
    /// clips (tools/design/VALLEY_BIRDS.md).
    /// <list type="bullet">
    /// <item>Rooks: up to <see cref="MaxFlocks"/> loose flocks of 9-14 wheeling 14-30 m over open plain within 600 m of a
    /// village (its fields), by day and out of the rain. Each bird plays the native circling clip
    /// (anim_bird_crowded_flying, or its reverse) at its own phase and speed from a still frame: a flock costs no CPU.</item>
    /// <item>A buzzard: one, by day, circling 45-70 m wide 40-65 m up over open plain (a buzzard hunting a field; at
    /// 70-110 m, vc7's first height, hawk_mesh's ~1.1 m span was a few pixels from the ground), gliding on held wings
    /// (the flap clip stopped at <see cref="GlidePhase"/>) with a few wingbeats now and then. One frame set a tick.</item>
    /// </list>
    /// Swallows were cut 2026-11-25: the stand-in (crow_mesh at 0.4) read as a crow at a few metres and vanished over dark
    /// water at 25 m (run 20261125_095515). They return with a real swallow mesh (VALLEY_BIRDS.md, the cut list).
    /// Nothing appears or goes in view: a flock or the buzzard is placed and taken away only outside the player's forward
    /// cone or far off. The tick is timed and logged every 60 s (target under 0.2 ms). Switch sky_birds (0).
    /// </summary>
    public class SkyBirds : MissionLogic
    {
        public const int MaxFlocks = 3;
        public const float GlidePhase = 0.32f;
        private const string Rig = "bird_skeleton";
        private const float FlockNear = 260f, FlockFar = 650f, FlockDrop = 1000f, VillageFields = 600f, ManageEvery = 2f;

        public static SkyBirds Instance => Mission.Current?.GetMissionBehavior<SkyBirds>();

        private sealed class Flock { public Vec2 Centre; public readonly List<GameEntity> Birds = new List<GameEntity>(); }

        private sealed class Flier
        {
            public GameEntity E;
            public Vec2 Centre;
            public float Ground, Radius, Height, Angle, Dir, Speed;
            public float NextFlap, FlapUntil;
            public bool Flapping;
            public Vec2 Drift;
        }

        private readonly List<Flock> _flocks = new List<Flock>();
        private Flier _buzzard;
        private List<Vec2> _villages;
        private readonly Random _rnd = new Random(Environment.TickCount);
        private float _t, _nextManage, _nextReport = 60f;
        private bool _warned;

        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;
        private double _msSum, _msMax;
        private int _msFrames;
        public double TickMsMean => _msFrames == 0 ? 0 : _msSum / _msFrames;
        public double TickMsMax => _msMax;
        public int CostFrames => _msFrames;
        public void ResetCost() { _msSum = 0; _msMax = 0; _msFrames = 0; }
        public int Rooks { get { int n = 0; foreach (Flock f in _flocks) n += f.Birds.Count; return n; } }
        public int Flocks => _flocks.Count;
        public bool HasBuzzard => _buzzard != null;
        /// <summary>For the test word: the buzzard's entity, a flock's middle.</summary>
        public GameEntity BuzzardEntity => _buzzard?.E;
        public Vec2 FlockCentre(int i) => i < _flocks.Count ? _flocks[i].Centre : Vec2.Invalid;
        /// <summary>The rooks of flock i (the test word checks they are in its shot).</summary>
        public IReadOnlyList<GameEntity> FlockBirds(int i) => i >= 0 && i < _flocks.Count ? _flocks[i].Birds : (IReadOnlyList<GameEntity>)Array.Empty<GameEntity>();
        /// <summary>Test word only: while set, no bird is placed or taken away (Manage drops flocks over 1 km off and the
        /// buzzard over 1.3 km: run 20261125_021713's birds, placed for the shots, were gone 2 s later).</summary>
        public bool Hold;

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.SkyBirds)
            {
                if (_flocks.Count > 0 || _buzzard != null) ClearAll();
                return;
            }
            long t0 = Stopwatch.GetTimestamp();
            _t += dt;
            Agent me = Mission.MainAgent;
            if (me != null && me.IsActive())
            {
                if (_t >= _nextManage) { _nextManage = _t + ManageEvery; if (!Hold) Manage(me); }
                if (_buzzard != null) FlyBuzzard(_buzzard, dt);
            }
            double ms = (Stopwatch.GetTimestamp() - t0) * TicksToMs;
            _msSum += ms; _msFrames++;
            if (ms > _msMax) _msMax = ms;
            if (_t >= _nextReport)
            {
                _nextReport = _t + 60f;
                Log.Info($"sky birds: {Rooks} rooks in {_flocks.Count} flocks, buzzard {(_buzzard != null ? "up" : "none")}; " +
                         $"tick {TickMsMean:F3} ms mean, {TickMsMax:F2} ms worst over {_msFrames} frames");
                ResetCost();
            }
        }

        // ---------------------------------------------------------------- placing and taking away

        /// <summary>Every <see cref="ManageEvery"/> s: flocks and the buzzard placed or taken away (one placed
        /// a call at most). The test word places its own in front of its camera with the public Place* calls.</summary>
        private void Manage(Agent me)
        {
            Scene scene = Mission.Scene;
            Vec2 here = me.Position.AsVec2;
            Vec2 look = me.LookDirection.AsVec2;
            bool day = !Darkness.IsDark && CampaignTicker.Hour > 6.5f && CampaignTicker.Hour < 20f;
            bool dry = true;
            try
            {
                WeatherEvent w = WeatherEffects.EventAt(MobileParty.MainParty.Position.ToVec2());
                dry = w != WeatherEvent.HeavyRain && w != WeatherEvent.Storm && w != WeatherEvent.Blizzard;
            }
            catch (Exception) { }

            // Taken away: far, or the day is over (only where the player is not looking).
            for (int i = _flocks.Count - 1; i >= 0; i--)
            {
                Flock f = _flocks[i];
                float d = (f.Centre - here).Length;
                if (d > FlockDrop || (!(day && dry) && Hidden(f.Centre, here, look, d))) { if (PopIn.PopLog.On && f.Birds.Count > 0) PopIn.PopLog.Event("flock", false, f.Birds[0].GlobalPosition, Logic.PopView.FlockMetres, 15f, 0f); RemoveAll(f.Birds); _flocks.RemoveAt(i); }
            }
            if (_buzzard != null)
            {
                float d = (_buzzard.Centre - here).Length;
                if (d > 1300f || (!day && Hidden(_buzzard.Centre, here, look, d))) { if (PopIn.PopLog.On) PopIn.PopLog.Event("flock", false, _buzzard.E.GlobalPosition, 1.2f, 1f, 0f); _buzzard.E.Remove(0); _buzzard = null; }
            }
            if (!(day && dry)) return;

            // Placed: one thing a call at most, so a manage step stays small.
            if (_flocks.Count < MaxFlocks)
            {
                for (int k = 0; k < 10; k++)
                {
                    float a = (float)(_rnd.NextDouble() * Math.PI * 2), r = FlockNear + (float)_rnd.NextDouble() * (FlockFar - FlockNear);
                    Vec2 c = here + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                    if (!Hidden(c, here, look, r) || !Fields(scene, c)) continue;
                    bool apart = true;
                    foreach (Flock f in _flocks) apart &= (f.Centre - c).Length > 250f;
                    if (!apart) continue;
                    PlaceFlock(scene, c);
                    return;
                }
            }
            if (_buzzard == null)
            {
                for (int k = 0; k < 6; k++)
                {
                    // 220-450 m out (was 350-700 to 11-25): a lower buzzard is met, not only seen far off
                    float a = (float)(_rnd.NextDouble() * Math.PI * 2), r = 220f + (float)_rnd.NextDouble() * 230f;
                    Vec2 c = here + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                    if (!Hidden(c, here, look, r) || WildlifeLogic.TerrainAt(c) != TerrainType.Plain || Naval.WorldWater.DepthAt(scene, c) > 0f) continue;
                    PlaceBuzzard(scene, c);
                    return;
                }
            }
        }

        /// <summary>Open plain, dry, within <see cref="VillageFields"/> of a village: where a village's fields are.</summary>
        private bool Fields(Scene scene, Vec2 c)
        {
            if (WildlifeLogic.TerrainAt(c) != TerrainType.Plain || Naval.WorldWater.DepthAt(scene, c) > 0f) return false;
            if (_villages == null)
            {
                _villages = new List<Vec2>();
                foreach (TaleWorlds.CampaignSystem.Settlements.Settlement s in TaleWorlds.CampaignSystem.Settlements.Settlement.All)
                    if (s.IsVillage) _villages.Add(LivingWorld.MapToScene(s.Position.ToVec2()));
            }
            foreach (Vec2 v in _villages)
                if ((v - c).LengthSquared < VillageFields * VillageFields) return true;
            return false;
        }

        /// <summary>Out of the player's sight to place or take away: behind or beside him, or past 450 m.</summary>
        private static bool Hidden(Vec2 p, Vec2 here, Vec2 look, float dist)
        {
            if (dist > 450f) return true;
            if (dist < 1f || !look.IsNonZero()) return false;
            return Vec2.DotProduct((p - here) * (1f / dist), look.Normalized()) < 0.25f;
        }

        public void PlaceFlock(Scene scene, Vec2 c)
        {
            var f = new Flock { Centre = c };
            float ground = scene.GetTerrainHeight(c, true);
            int n = 9 + _rnd.Next(6);
            for (int i = 0; i < n; i++)
            {
                Vec2 o = new Vec2((float)_rnd.NextDouble() * 16f - 8f, (float)_rnd.NextDouble() * 16f - 8f);
                MatrixFrame fr = MatrixFrame.Identity;
                fr.rotation.RotateAboutUp((float)(_rnd.NextDouble() * Math.PI * 2));
                fr.origin = new Vec3(c.x + o.x, c.y + o.y, ground + 14f + (float)_rnd.NextDouble() * 16f);
                GameEntity e = MakeBird(scene, "crow_mesh", i % 2 == 0 ? "anim_bird_crowded_flying" : "anim_bird_crowded_flying_reversed",
                                        0.85f + (float)_rnd.NextDouble() * 0.3f, (float)_rnd.NextDouble(), fr, 0.95f + (float)_rnd.NextDouble() * 0.1f);
                if (e != null) f.Birds.Add(e);
            }
            if (f.Birds.Count > 0) { _flocks.Add(f); if (PopIn.PopLog.On) PopIn.PopLog.Event("flock", true, f.Birds[0].GlobalPosition, Logic.PopView.FlockMetres, 15f, 0f); }
            Log.Info($"sky birds: a flock of {f.Birds.Count} rooks at ({c.x:F0},{c.y:F0})");
        }

        public void PlaceBuzzard(Scene scene, Vec2 c)
        {
            if (_buzzard != null) { _buzzard.E.Remove(0); _buzzard = null; }
            var b = new Flier
            {
                Centre = c, Ground = scene.GetTerrainHeight(c, true), Radius = 45f + (float)_rnd.NextDouble() * 25f,
                Height = 40f + (float)_rnd.NextDouble() * 25f, Angle = (float)(_rnd.NextDouble() * Math.PI * 2),
                Dir = _rnd.Next(2) == 0 ? 1f : -1f, Speed = 8.5f, NextFlap = _t + 6f + (float)_rnd.NextDouble() * 10f,
                Drift = new Vec2((float)_rnd.NextDouble() - 0.5f, (float)_rnd.NextDouble() - 0.5f) * 0.8f
            };
            b.E = MakeBird(scene, "hawk_mesh", "anim_bird_cycle", 0f, GlidePhase, BuzzardFrame(b), 1f);
            if (b.E == null) return;
            _buzzard = b;
            if (PopIn.PopLog.On) PopIn.PopLog.Event("flock", true, b.E.GlobalPosition, 1.2f, 1f, 0f);   // (the pop-in gate)
            Log.Info($"sky birds: a buzzard circling {b.Radius:F0} m wide, {b.Height:F0} m up, over ({c.x:F0},{c.y:F0})");
        }

        /// <summary>A bird: the native rig and mesh, a native clip at a speed and phase, at a frame (scaled). Null, and
        /// logged once, when the rig, mesh or clip is missing.</summary>
        private GameEntity MakeBird(Scene scene, string mesh, string clip, float speed, float phase, MatrixFrame frame, float scale)
        {
            GameEntity e = null;
            try
            {
                MetaMesh m = MetaMesh.GetCopy(mesh, false, true);
                if (m == null || MBAnimation.GetAnimationIndexWithName(clip) < 0) throw new InvalidOperationException($"no {(m == null ? "mesh " + mesh : "clip " + clip)}");
                e = GameEntity.CreateEmpty(scene, false, false, false);
                e.Skeleton = Skeleton.CreateFromModel(Rig);
                if (e.Skeleton == null) throw new InvalidOperationException("no skeleton " + Rig);
                e.AddMultiMeshToSkeleton(m);
                if (scale != 1f) frame.rotation.ApplyScaleLocal(scale);
                e.SetGlobalFrame(in frame);
                e.Skeleton.SetAnimationAtChannel(clip, 0, speed == 0f ? 1f : speed);
                e.Skeleton.SetAnimationParameterAtChannel(0, phase);
                if (speed == 0f) e.Skeleton.SetAnimationSpeedAtChannel(0, 0f);
                return e;
            }
            catch (Exception ex)
            {
                try { e?.Remove(0); } catch (Exception) { }
                if (!_warned) { _warned = true; Log.Info($"sky birds: a bird ({mesh}, {clip}) could not be made: {ex.Message}"); }
                return null;
            }
        }

        // ---------------------------------------------------------------- flying

        private void FlyBuzzard(Flier b, float dt)
        {
            b.Angle += b.Dir * b.Speed / b.Radius * dt;
            b.Centre += b.Drift * dt;
            if (!b.Flapping && _t >= b.NextFlap)
            {
                b.Flapping = true; b.FlapUntil = _t + 1.2f + (float)_rnd.NextDouble();
                b.E.Skeleton.SetAnimationSpeedAtChannel(0, 1f);
            }
            else if (b.Flapping && _t >= b.FlapUntil)
            {
                b.Flapping = false; b.NextFlap = _t + 10f + (float)_rnd.NextDouble() * 12f;
                b.E.Skeleton.SetAnimationParameterAtChannel(0, GlidePhase);
                b.E.Skeleton.SetAnimationSpeedAtChannel(0, 0f);
            }
            MatrixFrame f = BuzzardFrame(b);
            b.E.SetGlobalFrame(in f, false);
        }

        private MatrixFrame BuzzardFrame(Flier b)
        {
            float c = (float)Math.Cos(b.Angle), s = (float)Math.Sin(b.Angle);
            Vec3 at = new Vec3(b.Centre.x + c * b.Radius, b.Centre.y + s * b.Radius, b.Ground + b.Height + 2f * (float)Math.Sin(_t * 0.3f));
            Vec3 heading = new Vec3(-s * b.Dir, c * b.Dir, 0f);
            return FlightFrame(at, heading, 0.2f * b.Dir);
        }

        /// <summary>A flying bird's frame: the native bird flies along its frame's -f (Bird.ApplyFlyingMovement), so f is
        /// set against the heading, u up, rolled by <paramref name="bank"/> radians about the forward axis.</summary>
        private static MatrixFrame FlightFrame(Vec3 at, Vec3 heading, float bank)
        {
            MatrixFrame f = MatrixFrame.Identity;
            Vec3 h = heading.LengthSquared > 1e-6f ? heading.NormalizedCopy() : new Vec3(0f, 1f, 0f);
            f.rotation.f = -h;
            f.rotation.u = Vec3.Up;
            f.rotation.s = Vec3.CrossProduct(f.rotation.f, f.rotation.u);
            f.rotation.s.Normalize();
            if (bank != 0f) f.rotation.RotateAboutForward(bank);
            f.origin = at;
            return f;
        }

        // ---------------------------------------------------------------- clearing

        private static void RemoveAll(List<GameEntity> list)
        {
            foreach (GameEntity e in list) { try { e.Remove(0); } catch (Exception) { } }
            list.Clear();
        }

        public void ClearAll()
        {
            foreach (Flock f in _flocks) RemoveAll(f.Birds);
            _flocks.Clear();
            if (_buzzard != null) { try { _buzzard.E.Remove(0); } catch (Exception) { } _buzzard = null; }
        }
    }
}
