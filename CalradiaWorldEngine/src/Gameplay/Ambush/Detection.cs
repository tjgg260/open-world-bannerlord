using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Ambush
{
    /// <summary>
    /// Spotting, both ways (WISHLIST_SOCIETY_WAR 7.5): one chance a second that an observer notices a target, from
    /// distance, light (the sun's depth, as native's day/night factor 1 / 0.15), line of sight (a ray over the terrain,
    /// trees and buildings: Scene.RayCastForClosestEntityOrTerrain), the target's posture (crouched, mounted), the size of
    /// the group, the observer's Scouting and whether they are alert (a scout, a sentry) or marching.
    /// Evaluated for a few observer-target pairs per group, a few times a second: a handful of ray casts.
    /// </summary>
    public static class Detection
    {
        /// <summary>Metres at which a standing man in the open is just noticeable by day.</summary>
        public const float DayRange = 320f, NightRange = 60f;

        /// <summary>0 night .. 1 day (the sky's darkness; the campaign's day flag without the atmosphere director).</summary>
        public static float Light()
        {
            float dark = AtmosphereDirector.Current != null ? AtmosphereDirector.Current.Sky.Darkness :
                         Campaign.Current != null && !Campaign.Current.IsDay ? 1f : 0f;
            return 1f - 0.85f * dark;
        }

        /// <summary>Whether nothing (terrain, a tree, a wall) stands between the two points.</summary>
        public static bool LineOfSight(Scene scene, Vec3 eye, Vec3 target)
        {
            float d = (target - eye).Length;
            if (d < 2f) return true;
            if (scene.RayCastForClosestEntityOrTerrain(eye, target, out float hit, out WeakGameEntity _, 0.05f) && hit < d - 1.5f) return false;
            return true;
        }

        /// <summary>The chance a second that the observer notices the target (0..0.95).</summary>
        public static float Chance(float distance, float light, bool lineOfSight, bool crouched, bool mounted, int groupSize, float scouting, bool alert)
        {
            float range = NightRange + (DayRange - NightRange) * MathF.Clamp((light - 0.15f) / 0.85f, 0f, 1f);
            if (distance >= range) return 0f;
            float c = (1f - distance / range);
            c *= c;
            if (crouched) c *= 0.35f;
            if (mounted) c *= 2f;
            c *= 1.1f - 0.5f * (float)Math.Exp(-groupSize / 200f) + Math.Min(groupSize, 30) * 0.01f;
            if (!lineOfSight) c *= 0.12f;
            c *= 1f + scouting / 300f;
            c *= alert ? 1.5f : 0.7f;
            return Math.Min(0.95f, c);
        }

        /// <summary>The chance a second that any of the observers notices any of the targets (nearest pairs, at most
        /// <paramref name="pairs"/> ray casts).</summary>
        public static float GroupChance(Scene scene, IList<Agent> observers, IList<Agent> targets, bool targetsCrouched, float scouting, Func<Agent, bool> alert, int pairs = 6)
        {
            if (observers.Count == 0 || targets.Count == 0) return 0f;
            float light = Light();
            var near = new List<(Agent O, Agent T, float D)>();
            foreach (Agent o in observers)
            {
                if (o == null || !o.IsActive()) continue;
                Agent best = null;
                float bd = float.MaxValue;
                foreach (Agent t in targets)
                {
                    if (t == null || !t.IsActive()) continue;
                    float d = (t.Position - o.Position).LengthSquared;
                    if (d < bd) { bd = d; best = t; }
                }
                if (best != null) near.Add((o, best, MathF.Sqrt(bd)));
            }
            double miss = 1.0;
            foreach (var (o, t, d) in near.OrderBy(x => x.D).Take(pairs))
            {
                Vec3 eye = o.Position + new Vec3(0f, 0f, o.HasMount ? 2.4f : 1.6f);
                Vec3 at = t.Position + new Vec3(0f, 0f, targetsCrouched ? 0.7f : 1.2f);
                bool los = LineOfSight(scene, eye, at);
                float c = Chance(d, light, los, targetsCrouched, t.HasMount, targets.Count, scouting, alert(o));
                miss *= 1.0 - c;
            }
            return (float)(1.0 - miss);
        }

        /// <summary>Good / fair / poor, for a chance a second from where the enemy will be.</summary>
        public static string Grade(float chance) => chance < 0.03f ? "good" : chance < 0.12f ? "fair" : "poor";
    }

    /// <summary>
    /// The ambushed side's surprise (WISHLIST_SOCIETY_WAR 7.3): a morale shock on every man near the first contact
    /// (less for higher tiers; a few low-tier men panic outright), and a slow reaction -- each man starts unalarmed
    /// with his targeting off and wakes after 1-6 s (sooner for higher tiers and riders).
    /// </summary>
    public sealed class Shock
    {
        public const float Radius = 60f;
        private readonly List<(Agent Agent, float At)> _wake = new List<(Agent, float)>();
        private readonly HashSet<Agent> _done = new HashSet<Agent>();
        private readonly Random _rng = new Random();

        public int Shocked { get; private set; }
        public int Panicked { get; private set; }
        public int Woken { get; private set; }
        public float MoraleBefore { get; private set; }
        public float MoraleAfter { get; private set; }

        /// <summary>Shocks the men of this team near the contact point (each once); the ambushers gain a little heart.</summary>
        public int Apply(Mission m, Team victims, Team ambushers, Vec2 contact, float now)
        {
            int n = 0;
            float before = 0f, after = 0f;
            if (BattleSettings.LeakSweepAgents) _done.RemoveWhere(a => a == null || !a.IsActive());   // (every ambush added its men for good)
            foreach (Agent a in m.Agents.ToList())
            {
                if (!a.IsActive() || !a.IsHuman || a == m.MainAgent || _done.Contains(a)) continue;
                if (a.Team == ambushers)
                {
                    _done.Add(a);
                    a.ChangeMorale(8f);
                    continue;
                }
                if (a.Team != victims || (a.Position.AsVec2 - contact).Length > Radius) continue;
                _done.Add(a);
                int tier = (a.Character as CharacterObject)?.Tier ?? 1;
                before += a.GetMorale();
                a.ChangeMorale(-Math.Max(8f, 30f - 3f * tier));
                if (tier <= 1 && _rng.NextDouble() < 0.1) { a.SetMorale(0.005f); Panicked++; }
                after += a.GetMorale();
                a.SetAutomaticTargetSelection(false);
                a.SetWatchState(Agent.WatchState.Patrolling);
                float delay = 1f + (float)_rng.NextDouble() * 5f - 0.4f * tier - (a.HasMount ? 1f : 0f);
                _wake.Add((a, now + MathF.Clamp(delay, 0.8f, 6f)));
                n++;
            }
            if (n > 0)
            {
                Shocked += n;
                MoraleBefore = before / n;
                MoraleAfter = after / n;
            }
            return n;
        }

        /// <summary>Wakes the men whose reaction time is up.</summary>
        public void Tick(float now)
        {
            for (int i = _wake.Count - 1; i >= 0; i--)
            {
                if (_wake[i].At > now) continue;
                Agent a = _wake[i].Agent;
                _wake.RemoveAt(i);
                if (!a.IsActive()) continue;
                a.SetWatchState(Agent.WatchState.Alarmed);
                a.SetAutomaticTargetSelection(true);
                Woken++;
            }
        }

        public bool Pending => _wake.Count > 0;
    }

    /// <summary>Shared by both ambush directions: agents hidden in cover (PartyPresence leaves them where they are) and
    /// the hide / unhide moves.</summary>
    public static class Hiding
    {
        private static readonly HashSet<Agent> Held = new HashSet<Agent>();
        internal static readonly bool WorldStateHeld = WorldStatics.Register("Hiding.Held", Held);

        /// <summary>PartyPresence.Follow: this man is hidden in an ambush; do not move him.</summary>
        public static bool Holds(Agent a) => Held.Count > 0 && Held.Contains(a);

        public static int Count => Held.Count(a => a.IsActive());

        /// <summary>Sends the man to a cover point, crouched, holding his attack.</summary>
        public static bool Hide(Agent a, Vec2 at)
        {
            Mission m = Mission.Current;
            if (a == null || !a.IsActive() || m == null || !OnNavmesh(m.Scene, at, out Vec3 pos)) return false;
            Held.Add(a);
            var wp = new WorldPosition(m.Scene, pos);
            a.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NoAttack | Agent.AIScriptedFrameFlags.Crouch);
            a.SetMaximumSpeedLimit(1.6f, false);
            a.SetAutomaticTargetSelection(false);
            a.SetWatchState(Agent.WatchState.Patrolling);
            a.SetCrouchMode(true);
            return true;
        }

        /// <summary>Up and ready (the trigger, or standing down): free to move and fight.</summary>
        public static void Unhide(Agent a)
        {
            Held.Remove(a);
            if (a == null || !a.IsActive()) return;
            a.SetCrouchMode(false);
            a.DisableScriptedMovement();
            a.SetMaximumSpeedLimit(-1f, false);
            a.SetAutomaticTargetSelection(true);
        }

        public static void UnhideAll(IEnumerable<Agent> agents)
        {
            foreach (Agent a in agents.ToList()) Unhide(a);
        }

        public static void Forget() => Held.Clear();

        public static void Drop(Agent a) => Held.Remove(a);

        public static bool OnNavmesh(Scene scene, Vec2 p, out Vec3 pos)
        {
            foreach (float r in new[] { 0f, 2f, 4f, 8f })
            {
                for (int k = 0; k < (r == 0f ? 1 : 8); k++)
                {
                    float ang = k * MathF.PI / 4f;
                    Vec2 q = p + new Vec2(MathF.Cos(ang), MathF.Sin(ang)) * r;
                    var face = PathFaceRecord.NullFaceRecord;
                    Vec3 g = new Vec3(q.x, q.y, scene.GetTerrainHeight(q, true) + 0.3f);
                    scene.GetNavMeshFaceIndex(ref face, g, true);
                    if (face.IsValid()) { pos = g; return true; }
                }
            }
            pos = Vec3.Zero;
            return false;
        }
    }
}
