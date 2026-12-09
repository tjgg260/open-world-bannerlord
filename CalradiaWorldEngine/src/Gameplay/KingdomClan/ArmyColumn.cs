using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// Armies that walk together (GAMEPLAY_PLAN "Physical designs: armies that follow you"; not yet smoke-tested, behind
    /// <see cref="KingdomBuild"/>). PartyPresence shows every party near the player at its real size around an anchor, its
    /// campaign position. A party attached to an army sits at the leader's position plus a formation offset on the
    /// campaign map, which in the world is a crowd on top of the leader or a block off to one side. Here each attached
    /// party's anchor becomes a slot in one column behind the army's leader:
    /// <list type="bullet">
    /// <item>the leader is the player (their own column first, then each attached party's block in the order they
    /// joined) or a lord the player follows (his block first, the player's somewhere behind, as ArmyMembership lets the
    /// campaign move the main party);</item>
    /// <item>a block is as long as its men two abreast, plus a gap; low cohesion (under 40) widens the gaps, to three
    /// times at 0: the army straggles;</item>
    /// <item>blocks walk at the leader's pace; PartyPresence's catch-up and pop rules are unchanged.</item>
    /// </list>
    /// Parties still on their way to the army (called, not yet attached) walk as themselves.
    /// </summary>
    internal static class ArmyColumn
    {
        public const float RowMetres = 1.8f, GapMetres = 12f, StragglerCohesion = 40f;

        private static Vec2 _playerHeading = new Vec2(0f, 1f);

        /// <summary>PartyPresence.UpdateGroups, for each party other than the player's after its anchor is set.</summary>
        public static void Place(MobileParty p, ref Vec2 anchor, ref Vec2 heading, ref float speed)
        {
            if (!KingdomBuild.On || p?.Army == null || p.AttachedTo == null || p.Army.LeaderParty == p) return;
            Army army = p.Army;
            MobileParty leader = army.LeaderParty;
            Agent me = Mission.Current?.MainAgent;
            if (leader == null || me == null) return;
            Vec2 at, dir;
            float pace;
            float offset;
            if (leader == MobileParty.MainParty)
            {
                at = me.Position.AsVec2;
                dir = PlayerHeading(me);
                pace = me.Velocity.AsVec2.Length;
                offset = BlockLength(Party.PartyPresence.Instance?.PlayerShown ?? 0);
            }
            else
            {
                at = LivingWorld.MapToScene(leader.Position.ToVec2()) + (Party.PartyPresence.Instance?.RoadSnapOf(leader) ?? Vec2.Zero);   // (on the road with him: party_road_snap)
                dir = leader.Bearing.LengthSquared > 0.01f ? leader.Bearing.Normalized() : heading;
                pace = leader.IsMoving ? Pacing.RealTimePacing.MetersPerSecond(leader.Speed, CampaignTicker.TimeScale) : 0f;
                offset = Length(leader);
            }
            float straggle = 1f + Math.Max(0f, StragglerCohesion - army.Cohesion) / StragglerCohesion * 2f;
            foreach (MobileParty before in leader.AttachedParties)
            {
                if (before == p) break;
                if (before == MobileParty.MainParty) offset += BlockLength(Party.PartyPresence.Instance?.PlayerShown ?? 0) + GapMetres * straggle;
                else offset += Length(before) + GapMetres * straggle;
            }
            offset += GapMetres * straggle;
            anchor = at - dir * offset;
            heading = dir;
            speed = pace;
            if (BattleSettings.PartyColumn) AlongRoad(at, dir, offset, ref anchor, ref heading);
        }

        /// <summary>party_column: an army's blocks follow the road's bends behind the leader, where he is on one, not a straight line through
        /// the fields. A road walk per attached party, twice a second.</summary>
        private static void AlongRoad(Vec2 at, Vec2 dir, float offset, ref Vec2 anchor, ref Vec2 heading)
        {
            Roads.RoadNetwork net = Roads.RoadNetwork.Current;
            List<Vec2> road = net?.BehindAlongRoad(at, dir, offset + 2f, out _);
            if (road == null || road.Count < 3 || (road[0] - at).Length > 12f) return;
            int k = Math.Min(road.Count - 2, (int)offset);
            anchor = road[k];
            Vec2 d = road[k] - road[k + 1];
            if (d.LengthSquared > 1e-6f) heading = d.Normalized();
        }

        private static float BlockLength(int men) => (float)Math.Ceiling(Math.Max(1, men) / 2f) * RowMetres;

        /// <summary>A block's length: its march order's own when it has one (party_column), else two abreast.</summary>
        private static float Length(MobileParty p)
        {
            float laid = Party.PartyPresence.Instance?.ColumnMetres(p) ?? 0f;
            return laid > 0f ? laid : BlockLength(Shown(p));
        }

        private static int Shown(MobileParty p)
        {
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            int wanted = pp?.WantedOf(p) ?? 0;
            return wanted > 0 ? wanted : Math.Min(p.MemberRoster.TotalHealthyCount, 60);
        }

        /// <summary>The player's heading, kept while they stand (a column doesn't swing round when they turn on the spot).</summary>
        private static Vec2 PlayerHeading(Agent me)
        {
            Vec2 v = me.Velocity.AsVec2;
            if (v.LengthSquared > 0.5f) _playerHeading = v.Normalized();
            return _playerHeading;
        }
    }

    /// <summary>
    /// The army in words (no map overlay in the world; not yet smoke-tested, behind <see cref="KingdomBuild"/>): who joins
    /// and leaves, cohesion falling past 50, 30 and 15, the army breaking up, and when the player is in someone's army
    /// the leader's name. The cohesion bar, boost and member list are the army management screen
    /// (<see cref="ArmyManagementView"/>).
    /// </summary>
    public sealed class ArmyStatus
    {
        private static readonly float[] Marks = { 50f, 30f, 15f };
        private Army _army;
        private readonly HashSet<MobileParty> _members = new HashSet<MobileParty>();
        private float _lastCohesion = 100f, _timer;

        public int Messages { get; private set; }

        public void Tick(float dt)
        {
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            Army army = MobileParty.MainParty?.Army;
            if (army != _army)
            {
                if (_army != null && army == null) Say(_army.LeaderParty == MobileParty.MainParty ? "Your army has broken up." : "You are no longer part of the army.");
                if (army != null) Say(army.LeaderParty == MobileParty.MainParty ? "You lead an army now." : $"You march in {army.LeaderParty?.LeaderHero?.Name}'s army.");
                _army = army;
                _members.Clear();
                if (army != null) foreach (MobileParty m in army.Parties) _members.Add(m);
                _lastCohesion = army?.Cohesion ?? 100f;
                return;
            }
            if (army == null) return;
            var now = new HashSet<MobileParty>(army.Parties);
            foreach (MobileParty joined in now.Where(m => !_members.Contains(m))) Say($"{joined.Name} has joined the army.");
            foreach (MobileParty left in _members.Where(m => !now.Contains(m))) Say($"{left.Name} has left the army.");
            _members.Clear();
            _members.UnionWith(now);
            float c = army.Cohesion;
            foreach (float mark in Marks)
            {
                if (_lastCohesion >= mark && c < mark) Say($"The army's cohesion is falling ({c:F0}). {(mark <= 15f ? "It will break up soon." : "")}".TrimEnd());
            }
            _lastCohesion = c;
        }

        private void Say(string text)
        {
            Messages++;
            TaleWorlds.Library.InformationManager.DisplayMessage(new TaleWorlds.Library.InformationMessage(text));
            Log.Info("kingdom: army: " + text);
        }
    }
}
