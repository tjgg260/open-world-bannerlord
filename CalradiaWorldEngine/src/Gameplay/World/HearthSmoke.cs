using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// hearth_smoke (R-121 light, item 4): thin smoke over the roofs of Vlandia's houses, so that a village a few hundred metres off reads
    /// as lived in. None of native's twelve Vlandian houses has a chimney (checked mesh by mesh, 2026-11-22): a hall of the time let its
    /// smoke out through the thatch near the ridge, so the emitter sits on the ridge, a third of the way from its middle to one end.
    /// - Where: the houses in native_props_&lt;scene&gt;.tsv, read on a worker at the mission's start; ridge points from the meshes (Roofs).
    /// - When: a share of the houses by the hour (cooking in the morning and the evening), each house by its own fixed roll.
    /// - Cost: one native effect (hearth_smoke_prefab) on at most hearth_smoke_max houses within hearth_smoke_radius of
    ///   the player, two entities made per second at most, none while more than hearth_smoke_battle_agents agents are about.
    /// </summary>
    public sealed class HearthSmoke : MissionBehavior
    {
        /// <summary>"fx~&lt;name&gt;" = a library effect by name on an empty entity. (A prefab that carries its effect inline draws nothing
        /// when made at run time, SMOKE_OFFLINE.md; one that refers to the library does.)</summary>
        private const string Library = "fx~";
        private string _prefab = "";
        private bool _known;
        private int _told;

        /// <summary>Per house prefab: the ridge's height, and its point a third of the way to one end (the mesh's own metres).</summary>
        private static readonly Dictionary<string, Vec3> Roofs = new Dictionary<string, Vec3>
        {
            ["european_village_house_a"] = new Vec3(4.5f, 0f, 9.4f),
            ["european_village_house_b"] = new Vec3(3.2f, 0f, 10.6f),
            ["european_village_house_c"] = new Vec3(-1.5f, 0f, 8.0f),
            ["european_village_house_d"] = new Vec3(-1.5f, 0f, 8.0f),
            ["european_village_house_f"] = new Vec3(5.4f, 0.1f, 11.4f),
            ["european_city_house_a"] = new Vec3(0f, 7.0f, 16.6f),
            ["european_city_house_b"] = new Vec3(0f, 7.6f, 16.4f),
            ["european_city_house_c"] = new Vec3(4.3f, 2.4f, 16.6f),
            ["european_city_house_d"] = new Vec3(-1.3f, 6.2f, 16.3f),
            ["european_city_house_e"] = new Vec3(5.1f, 6.4f, 15.9f),
            ["european_city_house_f"] = new Vec3(3.1f, 1.5f, 16.4f),
            ["european_city_house_g"] = new Vec3(2.2f, 2.8f, 9.8f),
        };

        private struct House { public Vec3 At; public int Roll; }
        private sealed class Fire { public int House; public GameEntity Entity; public float Dying = -1f; }

        private volatile House[] _houses;
        private Task _read;
        private readonly List<Fire> _fires = new List<Fire>();
        private bool[] _burning;
        private float _scanIn = 2f, _logIn = 15f;
        private int _made, _removed;
        private bool _missing;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (_missing || Mission.Scene == null || (_read == null && !BattleSettings.HearthSmoke)) return;
            if (_read == null)
            {
                string tsv = Path.Combine(WorldData.Root, $"native_props_{Mission.SceneName}.tsv");
                if (!File.Exists(tsv) || false) { _missing = true; Log.Info("hearth smoke: off (no house list)"); return; }
                _read = Task.Run(() => Read(tsv));
                return;
            }
            House[] houses = _houses;
            if (houses == null) return;
            if (_burning == null) _burning = new bool[houses.Length];
            for (int i = _fires.Count - 1; i >= 0; i--)
            {
                Fire f = _fires[i];
                if (f.Dying < 0f || (f.Dying -= dt) > 0f) continue;
                f.Entity.Remove(0);
                _burning[f.House] = false;
                _fires.RemoveAt(i);
                _removed++;
            }
            if ((_logIn -= dt) <= 0f) { _logIn = 60f; Log.Info($"hearth smoke: {_fires.Count} fires of {houses.Length} houses known ({_made} made, {_removed} out so far); hour {Hour():F1}, share {Share(Hour())} %"); }
            if ((_scanIn -= dt) > 0f) return;
            _scanIn = 1f;
            Agent me = Mission.MainAgent;
            if (me == null) return;
            string want = BattleSettings.HearthSmokePrefab;
            if (want != _prefab)
            {
                // (live: another effect takes over once the old one's entities are gone)
                _prefab = want;
                foreach (Fire f in _fires) if (f.Dying < 0f) { f.Entity.PauseParticleSystem(false); f.Dying = 0.5f; }
                _known = _prefab.StartsWith(Library, StringComparison.Ordinal) || GameEntity.PrefabExists(_prefab);
                Log.Info($"hearth smoke: effect {_prefab}{(_known ? "" : " NOT FOUND")}");
                return;
            }
            bool battle = !BattleSettings.HearthSmoke || Mission.Agents.Count > BattleSettings.HearthSmokeBattleAgents;   // (live: off lets the fires burn out)
            Vec2 at = me.Position.AsVec2;
            float r = BattleSettings.HearthSmokeRadius, r2 = r * r, out2 = (r + 60f) * (r + 60f);
            int share = Share(Hour()), live = 0;
            for (int i = 0; i < _fires.Count; i++)
            {
                Fire f = _fires[i];
                if (f.Dying >= 0f) continue;
                bool far = (houses[f.House].At.AsVec2 - at).LengthSquared > out2;
                // (its particles stop and the entity goes once the last ones have faded: no puff that blinks out)
                if (battle || far || houses[f.House].Roll >= share) { f.Entity.PauseParticleSystem(false); f.Dying = 8f; }
                else live++;
            }
            if (battle || !_known) return;
            for (int n = 0; n < 2 && live < BattleSettings.HearthSmokeMax; n++, live++) if (!Light(houses, at, r2, share)) return;
        }

        private GameEntity Make(MatrixFrame frame)
        {
            if (!_prefab.StartsWith(Library, StringComparison.Ordinal)) return GameEntity.Instantiate(Mission.Scene, _prefab, frame);
            GameEntity e = GameEntity.CreateEmpty(Mission.Scene);
            if (e == null) return null;
            e.SetGlobalFrame(in frame);
            MatrixFrame local = MatrixFrame.Identity;
            ParticleSystem p = ParticleSystem.CreateParticleSystemAttachedToEntity(_prefab.Substring(Library.Length), e, ref local);
            if (p != null)
            {
                p.SetRuntimeEmissionRateMultiplier(BattleSettings.HearthSmokeRate);
                return e;
            }
            e.Remove(0);
            return null;
        }

        private bool Light(House[] houses, Vec2 at, float r2, int share)
        {
            int best = -1;
            float bestD = r2;
            for (int i = 0; i < houses.Length; i++)
            {
                if (_burning[i] || houses[i].Roll >= share) continue;
                float d = (houses[i].At.AsVec2 - at).LengthSquared;
                if (d < bestD) { bestD = d; best = i; }
            }
            if (best < 0) return false;
            var frame = new MatrixFrame(Mat3.Identity, houses[best].At + new Vec3(0f, 0f, 0.6f));
            GameEntity e = Make(frame);
            if (e == null) { _known = false; return false; }
            _burning[best] = true;
            _made++;
            if (_told++ % 10 == 0) Log.Info($"hearth smoke: {_prefab} at ({houses[best].At.x:F1},{houses[best].At.y:F1},{houses[best].At.z:F1}), {bestD:F0} m2 off, entity {e.Name}, {e.ChildCount} children, {e.GetComponentCount(GameEntity.ComponentType.ParticleSystemInstanced)} particle systems, ground {Mission.Scene.GetGroundHeightAtPosition(houses[best].At):F1}");
            _fires.Add(new Fire { House = best, Entity = e });
            return true;
        }

        private static float Hour() => AtmosphereDirector.Current?.Sky.Hour ?? 12f;

        /// <summary>How many houses of a hundred have a fire that shows: breakfast, supper, a few by day, banked fires at night.</summary>
        public static int Share(float hour) => hour < 4.5f ? 20 : hour < 5.5f ? 45 : hour < 8.5f ? 70 : hour < 11f ? 35 : hour < 13.5f ? 45 : hour < 16.5f ? 25 : hour < 21f ? 80 : 40;

        private void Read(string tsv)
        {
            try
            {
                var inv = CultureInfo.InvariantCulture;
                var list = new List<House>();
                foreach (string line in File.ReadLines(tsv))
                {
                    if (!line.StartsWith("prefab\teuropean_", StringComparison.Ordinal)) continue;
                    string[] f = line.Split('\t');
                    if (f.Length < 14 || !Roofs.TryGetValue(f[1], out Vec3 roof)) continue;
                    float v(int i) => float.Parse(f[i], inv);
                    // (the row's columns 5-13: the s, f and u axes, scale and mirroring included)
                    var p = new Vec3(v(2) + roof.x * v(5) + roof.y * v(8) + roof.z * v(11),
                                     v(3) + roof.x * v(6) + roof.y * v(9) + roof.z * v(12),
                                     v(4) + roof.x * v(7) + roof.y * v(10) + roof.z * v(13));
                    uint h = (uint)((int)(p.x * 10f) * 73856093) ^ (uint)((int)(p.y * 10f) * 19349663);
                    list.Add(new House { At = p, Roll = (int)((h >> 7) % 100u) });
                }
                Log.Info($"hearth smoke: {list.Count} houses in {Path.GetFileName(tsv)}");
                _houses = list.ToArray();
            }
            catch (Exception e) { Log.Info($"hearth smoke: failed to read: {e.Message}"); }
        }
    }
}
