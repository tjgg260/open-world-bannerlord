using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// D158 (R-140; battle_settings farm_yard_work, default 0; shared notes roadmap/D158_FARM_WORK.md): a lived farmstead's own
    /// yard work. The builder (r138-variety's land growth) writes native_worksites rows of these kinds with the farm's house door
    /// as the site's home (columns 10-12) and the farm's land_places id (column 13). The farm's people come out of that door
    /// when the working day starts and go back in at dusk, instead of walking out from their village 300 m or more off (WorkLife
    /// spawns a site's workers only from a home within 150 m, so without a door of its own a farm's site was never staffed).
    /// No game types, so tests/CalradiaWorldEngine.Tests runs it.
    /// </summary>
    public static class FarmYardRules
    {
        public const string Woodpile = "woodpile", Yard = "yard", KitchenGarden = "kitchen_garden", Well = "well";

        /// <summary>The native spots each kind lays (WorkSites.Layout's ring), all already used by other site kinds.</summary>
        public static readonly Dictionary<string, string[]> Prefabs = new Dictionary<string, string[]>
        {
            [Woodpile] = new[] { "sp_villager_woodcutter", "sp_npc_villager_working_while_stand" },
            [Yard] = new[] { "sp_npc_villager_pitchforking", "sp_npc_villager_working_while_stand", "sp_villager_arms_on_fence_idle" },
            [KitchenGarden] = new[] { "sp_npc_farmer_digging", "sp_npc_villager_shoveling" },
            [Well] = new[] { "sp_npc_villager_working_while_stand_2" },
        };

        /// <summary>A farm yard kind.</summary>
        public static bool IsFarmKind(string kind) => kind != null && Prefabs.ContainsKey(kind);

        /// <summary>The most people at one farm site at once: a household of one to three keeps a farm, not a gang.</summary>
        public const int PerSite = 2;

        /// <summary>Within this of the door a worker going home has gone in (faded), seen or not.</summary>
        public const float DoorReach = 1.5f;

        public enum From { Door, Spot, Wait }

        /// <summary>Where a worker of a farm site starts: out of the door when the player cannot see it; else already at his work
        /// when that is out of sight (the day has been going since morning); else not yet (a moment later, when the camera turns).
        /// Never from the village: the farm's people live at the farm.</summary>
        public static From Start(bool doorHidden, bool doorOnMesh, bool spotHidden, bool spotOnMesh)
        {
            if (doorHidden && doorOnMesh) return From.Door;
            if (spotHidden && spotOnMesh) return From.Spot;
            return From.Wait;
        }

        /// <summary>A worker going home is gone: at the door (he goes in), or anywhere out of the player's sight.</summary>
        public static bool GoneIn(float metresToDoor, bool hidden) => hidden || metresToDoor <= DoorReach;
    }
}
