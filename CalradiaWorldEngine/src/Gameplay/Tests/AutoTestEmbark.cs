using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"livingnew &lt;port town&gt; 1 play:embark" (a War Sails world): launching at any shore and going ashore
        /// anywhere (Gameplay/Naval/ShoreLaunch; embark_anywhere on for the run).</summary>
        private IEnumerable<float> Embark()
        {
            if (!Naval.NavalWorld.Enabled) { Fail("naval play is off (needs War Sails and a cwe_naval world)"); yield break; }
            foreach (float w in Naval.EmbarkPortageTest.Embark(_world, Check, Record)) yield return w;
            Naval.EmbarkPortageTest.Done();
            Check(WorldRunning(), "world running");
        }

        /// <summary>"livingnew &lt;port town&gt; 1 play:portage": a light ship hauled overland and launched again
        /// (Gameplay/Naval/Portage; portage and embark_anywhere on for the run).</summary>
        private IEnumerable<float> PortageTest()
        {
            if (!Naval.NavalWorld.Enabled) { Fail("naval play is off (needs War Sails and a cwe_naval world)"); yield break; }
            foreach (float w in Naval.EmbarkPortageTest.PortageRun(_world, Check, Record)) yield return w;
            Naval.EmbarkPortageTest.Done();
            Check(WorldRunning(), "world running");
        }

        /// <summary>"livingnew town_V1 1 play:riverportage realpace" (written for the Sargot valley window, -Naval, Hybrid; fine on MiniHy):
        /// a light longship launched at a shore, sailed out and back, hauled over a ridge with Ctrl+G and launched again on the far side,
        /// by the player's keys (Gameplay/Naval/RiverPortageTest; the shores picked by PortageRouteRules). River lanes first, else the coast.</summary>
        private IEnumerable<float> RiverPortageWord()
        {
            if (!Naval.NavalWorld.Enabled) { Fail("naval play is off (needs War Sails and a cwe_naval world)"); yield break; }
            foreach (float w in Naval.RiverPortageTest.Run(_world, Check, Record)) yield return w;
            Check(WorldRunning(), "world running");
        }
    }
}
