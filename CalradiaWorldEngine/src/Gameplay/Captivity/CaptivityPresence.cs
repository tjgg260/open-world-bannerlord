using System;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Captivity
{
    /// <summary>
    /// The player as a prisoner, in the world. Captivity itself is native (PlayerCaptivity, the prisoner menus over the
    /// world, escape and ransom by their own rules); this puts the player where the captor is:
    /// <list type="bullet">
    /// <item>a party: the player's agent, under AI control, is led along behind the captor's position (caught up out of
    /// sight when it falls far behind), unarmed of its own will;</item>
    /// <item>a settlement: in its dungeon (Interiors.Enter(id, "prison")) when the world has that interior, else at the
    /// settlement's centre.</item>
    /// </list>
    /// When captivity ends the player has their agent back where they stand.
    /// </summary>
    public class CaptivityPresence : MissionLogic
    {
        private const float CatchUp = 60f;

        public static CaptivityPresence Instance => Mission.Current?.GetMissionBehavior<CaptivityPresence>();

        public bool Held { get; private set; }
        public string Where { get; private set; } = "";
        public int Releases { get; private set; }
        public float DistanceToCaptor { get; private set; } = -1f;
        /// <summary>The player has been led along within 40 m of a captor party at some point.</summary>
        public bool WasLed { get; private set; }

        private float _timer;
        private PartyBase _placedFor;

        public override void OnMissionTick(float dt)
        {
            if ((_timer -= dt) > 0f || Campaign.Current == null || OpenWorldCampaignContext.Current == null)
            {
                return;
            }
            _timer = 0.5f;
            bool captive = PlayerCaptivity.IsCaptive && PlayerCaptivity.CaptorParty != null;
            Agent me = Mission.MainAgent;
            if (captive)
            {
                if (me == null || !me.IsActive())
                {
                    Mission.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();   // struck down in the battle that took them
                    me = Mission.MainAgent;
                    if (me == null) return;
                }
                if (!Held)
                {
                    Held = true;
                    _placedFor = null;
                    _placingFor = -1f;
                    me.Controller = AgentControllerType.AI;
                    me.SetMortalityState(Agent.MortalityState.Invulnerable);
                    Log.Info($"captivity: the player is a prisoner of {PlayerCaptivity.CaptorParty.Name}");
                }
                Follow(me, PlayerCaptivity.CaptorParty);
            }
            else if (Held)
            {
                Held = false;
                _placedFor = null;
                _placingFor = -1f;
                DistanceToCaptor = -1f;
                Releases++;
                try
                {
                    if (Gameplay.Interiors.Interiors.IsInside) Gameplay.Interiors.Interiors.Exit();
                }
                catch (Exception e)
                {
                    Log.Info($"captivity: leaving the dungeon failed: {e.Message}");
                }
                if (me != null && me.IsActive())
                {
                    me.Controller = AgentControllerType.Player;
                    me.SetMortalityState(Agent.MortalityState.Mortal);
                }
                Where = "free";
                Log.Info("captivity: free again -- the player has their agent back");
            }
        }

        private void Follow(Agent me, PartyBase captor)
        {
            if (captor.IsSettlement || (captor.IsMobile && captor.MobileParty.CurrentSettlement != null))
            {
                Settlement s = captor.IsSettlement ? captor.Settlement : captor.MobileParty.CurrentSettlement;
                if (_placedFor == captor) return;
                var inside = Gameplay.Interiors.Interiors.Current;
                if (inside != null && inside.SettlementId == s.StringId && inside.LocationId == "prison")
                {
                    Placed(captor, $"{s.Name}'s dungeon");   // in, now or after it streamed in
                    return;
                }
                if (_placingFor < 0f)
                {
                    _placingFor = 0f;
                    var r = Gameplay.Interiors.Interiors.Enter(s.StringId, "prison");
                    if (r == Gameplay.Interiors.EnterResult.Entered) { Placed(captor, $"{s.Name}'s dungeon"); return; }
                    if (r == Gameplay.Interiors.EnterResult.Loading) { Where = $"{s.Name}'s dungeon (loading)"; return; }
                    AtCentre(me, captor, s, r.ToString());
                    return;
                }
                // Still loading: the dungeon may never come (its enter gives up after 60 s, a failed unpack); after 20 s
                // the player is put at the settlement's centre rather than left under AI control.
                if ((_placingFor += 0.5f) > PlaceTimeout) AtCentre(me, captor, s, $"its dungeon not in after {PlaceTimeout:F0} s");
                return;
            }
            if (!captor.IsMobile) return;
            if (Gameplay.Interiors.Interiors.IsInside)
            {
                // The captor marched out of the town that held the player in its dungeon (or took them inside one):
                // out of the interior first (teleporting the agent away left the loader "inside" -- its lighting on, that town's interiors kept,
                // saves at its door, and the release later putting the player back at that door).
                try
                {
                    Gameplay.Interiors.Interiors.Exit();
                }
                catch (Exception e)
                {
                    Log.Info($"captivity: leaving the dungeon failed: {e.Message}");
                }
            }
            _placedFor = null;
            _placingFor = -1f;
            Vec2 at = LivingWorld.MapToScene(captor.MobileParty.Position.ToVec2());
            Vec2 heading = captor.MobileParty.Bearing.LengthSquared > 0.01f ? captor.MobileParty.Bearing.Normalized() : new Vec2(0f, 1f);
            Vec2 slot = at - heading * 6f;   // walked along at the back of the column
            if (!Gameplay.Start.WindowStart.Inside(slot))
            {
                // window_guard: the captor has marched beyond the land the world holds; the prisoner is held where he stands, in it.
                DistanceToCaptor = (me.Position.AsVec2 - at).Length;
                if (!Where.EndsWith("beyond the valley)", StringComparison.Ordinal))
                    Log.Info($"captivity: {captor.Name} is beyond the land at scene ({at.x:F0},{at.y:F0}); the player is held at ({me.Position.x:F0},{me.Position.y:F0})");
                Where = $"with {captor.Name} (held here: the captor is beyond the valley)";
                return;
            }
            float d = (me.Position.AsVec2 - slot).Length;
            DistanceToCaptor = (me.Position.AsVec2 - at).Length;
            if (DistanceToCaptor < 40f) WasLed = true;
            Where = $"with {captor.Name}";
            if (d > CatchUp)
            {
                me.TeleportToPosition(Ground(slot));
            }
            else if (d > 3f)
            {
                WorldPosition wp = new WorldPosition(Mission.Scene, Ground(slot));
                me.SetScriptedPosition(ref wp, false);
            }
        }

        private const float PlaceTimeout = 20f;
        private float _placingFor = -1f;   // seconds waiting for the dungeon to stream in; -1 = not asked yet

        private void Placed(PartyBase captor, string where)
        {
            _placedFor = captor;
            _placingFor = -1f;
            Where = where;
            Log.Info($"captivity: held in {Where}");
        }

        private void AtCentre(Agent me, PartyBase captor, Settlement s, string why)
        {
            Vec2 c = Mission.GetMissionBehavior<NativeSettlementLoader>()?.Centre(s.StringId) ?? Vec2.Invalid;
            if (!c.IsValid) c = LivingWorld.MapToScene(s.Position.ToVec2());
            if (!Gameplay.Start.WindowStart.Inside(c))
            {
                // window_guard: a settlement beyond the land the world holds; the prisoner is held where he stands.
                Log.Info($"captivity: {s.Name} is beyond the land at scene ({c.x:F0},{c.y:F0}); the player is held at ({me.Position.x:F0},{me.Position.y:F0})");
                Placed(captor, $"{s.Name} (held here: it is beyond the valley)");
                return;
            }
            me.TeleportToPosition(Ground(c));
            Placed(captor, $"{s.Name} (no dungeon: {why})");
        }

        private Vec3 Ground(Vec2 p)
        {
            foreach (float r in new[] { 0f, 4f, 8f, 16f, 30f })
            {
                for (int k = 0; k < (r == 0f ? 1 : 8); k++)
                {
                    float a = k * (float)Math.PI / 4f;
                    Vec2 q = p + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                    var face = PathFaceRecord.NullFaceRecord;
                    Vec3 g = new Vec3(q.x, q.y, Mission.Scene.GetTerrainHeight(q, true) + 0.3f);
                    Mission.Scene.GetNavMeshFaceIndex(ref face, g, true);
                    if (face.IsValid()) return g;
                }
            }
            return new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true) + 0.5f);
        }
    }
}
