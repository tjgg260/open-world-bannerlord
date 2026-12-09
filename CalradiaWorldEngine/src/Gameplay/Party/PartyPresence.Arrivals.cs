using System;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// Parties going into and coming out of settlements where the player can see (battle_settings party_arrivals; audit's "caravans
    /// and lords visibly arriving"). On the campaign a party is at the gate and then in the town. In the world its men walked to that
    /// point, stood in a heap there until the player looked away, and after three minutes vanished anyway; and a party leaving did not
    /// exist until it was out of view, 200 m down the road.
    /// <list type="bullet">
    /// <item><b>In.</b> The men in view walk on at the party's pace, through the gate to the middle of the settlement (a town's market,
    /// a village's square), and stand there spread out; they still leave the world as soon as nobody sees them. The way is
    /// checked once per party, under the A* cap: a shut gate at night leaves them at the gate as before. A scripted move goes
    /// through ReachabilityGuard's checks like any other.</item>
    /// <item><b>Out.</b> A party within <see cref="DepartureReach"/> of the gate it last used, whose men would have to pop in view, has
    /// them come one at a time from just inside the gate, if that spot is hidden from the camera by the wall (one ray a second) and a
    /// straight walk over the navmesh reaches the gate (a shut gate's faces stop it, no path search). They walk up to their places.</item>
    /// </list>
    /// </summary>
    public partial class PartyPresence
    {
        /// <summary>Real seconds an arrival still in view may stand at the market (a caravan unloading) before he goes anyway.</summary>
        private const float ArrivalGiveUp = 600f;
        /// <summary>How near the gate a party counts as just out of it, how far inside it its men start, and the gap between them.</summary>
        private const float DepartureReach = 150f, DepartureInside = 30f, DepartureGap = 0.5f, StayOutReach = 450f, StayOutSeconds = 90f;
        private const int ArrivalPathCap = 16384;

        // ---- tests and logs
        public int ArrivalsSent { get; private set; }
        public int ArrivalsThere { get; private set; }
        public int DeparturesFromGate { get; private set; }

        /// <summary>Where a party's men in view go on to as it enters a settlement: its centre, if a path reaches it from the gate
        /// (Invalid: none, or not into a settlement; they stop at the gate as before).</summary>
        private Vec2 ArrivalInside(Group g, Vec2? towards)
        {
            Settlement s = g.Party.CurrentSettlement;
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            if (s == null || towards == null || s.IsHideout || presence == null || !presence.GateOf(s, out Vec2 centre, out Vec2 gate)) return Vec2.Invalid;
            if (!OnNavmesh(gate, out Vec3 from) || !OnNavmesh(centre, out Vec3 to)) return Vec2.Invalid;
            bool way;
            float metres = 0f;
            using (AStarCapPatch.Scope(ArrivalPathCap))
            {
                var a = new WorldPosition(Mission.Scene, from);
                var b = new WorldPosition(Mission.Scene, to);
                way = Mission.Scene.GetPathDistanceBetweenPositions(ref a, ref b, 0.3f, out metres) && metres > 0f && metres < 1e20f;
            }
            Log.Info($"parties: {g.Party.Name} goes into {s.Name}: {(way ? $"its men in view walk on through the gate, {metres:F0} m to its centre" : "no way from the gate to the centre (shut?): they stop at the gate")}");
            return way ? centre : Vec2.Invalid;
        }

        /// <summary>A man of a party going in: his own place near the centre (a spiral, so they do not all stand on one spot).</summary>
        private void Arrive(Leaver l, Group g, Vec2 centre, int index)
        {
            float angle = index * 2.39996f, radius = 2f + 1.3f * (float)Math.Sqrt(index);
            l.Towards = centre + new Vec2((float)Math.Cos(angle), (float)Math.Sin(angle)) * radius;
            l.Arriving = true;
            l.Pace = Math.Max(1.4f, g.Speed * 1.15f + 0.3f);
            ArrivalsSent++;
        }

        /// <summary>One man going in, one update (UpdateLeaving; still in view).</summary>
        private void ArrivalStep(Leaver l, Agent a)
        {
            Vec2 goal = l.Towards.Value;
            if (l.Arrived) return;
            if ((a.Position.AsVec2 - goal).Length < 4f)
            {
                l.Arrived = true;
                ArrivalsThere++;
                return;
            }
            if (l.Target.IsValid) return;   // (one move: the engine walks him the whole way, the guard watches it)
            if (!OnNavmesh(goal, out Vec3 target))
            {
                l.Arrived = true;
                return;
            }
            l.Target = goal;
            a.SetMaximumSpeedLimit(l.Pace, false);
            WorldPosition wp = new WorldPosition(Mission.Scene, target);
            a.SetScriptedPosition(ref wp, false);
        }

        /// <summary>Whether the next man of a party that would pop in view may come out of the gate it has just left instead.</summary>
        private bool DepartureSpot(Group g, out Vec3 at)
        {
            at = Vec3.Zero;
            if (g.IsPlayer || _now < g.NextDeparture) return false;
            Settlement s = g.Party.CurrentSettlement ?? g.Party.LastVisitedSettlement;   // (party_visit_camps: a camped party's recruits come out of the gate it is in)
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            // (Just out of a stay its heroes come from the keep to a column that may be farther: a long stay's camp stands past the
            // settlement's ground, 150 m out at Sargot, and the column marches off -- run 20261106_150054's lord, inside, never came
            // out while in view.)
            float reach = g.StayOverAt >= 0f && _now - g.StayOverAt < StayOutSeconds ? StayOutReach : DepartureReach;
            if (s == null || s.IsHideout || presence == null || !presence.GateOf(s, out Vec2 centre, out Vec2 gate) || (g.Anchor - gate).Length > reach) return false;
            if (_now - g.DepartureCheckedAt >= 1f)
            {
                g.DepartureCheckedAt = _now;
                g.DepartureOpen = DepartureOpen(centre, gate, out g.DepartureFrom);
                if (g.DepartureOpen && g.Spawned == 0) Log.Info($"parties: {g.Party.Name} comes out of {s.Name}'s gate: its men start {DepartureInside:F0} m inside it, out of the camera's sight");
            }
            if (!g.DepartureOpen) return false;
            g.NextDeparture = _now + DepartureGap;
            at = g.DepartureFrom;
            return true;
        }

        private bool DepartureOpen(Vec2 centre, Vec2 gate, out Vec3 spot)
        {
            spot = Vec3.Zero;
            Vec2 inward = centre - gate;
            if (inward.LengthSquared < 1f) return false;
            // (Not one point straight in towards the middle: at Sargot that line meets the buildings and no lord ever came out while in
            // view, runs 20261106_150054 and 220110. Distances and bearings round it; the first spot on the navmesh, with a walk to the
            // gate and out of sight, wins.)
            float baseAngle = (float)Math.Atan2(inward.y, inward.x);
            string why = "no spot on the navmesh";
            foreach (float dist in DepartureDistances)
                foreach (float deg in DepartureBearings)
                {
                    float ang = baseAngle + deg * (float)Math.PI / 180f;
                    if (!OnNavmesh(gate + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * dist, out Vec3 at)) continue;
                    var from = new WorldPosition(Mission.Scene, at);
                    Vec3 end = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, gate);
                    if ((end.AsVec2 - gate).Length > 6f) { why = "no walk to the gate (shut?)"; continue; }   // (a shut gate's faces are off)
                    if (!Unseen(at)) { why = "every spot in sight"; continue; }
                    spot = at;
                    return true;
                }
            if (!_departureRefusalLogged) { _departureRefusalLogged = true; Log.Info($"parties: no way out by the gate at ({gate.x:F0},{gate.y:F0}): {why} (logged once)"); }
            return false;
        }

        private static readonly float[] DepartureDistances = { DepartureInside, 20f, 40f, 12f, 55f };
        private static readonly float[] DepartureBearings = { 0f, 20f, -20f, 40f, -40f, 65f, -65f };
        private bool _departureRefusalLogged;

        /// <summary>Out of the camera's sight, by distance and cone or behind something solid. (Only what has a body stops the ray: a
        /// wall not yet given its body counts as nothing, and he waits.)</summary>
        private bool Unseen(Vec3 p)
        {
            if (TestAllInView || Hidden(p)) return true;
            Vec3 chest = p + new Vec3(0f, 0f, 1.2f);
            float length = (chest - _camPos).Length;
            return Mission.Scene.RayCastForClosestEntityOrTerrain(_camPos, chest, out float hit, 0.01f, BodyFlags.None) && hit < length - 1f;
        }

        // ------------------------------------------------------------------ from a fight

        /// <summary>OpenWorldBattles, as a shown battle ends: a man of the winning side, in view. He is the party's again the way a man
        /// walking off is: back in its column when it is shown, or gone once unseen.</summary>
        public void WalkOn(TaleWorlds.CampaignSystem.Party.MobileParty party, Agent a, TaleWorlds.CampaignSystem.CharacterObject troop)
        {
            a.SetMaximumSpeedLimit(-1f, false);
            Leave(party, new Man { Agent = a, Troop = troop }, null);
        }
    }
}
