using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Hideouts;
using CalradiaWorldEngine.Gameplay.Naval;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// things_shippool (naval_ship_pool, naval_pop_unseen; shared notes port-157_naval-ship-pool_FINDINGS.md). On MiniHy:
    /// "livingnew town_V1 1 play:things_shippool realpace" with set:naval_ship_pool=2 (the on arm) or without it (the off arm);
    /// set:naval_pop_unseen=1 on its own is a third arm (the sight rule without the pool). Nothing is spawned for it: the
    /// player rides up to the nearest occupied sea raiders' camp from inland, as a player does, looks around there, rides
    /// off past the hide radius and comes back. The camp's own logic moors its ships, gives them back and moors them again.
    /// On the pool arm: the ships come from the pool (moorings well under 10 ms), are parked again out of sight, and are
    /// taken from the pool again on the way back. No ship appears or goes while it is seen (SeenRefusals counts the waits).
    /// </summary>
    public partial class AutoTestPlay
    {
        private IEnumerable<float> ThingsShipPool()
        {
            int poolOn = BattleSettings.NavalShipPool;
            Record($"ship pool {poolOn}, pop unseen {(BattleSettings.NavalPopUnseen ? "on" : "off")}, raider camps {(BattleSettings.NavalRaiderCamps ? "on" : "off")}");
            Check(BattleSettings.NavalRaiderCamps, "naval_raider_camps on (the camps whose ships the pool holds)");
            SeaRaiderCamps camps = Mission.Current?.GetMissionBehavior<SeaRaiderCamps>();
            HideoutPresence hp = HideoutPresence.Instance;
            Check(camps != null && hp != null, $"raider camp ships {(camps != null ? "up" : "MISSING")}, hideout presence {(hp != null ? "up" : "MISSING")}");
            if (camps == null || hp == null) yield break;
            if (poolOn > 0)
            {
                Check(camps.PoolSize == System.Math.Min(4, poolOn) && camps.PoolParked == camps.PoolSize,
                      $"the pool filled under the loading screen: {camps.PoolParked} of {camps.PoolSize} parked");
            }

            Vec2 here = _world.MainAgent.Position.AsVec2;
            HideoutPresence.Camp camp = hp.Camps.Where(c => SeaRaiderCamps.IsSeaCamp(c) && c.Wanted)
                                          .OrderBy(c => (c.Spot.Centre - here).LengthSquared).FirstOrDefault();
            if (camp == null) { Record("no occupied sea raiders' camp in this world (not checked)"); yield break; }
            Vec2 centre = camp.Spot.Centre;
            Vec2 inland = camp.Spot.Approach - centre;
            inland = inland.LengthSquared > 1f ? inland.Normalized() : new Vec2(1f, 0f);
            Record($"camp {camp.Spot.Settlement.Name} ({camp.Spot.Id}) at {centre.x:F0},{centre.y:F0}, {(centre - here).Length:F0} m away");

            // 1. Ride in from 2.6 km inland to 900 m: the ships moor when the player can't see their moorings.
            _world.MainAgent.TeleportToPosition(Ground(centre + inland * (SeaRaiderCamps.HideRadius + 500f)));
            yield return 5f;
            foreach (float w in Glide(new List<Vec2> { centre + inland * 900f }, Canter, () => false, 300f)) yield return w;
            int seenIn = camps.SeenRefusals;
            foreach (float w in LookAround(centre)) yield return w;
            int pool1 = camps.PoolMoorings, new1 = camps.NewMoorings;
            Record($"SHIPPOOL in: {pool1} from the pool, {new1} built in play, worst mooring {camps.WorstMooringMs} ms, " +
                   $"waited while seen {camps.SeenRefusals} times ({seenIn} on the ride in), pool parked {camps.PoolParked} of {camps.PoolSize}");
            Check(pool1 + new1 > 0, "the camp's ships moored by themselves");
            if (poolOn > 0) Check(pool1 > 0 && camps.WorstMooringMs < 10, $"moored from the pool, under 10 ms (worst {camps.WorstMooringMs} ms)");
            else Check(pool1 == 0, "pool off: every ship built in play");

            // 2. Ride off 2.6 km inland, facing away: the ships are given back out of sight.
            foreach (float w in Glide(new List<Vec2> { centre + inland * (SeaRaiderCamps.HideRadius + 500f) }, Canter, () => false, 300f)) yield return w;
            for (int i = 0; i < 10 && (poolOn == 0 || camps.ParkedAgain < pool1); i++) yield return 2f;
            Record($"SHIPPOOL out: parked again {camps.ParkedAgain}, pool parked {camps.PoolParked} of {camps.PoolSize}");
            if (poolOn > 0) Check(camps.ParkedAgain >= pool1 && camps.PoolParked == camps.PoolSize, "every pool ship parked again past the hide radius");

            // 3. Back in: taken from the pool again (the reuse the pool is for).
            foreach (float w in Glide(new List<Vec2> { centre + inland * 900f }, Canter, () => false, 300f)) yield return w;
            foreach (float w in LookAround(centre)) yield return w;
            Record($"SHIPPOOL back: {camps.PoolMoorings - pool1} from the pool, {camps.NewMoorings - new1} built in play, worst mooring {camps.WorstMooringMs} ms, " +
                   $"waited while seen {camps.SeenRefusals} times in all");
            if (poolOn > 0) Check(camps.PoolMoorings > pool1, "moored from the pool again on the way back");
        }

        /// <summary>The player stops and looks around: away from the camp for 6 s, then back at it (the moorings are tried every 2 s).</summary>
        private IEnumerable<float> LookAround(Vec2 camp)
        {
            Agent me = _world.MainAgent;
            if (me == null) yield break;
            Vec2 to = (camp - me.Position.AsVec2).Normalized();
            foreach (Vec2 d in new[] { to, -to, to })
            {
                me.LookDirection = new Vec3(d.x, d.y, -0.05f).NormalizedCopy();
                var ms = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as TaleWorlds.MountAndBlade.View.Screens.MissionScreen;
                if (ms != null) ms.CameraBearing = new Vec3(d.x, d.y, 0f).RotationZ;
                yield return 6f;
            }
        }
    }
}
