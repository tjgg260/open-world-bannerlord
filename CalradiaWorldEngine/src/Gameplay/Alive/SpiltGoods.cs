using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// A beaten caravan's goods lie where it fell (ALIVE_WORLD 8.2c; battle_settings caravan_spill). When a battle ends with a caravan
    /// (or a village party taking goods to market) on the losing side, native's own scattered-goods prop
    /// (caravan_scattered_goods_prop, villager_scattered_goods_prop: what CaravanBattleMissionHandler lays behind a caravan's
    /// formation) is set where the fight was, for <see cref="Days"/> days. It is placed when the player comes within
    /// <see cref="ShowMetres"/> and out of view, and taken up beyond <see cref="KeepMetres"/> and when its days are done.
    /// Not saved: a load forgets the spills.
    /// </summary>
    public class SpiltGoods : MissionLogic
    {
        public const double Days = 3.0;
        public const float ShowMetres = 350f, KeepMetres = 550f, Every = 3f;
        public const int MaxSpills = 12;

        private sealed class Spill
        {
            public Vec2 Map;
            public string Prefab;
            public double Until;
            public GameEntity Entity;
        }

        private static readonly List<Spill> Spills = new List<Spill>();
        private float _timer = 2f;
        private bool _listening;

        public static SpiltGoods Instance => Mission.Current?.GetMissionBehavior<SpiltGoods>();
        public int Lying => Spills.Count(s => s.Entity != null);
        public static int Recorded { get; private set; }
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void AfterStart()
        {
            if (_listening || Campaign.Current == null) return;
            _listening = true;
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        }

        protected override void OnEndMission()
        {
            if (_listening && Campaign.Current != null) { try { CampaignEvents.MapEventEnded.ClearListeners(this); } catch (Exception) { } }
            _listening = false;
            foreach (Spill s in Spills) Lift(s);
            Spills.Clear();
        }

        private void OnMapEventEnded(MapEvent e)
        {
            try
            {
                if (!BattleSettings.CaravanSpill || e == null || !e.HasWinner || e.IsRaid || e.IsSiegeAssault) return;
                MapEventSide lost = e.GetMapEventSide(e.DefeatedSide);
                if (lost == null) return;
                string prefab = null;
                foreach (MapEventParty p in lost.Parties)
                {
                    MobileParty m = p?.Party?.MobileParty;
                    if (m == null) continue;
                    if (m.IsCaravan) { prefab = "caravan_scattered_goods_prop"; break; }
                    if (m.IsVillager) prefab = "villager_scattered_goods_prop";
                }
                if (prefab == null) return;
                if (Spills.Count >= MaxSpills) { Lift(Spills[0]); Spills.RemoveAt(0); }
                Spills.Add(new Spill { Map = e.Position.ToVec2(), Prefab = prefab, Until = CampaignTime.Now.ToDays + Days });
                Recorded++;
                Log.Info($"alive: a beaten {(prefab.StartsWith("caravan") ? "caravan" : "village party")}'s goods lie at ({e.Position.X:F0},{e.Position.Y:F0})");
            }
            catch (Exception ex) { Log.Info($"alive: spilt goods not recorded: {ex.GetType().Name}: {ex.Message}"); }
        }

        public override void OnMissionTick(float dt)
        {
            if ((_timer -= dt) > 0f) return;
            _timer = Every;
            try
            {
                Agent me = Mission.MainAgent;
                if (me == null || !me.IsActive() || Campaign.Current == null) return;
                double now = CampaignTime.Now.ToDays;
                Vec2 here = me.Position.AsVec2;
                foreach (Spill s in Spills.ToList())
                {
                    Vec2 at = LivingWorld.MapToScene(s.Map);
                    float d = (at - here).Length;
                    if (now > s.Until) { Lift(s); Spills.Remove(s); continue; }
                    if (s.Entity != null) { if (d > KeepMetres) Lift(s); continue; }
                    if (d > ShowMetres || !BattleSettings.CaravanSpill) continue;
                    float ground = Mission.Scene.GetTerrainHeight(at, true);
                    float water = Mission.Scene.GetWaterLevelAtPosition(at, true, true);
                    if (water > -1000f && water > ground - 0.2f) continue;   // (not in a river)
                    var p = new Vec3(at.x, at.y, ground);
                    if (!AlivePeople.Hidden(p) || !GameEntity.PrefabExists(s.Prefab)) continue;
                    MatrixFrame f = MatrixFrame.Identity;
                    f.rotation.RotateAboutUp((float)((s.Map.x * 7.3 + s.Map.y * 3.1) % (2 * Math.PI)));
                    f.origin = p;
                    s.Entity = GameEntity.Instantiate(Mission.Scene, s.Prefab, f, true);
                }
            }
            catch (Exception e)
            {
                Log.Info($"alive: spilt goods: {e.GetType().Name}: {e.Message}");
                _timer = 30f;
            }
        }

        private static void Lift(Spill s)
        {
            if (s.Entity == null) return;
            try { s.Entity.Remove(0); } catch (Exception) { }
            s.Entity = null;
        }
    }
}
