using System.Collections.Generic;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// A lord's party in a town, castle or village, as the world shows it (battle_settings party_visit_camps; the camp itself is
    /// Gameplay/Camp/AiCamps.Visits). Before, a party going into a settlement left the world at the gate. Now:
    /// <list type="bullet">
    /// <item>its group stays, anchored at its camp outside the gate, and shows its men only: the heroes are inside;</item>
    /// <item>those in view who are no longer shown walk in through the gate: the heroes to the keep (the lord's hall door; a village's
    /// square), men left to a garrison likewise; they leave the world once unseen, as any arrival (party_arrivals' walk);</item>
    /// <item>recruits come out of the gate to the camp (the arrivals' way out, which now reads the settlement the party is in);</item>
    /// <item>out again (it leaves, or an enemy comes near and the men go in), those of its who walked in and are still about in view are
    /// its own again, so nobody stands twice at the gate.</item>
    /// </list>
    /// </summary>
    public partial class PartyPresence
    {
        // ---- tests and logs
        public int VisitHeroesIn { get; private set; }
        public int VisitMenIn { get; private set; }

        /// <summary>Whether this party's men are shown in a camp outside the settlement it is in, and where (AiCamps.VisitAnchor).</summary>
        private bool CampedOutside(MobileParty p, out Vec2 at, out Vec2 outward)
        {
            at = Vec2.Invalid;
            outward = Vec2.Zero;
            MobileParty host = Camp.AiCamps.CampHost(p);
            Camp.AiCamps camps = Camp.AiCamps.Instance;
            if (host == null || camps == null) return false;
            at = camps.VisitAnchor(host, out outward);
            return at.IsValid;
        }

        /// <summary>The party starts or ends its stay outside (or its camp breaks for an enemy).</summary>
        private void VisitTurn(Group g, bool camped)
        {
            g.Visiting = camped;
            g.InsideKnown = false;
            g.InsideAt = Vec2.Invalid;
            g.WentIn = 0;
            if (camped)
            {
                Log.Info($"parties: {g.Party.Name} stays in {g.Party.CurrentSettlement?.Name}: its men camp outside the gate, its heroes go in");
                return;
            }
            Readopt(g);   // (those of its still about inside in view: its own again, not shown twice)
            g.StayOverAt = _now;
            Settlement left = g.Party.CurrentSettlement ?? g.Party.LastVisitedSettlement;
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            float fromGate = left != null && presence != null && presence.GateOf(left, out _, out Vec2 gate) ? (g.Anchor - gate).Length : -1f;
            Log.Info($"parties: {g.Party.Name}'s stay is over ({(g.Party.CurrentSettlement != null ? "an enemy near: the men go in" : $"it leaves {left?.Name.ToString() ?? "(no settlement known)"}")}): " +
                     $"{g.Men.Count} of its men shown, its column {fromGate:F0} m from the gate; its heroes {(BattleSettings.PartyArrivals ? "come out by the gate (party_arrivals)" : "join it out of view")}");
        }

        /// <summary>A man of a camped party no longer shown, in view: in through the gate to the keep or the square, gone once unseen.</summary>
        private void GoInside(Group g, Man m)
        {
            g.Men.Remove(m);
            g.Bearers.Remove(m.Agent);
            if (!g.InsideKnown)
            {
                g.InsideKnown = true;
                g.InsideAt = VisitInside(g);
            }
            Vec2? towards = g.InsideAt.IsValid ? g.InsideAt : GateOfStay(g);
            Leave(g.Party, m, towards);
            if (g.InsideAt.IsValid) Arrive(_leaving[_leaving.Count - 1], g, g.InsideAt, g.WentIn);
            g.WentIn++;
            if (m.Troop != null && m.Troop.IsHero) VisitHeroesIn++;
            else VisitMenIn++;
        }

        private static Vec2? GateOfStay(Group g)
        {
            Settlement s = g.Party.CurrentSettlement;
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            return s != null && presence != null && presence.GateOf(s, out _, out Vec2 gate) ? gate : (Vec2?)null;
        }

        /// <summary>Where those who go in walk to: a town's or castle's keep (before the lord's hall door), a village's square, if a path
        /// reaches it from the gate (one search a stay, under the arrivals' A* cap). Invalid: none (they walk to the gate and wait).</summary>
        private Vec2 VisitInside(Group g)
        {
            Settlement s = g.Party.CurrentSettlement;
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            if (s == null || presence == null || !presence.GateOf(s, out Vec2 centre, out Vec2 gate)) return Vec2.Invalid;
            Vec2 goal = centre;
            string where = "its square";
            if (!s.IsVillage)
            {
                var door = Interiors.Interiors.DoorFrame(s.StringId, "lordshall");
                if (door != null)
                {
                    goal = door.Value.Door.AsVec2 + door.Value.Outward * 4f;
                    where = "the keep";
                }
                else where = "its middle (no hall door known)";
            }
            if (!OnNavmesh(gate, out Vec3 from) || !OnNavmesh(goal, out Vec3 to)) return Vec2.Invalid;
            bool way;
            float metres = 0f;
            using (AStarCapPatch.Scope(ArrivalPathCap))
            {
                var a = new WorldPosition(Mission.Scene, from);
                var b = new WorldPosition(Mission.Scene, to);
                way = Mission.Scene.GetPathDistanceBetweenPositions(ref a, ref b, 0.3f, out metres) && metres > 0f && metres < 1e20f;
            }
            Log.Info($"parties: {g.Party.Name}'s heroes go into {s.Name}: {(way ? $"to {where}, {metres:F0} m from the gate" : $"no way from the gate to {where} (shut?): they wait at the gate")}");
            return way ? goal : Vec2.Invalid;
        }

        /// <summary>party_visit_camps: the hosts whose men the world shows camped now (AiCamps pitches their camps).</summary>
        internal List<MobileParty> CampHostsShown()
        {
            var hosts = new List<MobileParty>();
            foreach (Group g in _groups.Values)
            {
                if (g.IsPlayer || g.Men.Count == 0) continue;
                MobileParty h = Camp.AiCamps.CampHost(g.Party);
                if (h != null && !hosts.Contains(h)) hosts.Add(h);
            }
            return hosts;
        }
    }
}
