using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// Dogs (ALIVE_WORLD.md 2.5e, battle_settings alive_dogs): the native dog mesh and its native action set (`as_dog`)
    /// on our `cwe_dog` monster (ModuleData/cwe_monsters.xml; native ships no dog monster), item `cwe_dog`.
    /// <list type="bullet">
    /// <item><b>Village dogs:</b> one or two per village within <see cref="Near"/> m, by its houses (WorkLife's home
    /// spots, else round the village's middle). By day they wander from house to house; at night they lie by the first.
    /// A stranger (the player or their men; not someone the village's notables like, relation 10+) coming within 16 m
    /// is met: the dog trots up, stops 5 m off facing him and holds there a few seconds, then goes back (there is no
    /// native bark: the bark waits for a new sound).</item>
    /// <item><b>Herd dogs:</b> WorkLife's shepherd gets one with his flock, and half of WildlifeLogic's village herds with
    /// a herder: it works the far side of the flock from its man, at a trot.</item>
    /// <item><b>Hunting dogs:</b> the AI hunting parties ask for them (<see cref="SpawnPackDog"/>): they keep near their
    /// leader and run at the game the hunters point them at (<see cref="Chase"/>); wild game fears them
    /// (WildlifeLogic's senses).</item>
    /// <item>A village dog killed by the player is a small crime with the village's realm (+2) and its notables' (-1).
    /// At most <see cref="Max"/> dogs; they come and go out of view, one a think.</item>
    /// </list>
    /// </summary>
    public class Dogs : MissionLogic
    {
        public const int Max = 10;
        public const float Near = 350f, Drop = 480f, StrangerRange = 16f;

        public enum Role { Village, Herd, Pack }

        public sealed class Dog
        {
            public Agent Agent;
            public Role Role;
            public string Key;
            public Settlement Village;
            public List<Vec2> Homes = new List<Vec2>();
            public Agent Leader;
            public Func<List<Agent>> Flock;
            public Agent ChaseTarget;
            public float NextMove, NextThink, MeetUntil, MeetCooldown;
        }

        private readonly List<Dog> _dogs = new List<Dog>();
        private readonly Dictionary<Agent, Dog> _of = new Dictionary<Agent, Dog>();
        private readonly HashSet<string> _keys = new HashSet<string>();
        private readonly Random _rng = new Random(31);
        private float _t, _nextPopulate;
        private int _cursor;
        private static ItemObject _item;

        public static Dogs Instance => Mission.Current?.GetMissionBehavior<Dogs>();
        public static bool IsDog(Agent a) => a != null && Instance?._of.ContainsKey(a) == true;
        public IEnumerable<Dog> All => _dogs;
        public int Count => _of.Count;
        public int Meetings { get; private set; }
        public int Spawned { get; private set; }

        private static ItemObject Item
        {
            get
            {
                if (_item == null) _item = MBObjectManager.Instance.GetObject<ItemObject>("cwe_dog");
                return _item != null && AnimalAssets.Unanimated(_item) == null ? _item : null;   // (no dog without its clips)
            }
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!BattleSettings.AliveDogs || Campaign.Current == null)
            {
                if (_dogs.Count > 0) Clear();
                return;
            }
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            try
            {
                ThinkSome(me);
                if (_t > _nextPopulate)
                {
                    _nextPopulate = _t + 2f;
                    Populate(me);
                }
            }
            catch (Exception e)
            {
                Log.Info($"dogs: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _nextPopulate = _t + 10f;
            }
        }

        // ---------------------------------------------------------------- who gets a dog

        private void Populate(Agent me)
        {
            Vec2 p = me.Position.AsVec2;
            // Gone far, or their man gone: out of view, they leave.
            foreach (Dog d in _dogs.ToList())
            {
                if (!d.Agent.IsActive()) { Forget(d); continue; }
                bool far = (d.Agent.Position.AsVec2 - p).Length > Drop;
                bool orphan = d.Role != Role.Village && (d.Leader == null || !d.Leader.IsActive());
                if ((far || orphan) && Hidden(d.Agent.Position)) Remove(d);
            }
            if (_dogs.Count >= Max || Item == null || OpenWorldCampaignContextBusy()) return;
            WorkLife work = WorkLife.Instance;
            if (work != null)
            {
                foreach (WorkLife.Place place in work.Places)
                {
                    if (place.Settlement == null || !place.Settlement.IsVillage || place.Site != null) continue;
                    if ((place.Centre - p).Length > Near) continue;
                    string key = "v_" + place.Settlement.StringId;
                    if (!_keys.Contains(key))
                    {
                        List<Vec2> homes = (place.Homes != null && place.Homes.Count > 0 ? place.Homes : place.Spots ?? new List<Spot>()).Select(s => s.At.AsVec2).ToList();
                        if (homes.Count == 0) homes.Add(place.Centre);
                        int n = 1 + Math.Abs(place.Settlement.StringId.GetHashCode()) % 2;
                        if (SpawnVillageDogs(key, place.Settlement, homes, n, me)) return;   // (one place a pass)
                    }
                    Herd(place, me);
                }
            }
            else
            {
                foreach (Reserves.Place v in Reserves.Villages)
                {
                    if ((v.At - p).Length > Near) continue;
                    string key = "v_" + v.Settlement.StringId;
                    if (_keys.Contains(key)) continue;
                    var homes = new List<Vec2>();
                    for (int k = 0; k < 6; k++)
                    {
                        float a = k * 1.047f;
                        homes.Add(v.At + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * (25f + 10f * (k % 3)));
                    }
                    if (SpawnVillageDogs(key, v.Settlement, homes, 1, me)) return;
                }
            }
            // Half of the herded village beasts out in the fields.
            WildlifeLogic wl = WildlifeLogic.Instance;
            if (wl == null) return;
            foreach (WildlifeLogic.Group g in wl.Groups)
            {
                if (g.Herder == null || !g.Herder.IsActive() || g.Members.Count == 0) continue;
                string key = "g_" + g.Cell;
                if (_keys.Contains(key)) continue;
                _keys.Add(key);
                if (Math.Abs(g.Cell.GetHashCode()) % 2 == 1) continue;
                Agent herder = g.Herder;
                WildlifeLogic.Group herd = g;
                Dog d = Spawn(key, Role.Herd, herder.Position.AsVec2 + new Vec2(3f, 0f), me, false);
                if (d == null) continue;
                d.Leader = herder;
                d.Flock = () => herd.Members;
                return;
            }
        }

        private static bool OpenWorldCampaignContextBusy() => Context.OpenWorldCampaignContext.InPlayerFight;

        private bool SpawnVillageDogs(string key, Settlement village, List<Vec2> homes, int n, Agent me)
        {
            _keys.Add(key);
            bool any = false;
            for (int i = 0; i < n && _dogs.Count < Max; i++)
            {
                Vec2 at = homes[(i * 3) % homes.Count];
                Dog d = Spawn(key, Role.Village, at, me, false);
                if (d == null) continue;
                d.Village = village;
                d.Homes = homes;
                any = true;
            }
            if (any) Log.Info($"dogs: {n} at {village.Name}");
            return any;
        }

        private void Herd(WorkLife.Place place, Agent me)
        {
            WorkLife.Herd herd = place.Herd;
            if (herd?.Shepherd == null || !herd.Shepherd.IsActive() || _dogs.Count >= Max) return;
            string key = "h_" + place.Id;
            if (_keys.Contains(key) && _dogs.Any(d => d.Key == key && d.Leader == herd.Shepherd)) return;
            _keys.Add(key);
            Dog dog = Spawn(key, Role.Herd, herd.Shepherd.Position.AsVec2 + new Vec2(-3f, 2f), me, false);
            if (dog == null) return;
            dog.Leader = herd.Shepherd;
            dog.Flock = () => herd.Flock;
            Log.Info($"dogs: the shepherd of {place.Settlement?.Name} has his dog");
        }

        /// <summary>A hunting party's dog at its leader (the hunters' own spawn spot: they appear out of view).</summary>
        public Dog SpawnPackDog(Agent leader, Vec3 at, string key)
        {
            if (!BattleSettings.AliveDogs || Item == null || _dogs.Count >= Max + 4) return null;
            Dog d = Spawn(key, Role.Pack, at.AsVec2, Mission.MainAgent, true);
            if (d != null) d.Leader = leader;
            return d;
        }

        /// <summary>Points a hunting dog at a beast (null: back to heel).</summary>
        /// <summary>R-145 (farm_livestock_sounds): one of native's dog calls at a dog (LivestockRules.Call: dog/idle, dog/idle_2).</summary>
        public static void Bark(Agent dog)
        {
            if (dog == null || !dog.IsActive() || Mission.Current == null) return;
            try
            {
                int id = SoundEvent.GetEventIdFromString(LivestockRules.Call("dog", Barks++));
                if (id >= 0) Mission.Current.MakeSound(id, dog.Position, false, true, dog.Index, -1);
            }
            catch (Exception) { }
        }

        /// <summary>R-145: the barks made (tests).</summary>
        public static int Barks { get; private set; }

        public static void Chase(Dog d, Agent target)
        {
            if (d != null) d.ChaseTarget = target;
        }

        private Dog Spawn(string key, Role role, Vec2 near, Agent me, bool anyView)
        {
            Vec3 at = Vec3.Invalid;
            for (int k = 0; k < 6 && !at.IsValid; k++)
            {
                Vec2 c = near + new Vec2((float)_rng.NextDouble() - 0.5f, (float)_rng.NextDouble() - 0.5f) * (k == 0 ? 2f : 8f);
                Vec3 g = OnNavmesh(c);
                if (!g.IsValid) continue;
                if (!anyView && !Hidden(g)) continue;
                at = g;
            }
            if (!at.IsValid) return null;
            try
            {
                Vec2 dir = new Vec2((float)_rng.NextDouble() - 0.5f, (float)_rng.NextDouble() - 0.5f);
                dir = dir.IsNonZero() ? dir.Normalized() : new Vec2(0f, 1f);
                Agent a = Mission.SpawnMonster(new EquipmentElement(Item), EquipmentElement.Invalid, in at, in dir);
                if (a == null) return null;
                if (PopIn.PopLog.On) PopIn.PopLog.Came("animal", a, 0.8f);   // (the pop-in gate)
                a.SetAgentFlags(a.GetAgentFlags() & ~AgentFlag.CanWander);
                a.SetMaximumSpeedLimit(1.4f, false);
                var d = new Dog { Agent = a, Role = role, Key = key, NextMove = _t + 3f + (float)_rng.NextDouble() * 6f };
                _dogs.Add(d);
                _of[a] = d;
                Spawned++;
                return d;
            }
            catch (Exception e)
            {
                Log.Info($"dogs: a dog could not be spawned: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        // ---------------------------------------------------------------- what a dog does

        private void ThinkSome(Agent me)
        {
            int n = _dogs.Count;
            for (int k = 0, done = 0; k < n && done < 3; k++)
            {
                _cursor = (_cursor + 1) % n;
                Dog d = _dogs[_cursor];
                if (_t < d.NextThink || !d.Agent.IsActive()) continue;
                done++;
                switch (d.Role)
                {
                    case Role.Village: Village(d, me); break;
                    case Role.Herd: HerdWork(d); break;
                    case Role.Pack: Pack(d); break;
                }
            }
        }

        private void Village(Dog d, Agent me)
        {
            d.NextThink = _t + 0.5f;
            Vec2 at = d.Agent.Position.AsVec2;
            if (_t < d.MeetUntil) return;
            Agent stranger = Stranger(at, d.Village);
            if (stranger != null && _t > d.MeetCooldown)
            {
                // Met: up to 5 m off the stranger, facing him, for a few seconds.
                Vec2 to = stranger.Position.AsVec2 - at;
                float dist = to.Length;
                Vec2 stop = dist > 5f ? at + to * ((dist - 5f) / dist) : at;
                Go(d, stop, 4f, (stranger.Position.AsVec2 - stop).RotationInRadians);
                d.MeetUntil = _t + 5f + 3f * (float)_rng.NextDouble();
                d.MeetCooldown = d.MeetUntil + 30f;
                Meetings++;
                // R-145 farm_livestock_sounds: the dog barks at the stranger (native's dog idle calls; the bark this class waited for)
                if (BattleSettings.FarmLivestockSounds) Bark(d.Agent);
                return;
            }
            if (_t < d.NextMove) return;
            bool night = WildlifeLogic.IsNight;
            d.NextMove = _t + (night ? 60f : 15f + 25f * (float)_rng.NextDouble());
            Vec2 home = night ? d.Homes[0] : d.Homes[_rng.Next(d.Homes.Count)];
            Go(d, home + new Vec2((float)_rng.NextDouble() - 0.5f, (float)_rng.NextDouble() - 0.5f) * 4f, night ? 1.2f : 1.6f, null);
        }

        /// <summary>The player or one of their men within range, unless the village's notables like the player.</summary>
        private Agent Stranger(Vec2 at, Settlement village)
        {
            if (village != null && village.Notables.Any(n => n.GetRelationWithPlayer() >= 10f)) return null;
            Agent me = Mission.MainAgent;
            if (me != null && (me.Position.AsVec2 - at).Length < StrangerRange) return me;
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp == null) return null;
            foreach (Agent a in pp.PlayerMen)
            {
                if ((a.Position.AsVec2 - at).Length < StrangerRange) return a;
            }
            return null;
        }

        private void HerdWork(Dog d)
        {
            d.NextThink = _t + 1.5f;
            Agent man = d.Leader;
            if (man == null || !man.IsActive()) return;
            List<Agent> flock = d.Flock?.Invoke()?.Where(a => a != null && a.IsActive()).ToList();
            if (flock == null || flock.Count == 0) { Go(d, man.Position.AsVec2 + new Vec2(2.5f, 2.5f), 2f, null); return; }
            Vec2 c = Vec2.Zero;
            foreach (Agent a in flock) c += a.Position.AsVec2;
            c *= 1f / flock.Count;
            float r = flock.Max(a => (a.Position.AsVec2 - c).Length);
            Vec2 away = c - man.Position.AsVec2;
            away = away.LengthSquared > 1f ? away.Normalized() : new Vec2(1f, 0f);
            // the far side of the flock from its man, swinging from flank to flank
            float swing = (float)Math.Sin(_t * 0.15f) * 0.9f;
            Vec2 side = away.TransformToParentUnitF(new Vec2((float)Math.Sin(swing), (float)Math.Cos(swing)));
            Go(d, c + side * (r + 4f), 3f, null);
            // R-145 farm_livestock_sounds: now and then the herd dog gives tongue at its flock, heard only near (LivestockRules.CallNear)
            if (BattleSettings.FarmLivestockSounds && _t > d.MeetCooldown && Agent.Main != null &&
                (d.Agent.Position.AsVec2 - Agent.Main.Position.AsVec2).Length < LivestockRules.CallNear && _rng.NextDouble() < 0.12)
            {
                Bark(d.Agent);
                d.MeetCooldown = _t + 20f + 15f * (float)_rng.NextDouble();
            }
        }

        private void Pack(Dog d)
        {
            d.NextThink = _t + 0.4f;
            if (d.ChaseTarget != null && d.ChaseTarget.IsActive())
            {
                Go(d, d.ChaseTarget.Position.AsVec2, 8.5f, null);
                return;
            }
            d.ChaseTarget = null;
            Agent man = d.Leader;
            if (man == null || !man.IsActive()) return;
            Vec2 at = d.Agent.Position.AsVec2, mp = man.Position.AsVec2;
            float dist = (at - mp).Length;
            if (dist < 6f && _t < d.NextMove) return;
            d.NextMove = _t + 4f + 4f * (float)_rng.NextDouble();
            float a = (float)(_rng.NextDouble() * Math.PI * 2);
            Go(d, mp + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * (3f + 4f * (float)_rng.NextDouble()), dist > 15f ? 6f : 2.5f, null);
        }

        private void Go(Dog d, Vec2 to, float speed, float? face)
        {
            Vec3 at = OnNavmesh(to);
            if (!at.IsValid) return;
            d.Agent.SetMaximumSpeedLimit(speed, false);
            var wp = new WorldPosition(Mission.Scene, at);
            if (face.HasValue) d.Agent.SetScriptedPositionAndDirection(ref wp, face.Value, false);
            else d.Agent.SetScriptedPosition(ref wp, false);
        }

        // ---------------------------------------------------------------- the rest

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (affected == null || !_of.TryGetValue(affected, out Dog d)) return;
            Forget(d);
            if (state != AgentState.Killed && state != AgentState.Unconscious) return;
            Agent by = affector?.RiderAgent ?? affector;
            if (by == null || !WorkerMarshal.IsMain(by) || d.Village == null) return;
            try
            {
                if (d.Village.MapFaction != null) ChangeCrimeRatingAction.Apply(d.Village.MapFaction, 2f, true);
                foreach (Hero n in d.Village.Notables) ChangeRelationAction.ApplyPlayerRelation(n, -1, false, false);
                InformationManager.DisplayMessage(new InformationMessage($"You killed a dog of {d.Village.Name}. Its people won't forget it.", Colors.Red));
                Log.Info($"dogs: the player killed a dog of {d.Village.Name}");
            }
            catch (Exception e) { Log.Info($"dogs: the dog's death failed: {e.Message}"); }
        }

        private void Forget(Dog d)
        {
            _dogs.Remove(d);
            if (d.Agent != null) _of.Remove(d.Agent);
            // A village dog's place is planned again when the player comes back; a herd dog's with its man.
            if (!_dogs.Any(x => x.Key == d.Key)) _keys.Remove(d.Key);
        }

        private void Remove(Dog d)
        {
            Forget(d);
            try { if (d.Agent.IsActive()) PopIn.PopLog.FadeOut("animal", d.Agent, true, true, 0.8f); }
            catch (Exception) { }
        }

        private void Clear()
        {
            foreach (Dog d in _dogs.ToList()) Remove(d);
            _dogs.Clear();
            _of.Clear();
            _keys.Clear();
        }

        private static bool Hidden(Vec3 p) => Party.PartyPresence.Instance?.Hidden(p) ?? true;

        private Vec3 OnNavmesh(Vec2 p)
        {
            Scene scene = Mission.Scene;
            float h = scene.GetTerrainHeight(p, true);
            var face = PathFaceRecord.NullFaceRecord;
            Vec3 at = new Vec3(p.x, p.y, h + 0.3f);
            scene.GetNavMeshFaceIndex(ref face, at, true);
            return face.IsValid() ? at : Vec3.Invalid;
        }

        protected override void OnEndMission()
        {
            _dogs.Clear();
            _of.Clear();
            _keys.Clear();
        }
    }
}
