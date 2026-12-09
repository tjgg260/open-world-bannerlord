using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"livingnew &lt;port town&gt; 1 play:riverships" (a War Sails world with carved rivers and
        /// native_ship_lanes_&lt;scene&gt;.tsv): ships on the rivers (Gameplay/Naval/RiverShipsTest).</summary>
        private IEnumerable<float> RiverShipsPlay()
        {
            if (!Naval.NavalWorld.Enabled) { Fail("naval play is off (needs War Sails and a cwe_naval world)"); yield break; }
            foreach (float w in Naval.RiverShipsTest.Run(_world, Check, Record)) yield return w;
            Check(WorldRunning(), "world running");
        }

        /// <summary>"livingnew &lt;town&gt; 1 play:rivership [rivershipat:x,y]": a ship on a navigable river, photographed from its
        /// bank (Gameplay/Naval/RiverShipShot; screens\rivership_bank.png, rivership_along.png).</summary>
        private IEnumerable<float> RiverShipShotPlay()
        {
            if (!Naval.NavalWorld.Enabled) { Fail("naval play is off (needs War Sails and a cwe_naval world)"); yield break; }
            foreach (float w in Naval.RiverShipShot.Run(_world, Check, Record)) yield return w;
            Check(WorldRunning(), "world running");
        }
    }
}
