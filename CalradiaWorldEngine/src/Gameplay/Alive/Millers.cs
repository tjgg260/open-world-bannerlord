using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Wilderness;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// A miller carries his flour (ALIVE_WORLD 2.5f; battle_settings alive_millers, with wilderness). At each of the country's mills
    /// near the player, by day while its village is at peace, one of the village's men shoulders a sack (the native carrying walk and the
    /// bed-roll stand-in <see cref="AlivePeople.Kind.Carrier"/> uses for loads) and walks between the mill and a point
    /// <see cref="Leg"/> m off towards the village, waits a few seconds at each end, and goes again. He appears out of the player's
    /// sight and goes at dusk, when the village is raided, or when the player has left. (The standing hands of the mill are
    /// WildernessLife's; whether the mill's own sails turn is the native WindMill script's.)
    /// </summary>
    public class Millers : MissionLogic
    {
        public const float Leg = 55f, ShowMetres = 450f, KeepMetres = 650f, Every = 2f, Wait = 8f;

        private sealed class Miller
        {
            public WildSite Site;
            public Agent Agent;
            public Vec2 Far, Near;
            public bool Out;
            public float WaitUntil;
        }

        private readonly Dictionary<string, Miller> _millers = new Dictionary<string, Miller>();
        private float _timer = 2f, _t;

        public static Millers Instance => Mission.Current?.GetMissionBehavior<Millers>();
        public int Working => _millers.Values.Count(m => m.Agent != null && m.Agent.IsActive());
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        protected override void OnEndMission() => Clear();

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = Every;
            try { Update(); }
            catch (Exception e)
            {
                Log.Info($"millers: {e.GetType().Name}: {e.Message}");
                _timer = 30f;
            }
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            if (!BattleSettings.AliveMillers || !BattleSettings.Wilderness || me == null || !me.IsActive() || Campaign.Current == null || Interiors.Interiors.IsInside) { Clear(); return; }
            Vec2 here = me.Position.AsVec2;
            bool day = !Weather.Darkness.IsDark;
            foreach (string id in _millers.Keys.ToList())
            {
                Miller m = _millers[id];
                bool peace = m.Site.Owner?.IsVillage != true || m.Site.Owner.Village.VillageState == Village.VillageStates.Normal;
                if (!day || !peace || (m.Site.At - here).Length > KeepMetres || m.Agent == null || !m.Agent.IsActive())
                {
                    Drop(m);
                    _millers.Remove(id);
                }
            }
            if (!day) return;
            foreach (WildSite s in WildSites.Near(Mission.SceneName, here, ShowMetres).Where(x => x.Kind == "mill"))
            {
                if (_millers.ContainsKey(s.Id)) continue;
                Settlement owner = s.Owner;
                if (owner == null || owner.IsVillage && owner.Village.VillageState != Village.VillageStates.Normal) continue;
                Vec2 towards = (LivingWorld.MapToScene(owner.Position.ToVec2()) - s.At);
                Vec2 dir = towards.LengthSquared > 1f ? towards.Normalized() : new Vec2(1f, 0f);
                Vec2 far = s.At + dir * Leg;
                if (!Ambush.Hiding.OnNavmesh(Mission.Scene, s.At + dir * 3f, out Vec3 start) || !Ambush.Hiding.OnNavmesh(Mission.Scene, far, out Vec3 end)) continue;
                if (!Alive.AlivePeople.Hidden(start)) continue;   // appears out of sight
                Agent a = AlivePeople.Spawn(Mission, owner, AlivePeople.Kind.Carrier, start, dir, true, load: CarryLoads.Sack);   // (carry_loads: the miller keeps his sack stand-in)
                if (a == null) continue;
                var m = new Miller { Site = s, Agent = a, Far = end.AsVec2, Near = start.AsVec2, Out = true, WaitUntil = _t };
                _millers[s.Id] = m;
                Go(m, end.AsVec2);
                Log.Info($"millers: a miller of {owner.Name} carries a sack from the mill {s.Id} ({Leg:F0} m)");
            }
            foreach (Miller m in _millers.Values)
            {
                if (_t < m.WaitUntil) continue;
                Vec2 target = m.Out ? m.Far : m.Near;
                if ((m.Agent.Position.AsVec2 - target).Length < 3.5f)
                {
                    m.Out = !m.Out;
                    m.WaitUntil = _t + Wait;
                    m.Agent.DisableScriptedMovement();
                    continue;
                }
                Go(m, target);
            }
        }

        private static void Go(Miller m, Vec2 to)
        {
            if (!Ambush.Hiding.OnNavmesh(Mission.Current.Scene, to, out Vec3 pos)) return;
            var wp = new WorldPosition(Mission.Current.Scene, pos);
            m.Agent.SetScriptedPosition(ref wp, false);
        }

        private static void Drop(Miller m)
        {
            try { if (m.Agent != null && m.Agent.IsActive()) m.Agent.FadeOut(false, true); } catch (Exception) { }
            m.Agent = null;
        }

        private void Clear()
        {
            foreach (Miller m in _millers.Values) Drop(m);
            _millers.Clear();
        }
    }
}
