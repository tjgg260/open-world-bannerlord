using System;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// A party on a road route is shown on the road (battle_settings party_road_snap). RoadRouting writes the road into the party's
    /// campaign path, which holds 128 points, so a long road is simplified to fit, by a tolerance that doubles from 12 m until it does.
    /// Worked out offline from the world's road graph (cwe_naval_full, 114 gate-to-gate routes, 2026-11-01, RoadRouting.Build's
    /// arithmetic): 47 of the 114 need 96 m, 4 need 192 m. Over all routes the path's chords stand more than 12 m from the road for 40 %
    /// of the way and more than 20 m for 27 %; at 96 m, 61 % and 45 %. PartyPresence.RoadUnder puts a column on the road only within
    /// 12 m of it, so those columns walk the fields beside the road they are on.
    /// Only what the player sees moves. The campaign position, its encounters, its speed and its path stay as they were: here the
    /// column's anchor slides to the nearest road point, at most <see cref="SnapStep"/> an update, so a bend or a junction never
    /// jumps it, and back as the party leaves the road. The men walk the road's extra length at a little over the party's speed.
    /// </summary>
    public partial class PartyPresence
    {
        /// <summary>Metres the anchor's offset may change an update (twice a second): keeps up with a party on a bending road.</summary>
        private const float SnapStep = 2.5f;
        /// <summary>Seconds with no road running the party's way before the anchor slides back to its campaign position.</summary>
        private const float SnapHoldSeconds = 5f;
        private const float SnapAlongDot = 0.25f, RoadPaceMax = 1.8f;

        /// <summary>The offset of this party's column from its campaign position (ArmyColumn: an army follows its leader).</summary>
        public Vec2 RoadSnapOf(MobileParty p) => p != null && _groups.TryGetValue(p, out Group g) ? g.RoadSnap : Vec2.Zero;

        /// <summary>Tests: updates that found a party's column more than 2 m off its campaign position for the road.</summary>
        public static int RoadSnaps { get; private set; }

        /// <summary>UpdateGroups, with the anchor just set to the campaign position.</summary>
        private void SnapToRoad(Group g, MobileParty p)
        {
            Vec2 want = g.RoadSnap;
            Roads.RoadNetwork net = Roads.RoadNetwork.Current;
            if (net == null || !Roads.RoadRouting.On || !Roads.RoadRouting.OnRoadRoute.Contains(p) || p.AttachedTo != null || PartyPursuit.SpeedOf(p) > 0f)
            {
                want = Vec2.Zero;
                g.SnapHeld = 0f;
            }
            else if (p.IsMoving)
            {
                bool found = net.NearestRoad(g.Anchor, BattleSettings.PartyRoadSnapMetres, out Roads.RoadNetwork.Segment s, out int i, out _) && s.Points.Length >= 2;
                Vec2 along = found ? s.Points[Math.Min(i + 1, s.Points.Length - 1)] - s.Points[Math.Max(i - 1, 0)] : Vec2.Zero;
                float dot = along.LengthSquared > 1e-6f ? along.Normalized().x * g.Heading.x + along.Normalized().y * g.Heading.y : 0f;
                if (Math.Abs(dot) >= SnapAlongDot)
                {
                    want = s.Points[i] - g.Anchor;
                    g.SnapHeld = 0f;
                    // The column faces along the road, not along the campaign path's straight chord.
                    g.Heading = along.Normalized() * Math.Sign(dot);
                }
                else if ((g.SnapHeld += UpdateInterval) > SnapHoldSeconds) want = Vec2.Zero;   // (leaving the road for its last leg; until then a crossing road is no reason to turn)
            }
            Vec2 change = want - g.RoadSnap;
            if (change.LengthSquared > SnapStep * SnapStep) change = change.Normalized() * SnapStep;
            g.RoadSnap += change;
            g.Anchor += g.RoadSnap;
            if (g.RoadSnap.LengthSquared > 4f) RoadSnaps++;
            // A road bends where the chord does not: the anchor goes farther than the party's speed says. Its men keep up at a walk.
            if (g.PrevAnchor.IsValid && g.Speed > 0f)
                g.Speed = Math.Max(g.Speed, Math.Min((g.Anchor - g.PrevAnchor).Length / UpdateInterval, g.Speed * RoadPaceMax));
            g.PrevAnchor = g.Anchor;
        }
    }
}
