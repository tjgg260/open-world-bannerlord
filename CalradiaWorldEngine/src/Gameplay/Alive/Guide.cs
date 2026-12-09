using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Roads;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// A guide (WISHLIST_SOCIETY_WAR D.3b; battle_settings ask_guide, with dialogue_ask): "Could someone show us the way to..."
    /// asked of a villager, a headman, a notable or an innkeeper. For a few denars (by the distance) a local walks ahead of the
    /// player along the real road graph (RoadNetwork's route from the road nearest the player to the destination's gate, then
    /// the gate), in a brisk walk, waiting for the player when they fall behind (a call every half minute), pressing on when they
    /// run ahead, and at the gate says so and goes. Lost (140 m behind), a fight, a long talk or the world closing ends it. One
    /// guide at a time. The map is a traveller's sheet without a marker for the player, so a guide is the surest way to a town.
    /// </summary>
    public class Guide : MissionLogic
    {
        public const float WaitBeyond = 28f, LostBeyond = 140f, Speed = 2.4f;

        private Agent _guide;
        private List<Vec2> _points;
        private int _idx;
        private Settlement _dest;
        private float _t, _timer, _lastCall = -100f, _arrivedAt = -1f;

        public static Guide Instance => Mission.Current?.GetMissionBehavior<Guide>();
        public bool Active => _guide != null;
        public Settlement Destination => _dest;
        public static int Guided { get; private set; }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>The price of a guide to a settlement.</summary>
        public static int Price(Settlement dest) =>
            (int)MathF.Clamp(15f + (dest.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).Length * 20f / 8f / 10f, 15f, 120f);

        /// <summary>A guide to <paramref name="dest"/> from where the player stands; null when it is done, else why not.</summary>
        public string Start(Settlement dest, Settlement from)
        {
            Agent me = Mission.MainAgent;
            RoadNetwork net = RoadNetwork.Current;
            if (me == null || !me.IsActive() || dest == null) return "I can't.";
            if (Active) return "I've a guide with me already.";
            if (net == null) return "The roads hereabouts are not well known to me.";
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 here = me.Position.AsVec2;
            RoadNetwork.Node a = net.NearestNode(here, 600f, n => n.Segments.Count > 0);
            RoadNetwork.Node b = net.Nodes.FirstOrDefault(n => n.Settlement == dest.StringId);
            Vec2 end = loader != null ? loader.Centre(dest.StringId) : Vec2.Invalid;
            if (!end.IsValid) end = LivingWorld.MapToScene(dest.Position.ToVec2());
            if (b == null) b = net.NearestNode(end, 500f, n => n.Segments.Count > 0);
            if (a == null || b == null) return "There's no road I know that goes there.";
            List<int> route = a == b ? new List<int>() : net.Route(a.Id, b.Id);
            if (route == null) return "There's no road I know that goes there.";
            var pts = new List<Vec2> { here };
            pts.AddRange(net.RoutePoints(a.Id, route));
            List<Vec3> gates = loader?.GatePositions(dest.StringId);
            pts.Add(gates != null && gates.Count > 0 ? gates.OrderBy(g => (g.AsVec2 - pts[pts.Count - 1]).LengthSquared).First().AsVec2 : end);
            Vec2 fwd = pts.Count > 1 ? (pts[1] - pts[0]) : new Vec2(0f, 1f);
            if (fwd.LengthSquared < 1f) fwd = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2 : new Vec2(0f, 1f);
            fwd = fwd.Normalized();
            Vec2 at = here + fwd * 3f;
            Agent g = AlivePeople.Spawn(Mission, from ?? Settlement.CurrentSettlement ?? Knowledge.LogFacts.Nearest(LivingWorld.SceneToMap(here)), AlivePeople.Kind.Adult,
                                        AlivePeople.Ground(Mission, new Vec3(at.x, at.y, me.Position.z)), -fwd, true);
            if (g == null) return "I'd go with you, but I can't leave my work.";
            g.SetMaximumSpeedLimit(Speed, false);
            _guide = g;
            _points = pts;
            _idx = 1;
            _dest = dest;
            _arrivedAt = -1f;
            _lastCall = _t;
            Guided++;
            Log.Info($"guide: to {dest.Name} -- {pts.Count} points, {route.Count} road segments");
            return null;
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_guide == null || (_timer -= dt) > 0f) return;
            _timer = 0.5f;
            try { Tick(); }
            catch (Exception e)
            {
                Log.Info($"guide: {e.GetType().Name}: {e.Message}");
                End("something went wrong");
            }
        }

        private void Tick()
        {
            Agent me = Mission.MainAgent;
            if (_guide == null || !_guide.IsActive()) { End("the guide is gone"); return; }
            if (me == null || !me.IsActive() || !BattleSettings.AskGuide) { End("the player is gone"); return; }
            if (_arrivedAt >= 0f)
            {
                if (_t - _arrivedAt > 12f) End("arrived");
                return;
            }
            Vec2 gp = _guide.Position.AsVec2, mp = me.Position.AsVec2;
            float d = (gp - mp).Length;
            if (d > LostBeyond) { Say($"You have lost your guide to {_dest.Name}."); End("lost"); return; }
            bool busy = Context.OpenWorldCampaignContext.InPlayerFight || Mission.Mode == MissionMode.Battle || Mission.Mode == MissionMode.Conversation ||
                        Campaign.Current.ConversationManager.IsConversationInProgress || Campaign.Current.CurrentMenuContext != null && !Settlements.SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext);
            if (busy || d > WaitBeyond)
            {
                Stand();
                if (!busy && _t - _lastCall > 25f) { _lastCall = _t; Say($"Your guide calls: \"This way, {Hero.MainHero.FirstName}! {_dest.Name} is not far.\""); }
                return;
            }
            while (_idx < _points.Count - 1 && (_points[_idx] - gp).Length < 4f) _idx++;
            if (_idx >= _points.Count - 1 && (_points[_points.Count - 1] - gp).Length < 8f)
            {
                _arrivedAt = _t;
                Stand();
                Say($"Your guide points: \"There is {_dest.Name}. May the road be kind to you.\"");
                Log.Info($"guide: arrived at {_dest.Name}");
                return;
            }
            // Ahead of the player, not past them: the guide keeps to a few metres in front along the road.
            Vec2 target = _points[Math.Min(_idx + 1, _points.Count - 1)];
            var wp = new WorldPosition(Mission.Scene, AlivePeople.Ground(Mission, new Vec3(target.x, target.y, _guide.Position.z)));
            _guide.SetScriptedPosition(ref wp, false);
        }

        private void Stand()
        {
            var wp = new WorldPosition(Mission.Scene, _guide.Position);
            _guide.SetScriptedPosition(ref wp, false);
        }

        private void End(string why)
        {
            Log.Info($"guide: over ({why})");
            if (_guide != null)
            {
                try { if (_guide.IsActive()) { _guide.DisableScriptedMovement(); _guide.SetMaximumSpeedLimit(-1f, false); _guide.FadeOut(false, true); } }
                catch (Exception) { }
            }
            _guide = null;
            _points = null;
            _dest = null;
        }

        protected override void OnEndMission() => End("the world closed");

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));
    }
}
