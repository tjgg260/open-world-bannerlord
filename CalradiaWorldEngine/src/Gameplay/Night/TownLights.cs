using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Night
{
    /// <summary>
    /// The towns' torches, braziers and lanterns follow the sun (WISHLIST_WORLD F2 and 1g; battle_settings town_lights).
    /// Native's LightCycle script decides once, in OnInit: lit when the scene's hour is before 6 or after 20, and when it is not
    /// it REMOVES the flame, light and sound children and the script itself -- so a town streamed in by day has no fire for the
    /// rest of the mission. A prefix on LightCycle.OnInit (InteriorLighting.LightCyclePrefix calls <see cref="Take"/>) keeps the
    /// children instead: the torch is entered in a list and shown or hidden by the world's sun (<see cref="Torches.Night"/>, the sun
    /// below civil twilight, so the same dusk as the guards' torches and the camp's sentries). A torch with <c>alwaysBurn</c>
    /// (interior pieces) is left to native. The flames are shown for every torch within <see cref="Reach"/> of the player; only the
    /// <see cref="LightBudget"/> nearest give light (the renderer's own cap is about that many; S2's budget test), the others keep
    /// the flame without the glow. In a daylit town nothing changes but the torches stay in the scene, dark.
    /// </summary>
    public class TownLights : MissionLogic
    {
        public const int LightBudget = 48, PerTick = 90;
        public const float Reach = 450f, Every = 3f;

        private sealed class Torch
        {
            public GameEntity Entity;
            public bool Flames, Glow, HasLight;
            /// <summary>pop_view_props: since when its flames or its glow have waited for the player to look away (-1: none waiting).</summary>
            public float FlamesWait = -1f, GlowWait = -1f;
        }

        /// <summary>pop_view_props (D122): whether a torch's flames or glow may change now, unseen or held past the cap; starts the
        /// wait on the first ask.</summary>
        private static bool MayChange(ref float since, Vec3 at, Party.PartyPresence presence, float now)
        {
            if (presence == null) return true;
            if (since < 0f) since = now;
            if (!Logic.PopWaitRules.MayChange(presence.Hidden(at, Logic.PopWaitRules.FlameMetres), now - since, Logic.PopWaitRules.LightCapSeconds)) return false;
            since = -1f;
            return true;
        }

        private static readonly List<Torch> All = new List<Torch>();
        private static readonly object Gate = new object();
        private float _timer;

        public static TownLights Instance => Mission.Current?.GetMissionBehavior<TownLights>();
        public static int Registered { get { lock (Gate) return All.Count; } }
        public int Flaming { get; private set; }
        public int Glowing { get; private set; }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        // (The world scene's own torches were taken while it loaded, before this behaviour existed: those of this scene stay.)
        public override void AfterStart()
        {
            UIntPtr own = Mission.Scene.Pointer;
            lock (Gate) All.RemoveAll(t => t.Entity == null || t.Entity.GetScenePointer() != own);
        }

        protected override void OnEndMission()
        {
            lock (Gate) All.Clear();
            Volatile.Write(ref _consumed, Volatile.Read(ref _claimed));   // (handed over and not made: dropped with the mission)
        }

        // ---- The hand-over from the loader's worker thread. LightCycle.OnInit runs wherever the piece is read -- seen on a loader worker (thread 57, the
        // naval lane's tripwire 2026-10-25) -- so Take does nothing there but store the entity's handle in a fixed ring (no allocation, no list, no engine
        // call that writes); the mission's tick (Drain) makes the Torch, hides its flames and light, and lists it. For a frame or two the torch burns as it was
        // made. A ring that is full leaves the torch to native.
        private const int RingSize = 16384;
        private static readonly WeakGameEntity[] Ring = new WeakGameEntity[RingSize];
        private static readonly int[] RingSeq = new int[RingSize];
        private static int _claimed, _consumed;

        /// <summary>LightCycle.OnInit, for a torch in the mission's own scene: true = kept for the tick (native's OnInit is skipped). Any thread.</summary>
        public static bool Take(LightCycle cycle)
        {
            if (!BattleSettings.TownLights || cycle == null || cycle.alwaysBurn || !GameplayHost.IsOpenWorld(Mission.Current)) return false;   // (only the open world's own scenes: any other mission keeps native's torches)
            while (true)
            {
                int w = Volatile.Read(ref _claimed), r = Volatile.Read(ref _consumed);
                if (w - r >= RingSize) return false;   // (full: native's OnInit runs)
                if (Interlocked.CompareExchange(ref _claimed, w + 1, w) != w) continue;
                Ring[w % RingSize] = cycle.GameEntity;
                Volatile.Write(ref RingSeq[w % RingSize], w + 1);
                return true;
            }
        }

        /// <summary>Main thread: the torches handed over since the last tick become Torches, dark until the tick finds them within reach of the player (a town streams in whole; its far torches stay out).</summary>
        private static void Drain()
        {
            UIntPtr own = Mission.Current?.Scene?.Pointer ?? UIntPtr.Zero;
            for (int n = 0; n < 400; n++)
            {
                int seq = Volatile.Read(ref _consumed);
                if (Volatile.Read(ref RingSeq[seq % RingSize]) != seq + 1) return;   // none more (or one still being written: next tick)
                WeakGameEntity weak = Ring[seq % RingSize];
                Volatile.Write(ref _consumed, seq + 1);
                try
                {
                    if (!weak.IsValid) continue;
                    GameEntity e = GameEntity.CreateFromWeakEntity(weak);
                    if (e == null || own == UIntPtr.Zero || e.GetScenePointer() != own) continue;
                    var t = new Torch { Entity = e };
                    SetFlames(t, false);
                    Light l = e.GetLight();
                    t.HasLight = l != null;
                    if (l != null) l.SetVisibility(false);
                    lock (Gate) All.Add(t);
                }
                catch (Exception ex)
                {
                    Log.Info($"town lights: a torch not taken: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        public override void OnMissionTick(float dt)
        {
            Drain();
            if ((_timer -= dt) > 0f) return;
            _timer = Every;
            try { Update(); }
            catch (Exception e)
            {
                Log.Info($"town lights: {e.GetType().Name}: {e.Message}");
                _timer = 30f;
            }
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            if (!BattleSettings.TownLights || me == null || !me.IsActive()) return;
            bool night = Torches.Night;
            Vec3 p = me.Position;
            var near = new List<(Torch T, float D2)>();
            lock (Gate)
            {
                All.RemoveAll(t => t.Entity == null || t.Entity.GetScenePointer() == UIntPtr.Zero);
                foreach (Torch t in All)
                {
                    float d2 = (t.Entity.GlobalPosition - p).LengthSquared;   // (3D: the sky pockets 400 m up are not near)
                    if (d2 <= Reach * Reach || t.Flames || t.Glow) near.Add((t, d2));   // (one out of reach but still burning goes out)
                }
            }
            near.Sort((a, b) => a.D2.CompareTo(b.D2));
            int ops = 0, flaming = 0, glowing = 0, lit = 0;
            // pop_view_props (D122): flames and glow change only where the player cannot see it happen (dusk, dawn, the reach's edge,
            // the light budget moving on), five minutes at most; the glow follows the flames as they are, not as they are wanted.
            Party.PartyPresence presence = BattleSettings.PopViewProps ? Party.PartyPresence.Instance : null;
            bool props = BattleSettings.PopViewProps;
            float now = Mission.CurrentTime;
            for (int i = 0; i < near.Count; i++)
            {
                Torch t = near[i].T;
                bool flames = night && near[i].D2 <= Reach * Reach;
                if (t.Flames != flames && ops < PerTick)
                {
                    if (!props || MayChange(ref t.FlamesWait, t.Entity.GlobalPosition, presence, now)) { SetFlames(t, flames); ops++; }
                }
                else if (t.Flames == flames) t.FlamesWait = -1f;
                bool glow = (props ? t.Flames : flames) && t.HasLight && lit++ < LightBudget;   // (the budget counts lights, not torches)
                if (t.Glow != glow && ops < PerTick && (!props || MayChange(ref t.GlowWait, t.Entity.GlobalPosition, presence, now)))
                {
                    Light l = t.Entity.GetLight();
                    if (l != null) l.SetVisibility(glow);
                    t.Glow = glow;
                    ops++;
                }
                else if (t.Glow == glow) t.GlowWait = -1f;
                if (t.Flames) flaming++;
                if (t.Glow) glowing++;
            }
            Flaming = flaming;
            Glowing = glowing;
        }

        private static void SetFlames(Torch t, bool on)
        {
            if (PopIn.PopLog.On && t.Flames != on) PopIn.PopLog.Event("torch", on, t.Entity.GlobalPosition, 0.5f, 0.3f, 0f);   // (the pop-in gate: a town torch lit or put out, at once)
            foreach (WeakGameEntity c in t.Entity.WeakEntity.GetChildren()) c.SetVisibilityExcludeParents(on);
            t.Flames = on;
        }
    }
}
