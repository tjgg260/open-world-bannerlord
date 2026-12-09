using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:things_unseen (the NPC audit's items 44 and 45, 2026-11-13): two town scenes as a player meets them, counted.
        /// <list type="bullet">
        /// <item>Closing time: the clock held at 01:30 (WorkCalendar.TestHour, as play:lifeevents holds it), the player 8 m before the
        /// start town's tavern door, facing it. The drunks are counted where they came into being and where they were faded: in the
        /// player's sight or not (closing_drunks_unseen: none in sight). If they wait on the player's eyes, he turns away after 40 s.</item>
        /// <item>Market morning: the start town's market carts started now (MarketCarts.TestNow: the hour and the market day aside,
        /// as the scene's own test flag), the player by the stalls. Each cart is counted when it begins selling, and as short when
        /// that is more than 5 m from its stall (market_carts_steady: none short).</item>
        /// </list>
        /// As shipped both are counted and recorded; with the switches the counts are asserted.
        /// </summary>
        private IEnumerable<float> ThingsUnseen()
        {
            Settlement town = StartTown();
            ClosingDrunks drunks = ClosingDrunks.Instance;
            MarketCarts carts = MarketCarts.Instance;
            if (drunks == null || carts == null) { Fail($"a scene is missing (drunks {drunks != null}, carts {carts != null})"); yield break; }
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;

            // 1. Closing time.
            var door = Interiors.Interiors.DoorFrame(town.StringId, "tavern");
            if (!door.HasValue) { Fail($"{town.Name}'s tavern has no door"); yield break; }
            Vec2 o = door.Value.Outward.LengthSquared > 1e-4f ? door.Value.Outward.Normalized() : new Vec2(0f, 1f);
            Vec3 d = door.Value.Door;
            Agent me = _world.MainAgent;
            me.TeleportToPosition(Ground(d.AsVec2 + o * 8f));
            me.LookDirection = new Vec3(-o.x, -o.y, 0f);
            int nights0 = drunks.Nights, inView0 = drunks.SpawnedInView, faded0 = drunks.FadedInView;
            WorkCalendar.TestHour = 1.5f;
            bool turned = false;
            for (int i = 0; i < 160 && drunks.Nights == nights0; i++)
            {
                yield return 0.5f;
                if (!turned && i == 80) { turned = true; me = _world.MainAgent; me.LookDirection = new Vec3(o.x, o.y, 0f); Record("  closing time: no drunks in 40 s with the door in view -- the player turns away"); }
            }
            bool came = drunks.Nights > nights0;
            for (int i = 0; i < 120 && came && drunks.Out; i++) yield return 0.5f;   // (a minute of their way home)
            Record($"  closing time at {town.Name}: drunks came {came}{(turned ? " (after the player turned away)" : "")}; came into being in the player's sight {drunks.SpawnedInView - inView0}, " +
                   $"faded in sight {drunks.FadedInView - faded0} (closing_drunks_unseen={(BattleSettings.ClosingDrunksUnseen ? 1 : 0)})");
            Check(came, $"the closing-time drunks came out at {town.Name}'s tavern");
            if (BattleSettings.ClosingDrunksUnseen) Check(drunks.SpawnedInView == inView0 && drunks.FadedInView == faded0, "no drunk came into being or was faded in the player's sight");
            WorkCalendar.TestHour = null;

            // 2. Market morning.
            List<Spot> spots = TownLife.SpotsOf(_world, town);
            Spot stall = spots?.Where(x => x.Set == "sp_npc_examine_stall").OrderBy(x => (x.At - _world.MainAgent.Position).LengthSquared).FirstOrDefault();
            if (stall == null) { Fail($"{town.Name} has no market stalls"); yield break; }
            _world.MainAgent.TeleportToPosition(Ground(stall.At.AsVec2 + new Vec2(4f, 4f)));
            yield return 2f;
            int held0 = carts.Held, selling0 = carts.Selling, short0 = carts.SellingShort;
            MarketCarts.TestNow = true;
            for (int i = 0; i < 20 && carts.Held == held0; i++) yield return 0.5f;
            int n = carts.Carts;
            for (int i = 0; i < 400 && carts.Selling - selling0 < n; i++) yield return 0.5f;
            MarketCarts.TestNow = false;
            Record($"  market morning at {town.Name}: {n} carts came; {carts.Selling - selling0} began selling, {carts.SellingShort - short0} of them more than 5 m short of their stall " +
                   $"(market_carts_steady={(BattleSettings.MarketCartsSteady ? 1 : 0)})");
            Check(carts.Held > held0 && n > 0, $"the market carts came to {town.Name}'s stalls ({n})");
            if (BattleSettings.MarketCartsSteady) Check(carts.Selling - selling0 >= n && carts.SellingShort == short0, "every cart reached its stall before selling");
            Check(WorldRunning(), "world running");
        }
    }
}
