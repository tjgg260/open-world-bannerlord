using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Wilderness
{
    /// <summary>
    /// R-88 (tools/design/ROADSIDE_INNS.md), behind battle_settings alive_inn_told: a rider is told of an inn, a relay post or a trading
    /// post when one stands within <see cref="Reach"/> m ahead of him, on his look, with a clear line to it. Without this an inn is shown
    /// within 900 m (WildernessLife) but nothing says so: a rider who looks away from the smoke passes it. The same sight rule as
    /// Places' shrines and lookouts (alive_places_saddle, run 20261113_064420): within 75 degrees of his look, and either the site's
    /// near face or a point over its middle in clear sight (the middle alone sat inside a building's own walls). One a second, each
    /// site once a session. Not yet: the site pencilled on the world map (the map has no wilderness layer).
    /// </summary>
    public class InnTelling : MissionLogic
    {
        public static bool Enabled => BattleSettings.AliveInnTold && BattleSettings.Wilderness;
        public static InnTelling Instance => Mission.Current?.GetMissionBehavior<InnTelling>();

        public const float Reach = Logic.InnRules.TellReach, Nearest = Logic.InnRules.TellNearest;

        private readonly HashSet<string> _told = new HashSet<string>();
        private float _t, _next;
        private int _blocked, _offLook;

        public int Told { get; private set; }
        public string LastTold { get; private set; } = "";
        public string LastToldId { get; private set; } = "";
        /// <summary>Tests: how far the last one told was, and the counts passed over (no clear line, off his look).</summary>
        public float LastToldMetres { get; private set; }
        public string Report => $"told {Told}, line blocked {_blocked}, off his look {_offLook}";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_t < _next) return;
            _next = _t + 1f;
            if (!Enabled || Campaign.Current == null) return;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive() || Mission.Mode == MissionMode.Battle || Mission.Mode == MissionMode.Conversation || Interiors.Interiors.IsInside) return;
            try { Tell(me); }
            catch (Exception e)
            {
                Log.Info($"inn telling: {e.GetType().Name}: {e.Message}");
                _next = _t + 30f;
            }
        }

        private void Tell(Agent me)
        {
            Vec2 p = me.Position.AsVec2;
            Vec2 look = me.LookDirection.AsVec2;
            if (look.LengthSquared < 0.0001f) return;
            look = look.Normalized();
            foreach (WildSite s in WildSites.Near(Mission.SceneName, p, Reach).OrderBy(x => (x.At - p).LengthSquared))
            {
                if (s.Kind != "inn" && s.Kind != "relay_post" && s.Kind != "trading_post") continue;
                if (_told.Contains(s.Id)) continue;
                // The sight rule is Logic/InnRules.Tell (tested without the game: tools/tests InnRulesTests).
                Logic.InnRules.Telling tell = Logic.InnRules.Tell(p.x, p.y, look.x, look.y, s.At.x, s.At.y, s.Radius);
                if (tell.Result == Logic.InnRules.Sight.TooNear) continue;   // (nearer, he is at it already)
                if (tell.Result != Logic.InnRules.Sight.Told) { _offLook++; continue; }
                string meeting = Alive.MeetingDirector.On ? (s.Kind == "inn" ? "inn" : "place:" + s.Kind) : null;
                if (!Alive.MeetingDirector.May(meeting)) continue;   // (before the ray, which costs more)
                Vec2 to = (s.At - p).Normalized();
                float d = tell.Metres;
                Vec3 eye = me.GetEyeGlobalPosition();
                Vec2 face2 = s.At - to * (s.Radius + 1.5f);
                var face = new Vec3(face2.x, face2.y, Mission.Scene.GetTerrainHeight(face2, true) + 2.5f);
                var top = new Vec3(s.At.x, s.At.y, Mission.Scene.GetTerrainHeight(s.At, true) + 5f);
                bool clear;
                try { clear = Mission.Scene.CheckPointCanSeePoint(eye, face, null) || Mission.Scene.CheckPointCanSeePoint(eye, top, null); }
                catch (Exception) { clear = true; }
                if (!clear) { _blocked++; continue; }
                Alive.MeetingDirector.Told(meeting);
                _told.Add(s.Id);
                Told++;
                string side = tell.Side;
                string owner = s.Owner?.Name?.ToString() ?? "the lord";
                LastTold = Logic.InnRules.Words(s.Kind, side, tell.Paces, owner);
                LastToldId = s.Id;
                LastToldMetres = d;
                InformationManager.DisplayMessage(new InformationMessage(LastTold));
                Log.Info($"inn telling: {s.Id} ({s.Kind}, {s.Template}) at {d:F0} m, {side}");
                return;   // (one a second)
            }
        }
    }
}
