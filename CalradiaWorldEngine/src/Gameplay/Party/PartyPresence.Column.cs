using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// The march order (battle_settings party_column; tools/design/ARMY_MOVEMENT.md). What a shown party's men do with the place they have.
    /// A lord's host or a caravan: scouts ahead and on the flanks, then the vanguard, the lord with his banners, the foot, the archers, a gap
    /// for the pack train (PartyPacks), the rearguard. The column follows the road where the party is on one, the party's own track where
    /// not, so a bend or a turn goes down the column instead of swinging all of it. A village party is a loose file, a bandit band a loose
    /// knot with no road. No agent is added: these are the men already shown, in other places. Only places change, so the walker budget and
    /// the frame cost of a column are what they were, bar a few more path requests while men sort themselves out.
    /// Off, every path here stays out of the way: <see cref="ColumnOn"/> is false and SlotOf's old ranks apply.
    /// </summary>
    public partial class PartyPresence
    {
        internal enum MarchRole { Scout, Van, Command, Foot, Ranged, Rear }

        private enum ColumnKind { Ordered, Loose, Band }

        private const float SegmentGap = 7f, TrackStep = 2f, RiderRank = 3.6f, FootRank = 2.2f, RiderFile = 2.4f, FootFile = 1.3f, LaidEvery = 5f;
        /// <summary>A man out of his place walks up at this pace at the least (no one sprints to find his rank), and beyond
        /// <see cref="ColumnRunFrom"/> m he may run, as ever.</summary>
        private const float ColumnCatchPace = 3.2f, ColumnRunFrom = 40f, ScoutPace = 5f;

        // ---- tests and logs
        public static int ColumnLayouts { get; private set; }

        /// <summary>party_column, read once a tick: SlotOf and Follow ask for every man, and the switch is a dictionary look-up and a parse.</summary>
        private static bool _columnNow;
        /// <summary>roads_move, read once a tick.</summary>
        private static bool _movingNow;

        private static bool ColumnOn(Group g) => _columnNow && !g.IsPlayer && g.Chase <= 0f;   // (a chase spreads out across the country)

        private static ColumnKind KindOf(MobileParty p) => p.IsBandit ? ColumnKind.Band : p.IsVillager ? ColumnKind.Loose : ColumnKind.Ordered;

        /// <summary>Scouts a party sends out: riders only, one to 60 men and at most 4, a caravan one; an army's members don't (its leader's do).
        /// Only at full size: a few representatives at 700 m have no scouts to show.</summary>
        private static int ScoutsWanted(Group g, int riders)
        {
            if (!BattleSettings.PartyColumnScouts || g.Tier != Tier.Full || g.Party.AttachedTo != null || riders == 0) return 0;
            if (g.Party.IsCaravan) return 1;
            if (!g.Party.IsLordParty && !g.Party.IsPatrolParty) return 0;
            return Math.Min(Math.Min(4, 1 + g.Men.Count / 60), riders / 2);
        }

        /// <summary>Reconcile, as men come and go, and every few seconds: who goes where. O(men), so only when something changed.</summary>
        private void LayColumn(Group g)
        {
            int width = Math.Max(2, Math.Min(Width(g), g.Road == null ? 6 : 4));
            int road = OnRoadTier(g);   // (D059: 0, or the tier whose width the files must fit)
            if (g.LaidMen == g.Men.Count && g.LaidWidth == width && g.LaidRoad == road && g.LaidTier == g.Tier && _now - g.LaidAt < LaidEvery) return;
            g.LaidMen = g.Men.Count;
            g.LaidWidth = width;
            g.LaidRoad = road;
            g.LaidTier = g.Tier;
            g.LaidAt = _now;
            ColumnLayouts++;
            ColumnKind kind = KindOf(g.Party);
            if (kind != ColumnKind.Ordered)
            {
                LayLoose(g, kind);
                return;
            }
            Hero leader = g.Party.LeaderHero;
            var command = new List<Man>();
            var riders = new List<Man>();
            var infantry = new List<Man>();
            var ranged = new List<Man>();
            foreach (Man m in g.Men)
            {
                if (m.Troop == null) continue;
                if (m.Troop.IsHero || g.Bearers.Contains(m.Agent)) command.Add(m);
                else if (m.Rides) riders.Add(m);   // (D167: an unhorsed rider stays with the riders, not off to the foot)
                else if (m.Troop.IsRanged) ranged.Add(m);
                else infantry.Add(m);
            }
            // The scouts stay who they were (a new man each lay-out would ride to and fro), then the lightest riders.
            riders = riders.OrderBy(m => m.Role == MarchRole.Scout ? 0 : 1).ThenBy(m => m.Troop.Tier).ToList();
            int scouts = ScoutsWanted(g, riders.Count);
            for (int i = 0; i < scouts; i++)
            {
                riders[i].Role = MarchRole.Scout;
                riders[i].Lane = i;
                riders[i].Laid = true;
            }
            riders.RemoveRange(0, scouts);
            bool small = g.Men.Count < 12;
            var van = new List<Man>();
            var rear = new List<Man>();
            if (riders.Count > 0)
            {
                int back = small ? 0 : riders.Count / 4;
                rear.AddRange(riders.Skip(riders.Count - back));
                van.AddRange(riders.Take(riders.Count - back));
            }
            else if (!small)
            {
                // A host with no horse: its first and last men on foot do the work.
                int tenth = Math.Max(1, infantry.Count / 10);
                if (infantry.Count > tenth * 2)
                {
                    van.AddRange(infantry.Take(tenth));
                    rear.AddRange(infantry.Skip(infantry.Count - tenth));
                    infantry = infantry.Skip(tenth).Take(infantry.Count - tenth * 2).ToList();
                }
            }
            float gap = small ? 2f : SegmentGap, at = 0f;
            at = Segment(van, MarchRole.Van, at, gap, width, road);
            at = Segment(command, MarchRole.Command, at, gap, width, road);
            at = Segment(infantry, MarchRole.Foot, at, gap, width, road);
            at = Segment(ranged, MarchRole.Ranged, at, gap, width, road);
            int train = BattleSettings.PartyColumnTrain ? PartyPacks.TrainFor(g.Party) : 0;
            g.TrainAt = at;
            g.TrainM = train > 0 ? (float)Math.Ceiling(train / 2f) * PartyPacks.Spacing + gap : 0f;
            at += g.TrainM;
            at = Segment(rear, MarchRole.Rear, at, gap, width, road);
            g.ColumnM = at;
        }

        /// <summary>roads_move (D059): the tier of the road the column walks, so its files fit the road's width; 0 off the road, for the
        /// player, or with roads_move off (the old widths).</summary>
        private static int OnRoadTier(Group g) => _movingNow && g.Road != null && !g.IsPlayer ? Math.Max(1, g.RoadTier) : 0;

        /// <summary>Ranks of a part of the column from <paramref name="at"/> metres behind the head; returns where the next part starts.
        /// On a road (<paramref name="road"/> its tier) no more files than its width holds: a narrow road strings the part out.</summary>
        private static float Segment(List<Man> men, MarchRole role, float at, float gap, int width, int road)
        {
            if (men.Count == 0) return at;
            bool riders = men.Any(m => m.Rides);
            float rank = riders ? RiderRank : FootRank, file = riders ? RiderFile : FootFile;
            if (road > 0) width = Roads.RoadKnots.Files(road, file, width);
            for (int i = 0; i < men.Count; i++)
            {
                Man m = men[i];
                m.Role = role;
                m.Laid = true;
                int seed = m.Agent.Index;
                m.Back = at + (i / width) * rank + ((seed % 7) - 3) * 0.08f;   // (no parade: a hand's breadth out of line)
                m.Side = (i % width - (width - 1) / 2f) * file + ((seed % 5) - 2) * 0.08f;
            }
            return at + ((men.Count - 1) / width + 1) * rank + gap;
        }

        /// <summary>A village party in a straggling file; bandits in a knot, no road and no ranks.</summary>
        private void LayLoose(Group g, ColumnKind kind)
        {
            g.TrainM = 0f;
            int n = g.Men.Count;
            float radius = 3f + 1.5f * (float)Math.Sqrt(n);
            // (roads_move: a village party on a road route goes in knots along it, not one clump)
            bool strung = kind == ColumnKind.Loose && _movingNow && Roads.RoadRouting.OnRoadRoute.Contains(g.Party);
            for (int i = 0; i < n; i++)
            {
                Man m = g.Men[i];
                int seed = m.Agent.Index * 7919;
                float u = (seed % 101) / 100f, w = (seed % 97) / 96f;
                m.Laid = true;
                m.Role = MarchRole.Foot;
                if (kind == ColumnKind.Band)
                {
                    m.Back = u * radius * 2f;
                    m.Side = (w - 0.5f) * radius * 2f;
                }
                else
                {
                    m.Back = strung ? Roads.RoadKnots.Back(i, n, u) : (i / 2) * 2.6f + u;
                    m.Side = (i % 2 == 0 ? -0.9f : 0.9f) + (w - 0.5f);
                }
            }
            g.ColumnM = kind == ColumnKind.Band ? radius * 2f : strung ? Roads.RoadKnots.Length(n) : (n / 2 + 1) * 2.6f;
        }

        /// <summary>SlotOf with the march order on. A man not laid yet (just spawned) goes to the tail.</summary>
        private Vec2 ColumnSlot(Group g, int i)
        {
            if (i >= g.Men.Count) return ColumnPoint(g, g.ColumnM + (i - g.Men.Count) * 1.5f, 0f);
            Man m = g.Men[i];
            if (!m.Laid) return ColumnPoint(g, g.ColumnM, 0f);
            if (m.Role == MarchRole.Scout) return ScoutPoint(g, m.Lane);
            float back = PlaceBack(g, i, m.Back, out float past);   // (march_gait_world: the accordion; off, m.Back)
            return ColumnPoint(g, back, m.Side, past);
        }

        /// <summary>Scouts ahead and on the flanks, not on a rail: each drifts slowly round his place.</summary>
        private Vec2 ScoutPoint(Group g, int lane)
        {
            float ahead, side;
            switch (lane % 4)
            {
                case 0: ahead = 170f; side = 0f; break;
                case 1: ahead = 70f; side = -90f; break;
                case 2: ahead = 70f; side = 90f; break;
                default: ahead = 250f; side = 25f; break;
            }
            float drift = (float)Math.Sin(_now * 0.05f + lane * 1.7f) * 18f;
            if ((g.Gait ? g.CampaignSpeed : g.Speed) <= 0.01f) ahead *= 0.5f;   // (halted: nearer in; not for a column's short halts)
            return g.Anchor + g.Heading * (ahead + drift * 0.5f) + g.Heading.RightVec() * (side + drift);
        }

        /// <summary>A place in the column, metres behind the head and to the right of the way: along the road under it, else along the
        /// party's own track, and straight on past either's end.</summary>
        private Vec2 ColumnPoint(Group g, float back, float side, float past = 0f)
        {
            RoadUnder(g);
            Vec2 at, fwd;
            if (g.Road != null)
            {
                int k = Math.Min(g.Road.Count - 2, (int)back);   // (a point a metre)
                Vec2 d = g.Road[k + 1] - g.Road[k];
                fwd = d.LengthSquared > 1e-6f ? -d.Normalized() : g.Heading;
                at = g.Road[k] - fwd * Math.Max(0f, back - k);
            }
            else if (g.Track != null && g.Track.Count >= 2 && KindOf(g.Party) != ColumnKind.Band)
            {
                int k = Math.Min(g.Track.Count - 2, (int)(back / TrackStep));   // (steps back from the newest point)
                Vec2 near = g.Track[g.Track.Count - 1 - k], far = g.Track[g.Track.Count - 2 - k];
                Vec2 d = near - far;
                fwd = d.LengthSquared > 1e-6f ? d.Normalized() : g.Heading;
                at = near - fwd * Math.Max(0f, back - k * TrackStep);
            }
            else
            {
                fwd = g.Heading;
                at = g.Anchor - fwd * back;
            }
            if (_movingNow && g.Road != null && !g.IsPlayer)   // (they keep right, so those coming the other way pass; and stay on the road: D059)
                side = Roads.RoadKnots.Side(Math.Max(1, g.RoadTier), side, g.Party.IsVillager || g.Party.IsCaravan);
            return at + fwd.RightVec() * side + fwd * past;
        }

        /// <summary>UpdateGroups: the way the party's head has come, a point every 2 m, long enough for the column. A jump (a test, a load) starts it again.</summary>
        private void UpdateTrack(Group g)
        {
            if (g.Track == null) g.Track = new List<Vec2>();
            if (g.Track.Count == 0 || (g.Anchor - g.Track[g.Track.Count - 1]).Length > 60f)
            {
                g.Track.Clear();
                g.Track.Add(g.Anchor);
                return;
            }
            Vec2 last = g.Track[g.Track.Count - 1], d = g.Anchor - last;
            float length = d.Length;
            if (length < TrackStep) return;
            d = d * (1f / length);
            for (; length >= TrackStep; length -= TrackStep)
            {
                last += d * TrackStep;
                g.Track.Add(last);
            }
            int keep = (int)(g.ColumnM / TrackStep) + 10;
            if (g.Track.Count > keep + 20) g.Track.RemoveRange(0, g.Track.Count - keep);
        }

        /// <summary>Follow: how fast a man may go. In his place the party's pace; out of it a brisk walk or trot, so men do not sprint to their
        /// rank; far behind, as he likes.</summary>
        private static float ColumnLimit(Man m, float behind, float pace)
        {
            if (behind <= 8f) return pace;
            if (m.Role == MarchRole.Scout) return Math.Max(ScoutPace, pace);
            if (BattleSettings.PartyColumnEven && !m.Agent.HasMount) return MarchRules.FootColumnLimit(pace, behind);   // (D169)
            return behind < ColumnRunFrom ? Math.Max(ColumnCatchPace, pace * 1.6f) : -1f;
        }

        // ---- for others

        /// <summary>The column's length in metres, 0 if it has no lay-out (ArmyColumn: blocks one behind another).</summary>
        public float ColumnMetres(MobileParty p) => p != null && BattleSettings.PartyColumn && _groups.TryGetValue(p, out Group g) ? g.ColumnM : 0f;

        /// <summary>PartyPacks: a pack animal's place in the party's train, between the main body and the rearguard (or on the camp's picket line).</summary>
        internal bool TrainSlot(MobileParty p, int slot, out Vec2 at)
        {
            at = Vec2.Invalid;
            if (!_groups.TryGetValue(p, out Group g)) return false;
            if (g.CampNow != null)
            {
                at = g.CampNow.PicketPoint(slot);
                return true;
            }
            if (!ColumnOn(g) || !BattleSettings.PartyColumnTrain || g.TrainM <= 0f) return false;
            float trainAt = g.Gait && !float.IsNaN(g.TrainNow) ? g.TrainNow : g.TrainAt;   // (march_gait_world: closed up in a halt)
            at = ColumnPoint(g, trainAt + (slot / 2) * PartyPacks.Spacing, slot % 2 == 0 ? 1.1f : -1.1f);
            return true;
        }

        /// <summary>AiCamps: the party's men with the index its slots go by, and how many there are.</summary>
        internal List<(Agent Agent, int Index, int Count)> MenWithPlaces(MobileParty p)
        {
            var list = new List<(Agent, int, int)>();
            if (!_groups.TryGetValue(p, out Group g)) return list;
            for (int i = 0; i < g.Men.Count; i++)
                if (g.Men[i].Agent.IsActive()) list.Add((g.Men[i].Agent, i, g.Men.Count));
            return list;
        }

        /// <summary>Tests: each man's part, the place he should be in and how far he is from it.</summary>
        internal List<(MarchRole Role, Agent Agent, int Lane, float Back, float Off)> ColumnReport(MobileParty p)
        {
            var list = new List<(MarchRole, Agent, int, float, float)>();
            if (!_groups.TryGetValue(p, out Group g)) return list;
            for (int i = 0; i < g.Men.Count; i++)
            {
                Man m = g.Men[i];
                if (m.Agent.IsActive() && m.Laid) list.Add((m.Role, m.Agent, m.Lane, m.Back, (m.Agent.Position.AsVec2 - SlotOf(g, i)).Length));
            }
            return list;
        }

        /// <summary>Tests (meetshots, D059): whether the column is laid along a road, its tier, the files it was laid with, and how
        /// far the shown head stands from the campaign's point (the road snap).</summary>
        internal string ColumnRoadState(MobileParty p)
        {
            if (!_groups.TryGetValue(p, out Group g)) return "not shown";
            return g.Road != null ? $"column on a tier {g.RoadTier} road, {g.LaidWidth} wide, laid for tier {g.LaidRoad}, snap {g.RoadSnap.Length:F0} m"
                                  : $"column on its own track (no road within 12 m of the head), {g.LaidWidth} wide, snap {g.RoadSnap.Length:F0} m";
        }

        /// <summary>Tests: where the column's head is shown and the train's stretch, metres behind it.</summary>
        internal bool ColumnShape(MobileParty p, out Vec2 head, out Vec2 heading, out float length, out float trainAt, out float trainM, out bool onRoad)
        {
            head = heading = Vec2.Invalid;
            length = trainAt = trainM = 0f;
            onRoad = false;
            if (!_groups.TryGetValue(p, out Group g)) return false;
            head = g.Anchor;
            heading = g.Heading;
            length = g.ColumnM;
            trainAt = g.TrainAt;
            trainM = g.TrainM;
            onRoad = g.Road != null;
            return true;
        }
    }
}
