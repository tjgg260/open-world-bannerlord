using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:things_loot" (loot_bodies=1 for the word; things_loot_off holds it off and must fail at "lies on the men who
        /// wore it") and "play:things_loot2" (loot_bodies=2, the KCD2 way): play:things_camp as it is -- the nearest occupied camp
        /// spotted walking in, raided, won by the player's men unaided, the field searched with the use key, the rest brought in --
        /// and, on the field, level 1: native's weapons and armour lying on the men who wore them; level 2: the dead carrying all
        /// they wore (more than native's pieces), the party's gain matching what was laid. With "thingshots", a picture of the
        /// body searched.</summary>
        private IEnumerable<float> ThingsLoot(int level = 1)
        {
            string on = TurnOn("loot_bodies");
            Pin("loot_bodies", on == "0" ? "0" : level.ToString());
            foreach (float s in new Hideouts.AutoTestHideout(_world, Check, Record).RunThings(null, level)) yield return s;
        }
    }
}
