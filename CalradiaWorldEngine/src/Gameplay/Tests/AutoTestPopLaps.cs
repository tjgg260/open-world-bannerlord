using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:pop_laps (R-129, D069; the instrument for the pop_view pair, not in "all"). The rider makes six laps at a real party of the
        /// campaign, each time riding in across its full-tier ring (PartyPresence.FullRadius, 350 m) with the party ahead of him, as a
        /// rider who rides up to a column sees it, and turning back at 250 m.
        /// Why: batch 4's R1 pair (P0 20261127_171247, P1 20261127_172142) met one pop in view on its old-rule arm, so a pair proved
        /// nothing. On R1 the parties fill out to all their men at 350 m mostly off to the side or behind the land. Here every lap puts that
        /// moment in front of the camera, on a bearing where the gate's own ray reaches the men's middle (PopIn/PopLog's test, BodyFlags.None).
        /// Nothing is forced: the test places the rider and rides him; the party, its tier and its men are PartyPresence's own.
        /// The judge is the gate (pop_gate_log=1 on both arms; count "popgate POP party spawn" lines). With pop_view=0 every lap should
        /// pop its men in at 350 m; with pop_view=1 they wait until unseen.
        /// The word only checks that the laps were ridden and the full tier came on (that the arm was a fair test). It records, a lap at a
        /// time, how many men stood at the turn, and pop_view's rays and budget refusals.
        /// </summary>
        private IEnumerable<float> PopLaps()
        {
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp == null || !Party.PartyPresence.Enabled) { Fail("party presence MISSING"); yield break; }
            Record($"  pop_view {(BattleSettings.PopView ? 1 : 0)} as launched; full tier at {Party.PartyPresence.FullRadius:F0} m");
            // The player's own men stay home: their catch-ups beside him would be pops of his own column, not the party's.
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            pp.TestDismissPlayerMen();
            yield return 2f;
            const float Out = 500f, Turn = 250f;
            const int Laps = 6;
            int lapsFull = 0, lapsRidden = 0, spawns0 = pp.Spawns, fades0 = pp.Fades, cast0 = pp.PopRaysCast, refused0 = pp.PopRaysRefused;
            MobileParty target = null;
            Vec2 bearing = Vec2.Invalid;
            for (int lap = 1; lap <= Laps; lap++)
            {
                if (target == null || !target.IsActive || target.MapEvent != null || target.CurrentSettlement != null)
                {
                    target = LapTarget(_world.MainAgent.Position.AsVec2);
                    bearing = Vec2.Invalid;
                    if (target == null)
                    {
                        for (int i = 0; i < 30 && target == null; i++) { yield return 2f; target = LapTarget(_world.MainAgent.Position.AsVec2); }
                        if (target == null) { Fail($"no party of 20 men or more within 3 km to ride at (lap {lap})"); break; }
                    }
                }
                Vec2 at = LivingWorld.MapToScene(target.Position.ToVec2());
                if (!bearing.IsValid) bearing = ClearBearing(at, out string why);
                Vec2 start = at + bearing * Out;
                // Out: from wherever he is to 500 m off on the bearing. Only the first lap (or a new party) jumps; the rest ride.
                if ((_world.MainAgent.Position.AsVec2 - start).Length > 150f)
                {
                    _world.MainAgent.TeleportToPosition(Ground(start));
                    yield return 4f;
                }
                else foreach (float s in Glide(new List<Vec2> { start }, Canter, () => false, 30f)) yield return s;
                yield return 2f;
                int thin = pp.ShownOf(target), spawnsLap0 = pp.Spawns;
                at = LivingWorld.MapToScene(target.Position.ToVec2());
                Vec2 away = (start - at).LengthSquared > 1f ? (start - at).Normalized() : bearing;
                MobileParty t = target;
                float Off() => (LivingWorld.MapToScene(t.Position.ToVec2()) - _world.MainAgent.Position.AsVec2).Length;
                // In: toward the party, looking at it, until 250 m from where it is now (a party on the move comes or goes meanwhile).
                foreach (float s in Glide(new List<Vec2> { at }, Canter, () => t.MapEvent != null || Off() < Turn, 60f)) yield return s;
                yield return 1.5f;
                lapsRidden++;
                int wanted = pp.WantedOf(target), shown = pp.ShownOf(target);
                bool full = wanted > thin + 5;
                if (full) lapsFull++;
                Record($"  lap {lap}: {target.Name} ({target.MemberRoster.TotalManCount} men, {(target.IsMoving ? "moving" : "standing")}) {Off():F0} m ahead: {thin} shown at 500 m, " +
                       $"at the turn {shown} shown of {wanted} wanted ({pp.Spawns - spawnsLap0} spawned on the way in){(full ? "" : "; the full tier did not come on")}");
                // Back out past the tier's slack (455 m), the party behind him.
                foreach (float s in Glide(new List<Vec2> { _world.MainAgent.Position.AsVec2 + away * (Out + 200f) }, Canter, () => Off() > Out + 20f, 60f)) yield return s;
                yield return 1f;
            }
            Record($"  {lapsRidden} laps ridden, the full tier on {lapsFull}; spawns {pp.Spawns - spawns0}, fades {pp.Fades - fades0}; " +
                   $"pop view rays {pp.PopRaysCast - cast0}, refused by the budget {pp.PopRaysRefused - refused0}");
            Check(lapsFull >= 5, $"the full tier came on in front of the rider on {lapsFull} of {lapsRidden} laps (5 needed for the pair to mean anything)");
            Check(WorldRunning(), "world running");
        }

        /// <summary>The party to ride at: active, out of fights and settlements, 20 men or more, within 3 km of the rider; standing
        /// ones first, then the biggest.</summary>
        private static MobileParty LapTarget(Vec2 here)
        {
            return MobileParty.All
                .Where(p => p.IsActive && p != MobileParty.MainParty && p.MapEvent == null && p.CurrentSettlement == null && p.Army == null &&
                            p.MemberRoster.TotalManCount >= 20 && (LivingWorld.MapToScene(p.Position.ToVec2()) - here).Length < 3000f)
                .OrderBy(p => p.IsMoving ? 1 : 0).ThenByDescending(p => p.MemberRoster.TotalManCount).FirstOrDefault();
        }

        /// <summary>Of 16 bearings from the party, the first on which an eye 3 m over the ground 300 m and 400 m out sees a man's middle
        /// over the party's ground by the gate's ray (BodyFlags.None, so the gate counts what pops); else the bearing back to the rider.</summary>
        private Vec2 ClearBearing(Vec2 at, out string why)
        {
            Scene scene = Mission.Current?.Scene;
            Vec2 home = _world.MainAgent.Position.AsVec2 - at;
            home = home.LengthSquared > 1f ? home.Normalized() : new Vec2(1f, 0f);
            if (scene != null)
            {
                Vec3 mid = Ground(at) + new Vec3(0f, 0f, 0.9f);
                float start = MathF.Atan2(home.y, home.x);
                for (int k = 0; k < 16; k++)
                {
                    float a = start + k * MathF.PI / 8f;
                    var b = new Vec2(MathF.Cos(a), MathF.Sin(a));
                    bool clear = true;
                    foreach (float r in new[] { 300f, 400f })
                    {
                        Vec3 eye = Ground(at + b * r) + new Vec3(0f, 0f, 3f);
                        float length = (mid - eye).Length;
                        if (scene.RayCastForClosestEntityOrTerrain(eye, mid, out float hit, 0.01f, BodyFlags.None) && hit < length - 1f) { clear = false; break; }
                    }
                    if (!clear) continue;
                    why = $"bearing {k} of 16 from the rider's side, clear at 300 and 400 m";
                    Record($"  the line in: {why}");
                    return b;
                }
            }
            why = "no clear bearing of 16: the rider's own";
            Record($"  the line in: {why}");
            return home;
        }
    }
}
