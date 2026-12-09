using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The shore of a fishing village (ALIVE_WORLD.md 7.2, alive_fishing_shore): when the player comes within 400 m of a
    /// village whose produce is fish, a smoking rack, two nets on poles, a fishing hut and a few barrels are set along
    /// the bank nearest the village (found as the fishing spot finds it: the water's edge by the terrain and the water
    /// plane), and taken away again beyond 700 m. Native props only (fish_smoker_a, fishnet_a/b, hut_b_fishing,
    /// merchandise_fish_barrel_a).
    /// </summary>
    public sealed class ShoreDressing : MissionLogic
    {
        private float _t, _next;
        private readonly Dictionary<string, List<GameEntity>> _dressed = new Dictionary<string, List<GameEntity>>();

        public int Villages => _dressed.Count;
        public int Props => _dressed.Values.Sum(l => l.Count);

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_t < _next) return;
            _next = _t + 3f;
            try
            {
                Agent me = Mission.MainAgent;
                if (!BattleSettings.AliveFishingShore || me == null || Campaign.Current == null) { if (_dressed.Count > 0) Clear(); return; }
                Vec2 p = me.Position.AsVec2;
                foreach (string id in _dressed.Keys.ToList())
                {
                    Settlement s = Settlement.Find(id);
                    if (s == null || (Scene(s) - p).Length > 700f) Remove(id);
                }
                foreach (Settlement v in Settlement.All.Where(s => s.IsVillage && s.Village.VillageType != null && s.Village.VillageType.StringId.IndexOf("fish", StringComparison.OrdinalIgnoreCase) >= 0 && !_dressed.ContainsKey(s.StringId)))
                {
                    if ((Scene(v) - p).Length < 400f) Dress(v);
                }
            }
            catch (Exception e)
            {
                Log.Info($"shore dressing: {e.GetType().Name}: {e.Message}");
                _next = _t + 30f;
            }
        }

        private static Vec2 Scene(Settlement s) => LivingWorld.MapToScene(s.Position.ToVec2());

        private void Dress(Settlement v)
        {
            Fishing f = Fishing.Instance;
            var list = new List<GameEntity>();
            _dressed[v.StringId] = list;
            if (f == null || !f.WaterEdge(Scene(v), 220f, out Vec2 bank, out Vec2 toWater))
            {
                Log.Info($"shore dressing: no water edge within 220 m of {v.Name}");
                return;
            }
            Vec2 along = toWater.LeftVec();
            var rnd = new Random(v.StringId.GetHashCode());
            string[] kit = { "fish_smoker_a", "fishnet_a", "hut_b_fishing", "merchandise_fish_barrel_a", "fishnet_b", "merchandise_fish_barrel_a" };
            for (int i = 0; i < kit.Length; i++)
            {
                Vec2 at = bank - toWater * (1.5f + (i % 3) * 1.2f) + along * ((i - 2.5f) * 4.5f);
                float yaw = (float)Math.Atan2(toWater.y, toWater.x) + (float)(rnd.NextDouble() - 0.5) * 0.6f;
                MatrixFrame fr = MatrixFrame.Identity;
                fr.rotation.RotateAboutUp(yaw);
                fr.origin = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true));
                try
                {
                    GameEntity e = GameEntity.Instantiate(Mission.Scene, kit[i], fr);
                    if (e != null) list.Add(e);
                }
                catch (Exception ex)
                {
                    Log.Info($"shore dressing: {kit[i]}: {ex.Message}");
                }
            }
            Log.Info($"shore dressing: {v.Name}'s shore: {list.Count} props at ({bank.x:F0},{bank.y:F0})");
        }

        private void Remove(string id)
        {
            if (!_dressed.TryGetValue(id, out var list)) return;
            foreach (GameEntity e in list) { try { e?.Remove(0); } catch (Exception) { } }
            _dressed.Remove(id);
        }

        private void Clear()
        {
            foreach (string id in _dressed.Keys.ToList()) Remove(id);
        }

        protected override void OnEndMission() => Clear();
    }
}
