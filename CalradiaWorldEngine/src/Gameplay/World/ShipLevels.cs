using System;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Upland water (tools/world rivers.py --river-upland; s5_inland_nav_design.md), behind ship_levels=1 with
    /// ship_level_patch=1: ships float on the campaign-navigable reaches above the sea at their own levels. On the first
    /// tick the builder's ship_levels_&lt;scene&gt;.bin goes into ShipLevelPatch's table (the fill's water on the upland
    /// channels, 25.4 m cells; NaN = the sea's own level and waves); when the mission ends the table is cleared, so no
    /// other scene floats on this world's rivers. Swim checks and the underwater camera still read the sea's level (the
    /// patch covers 2 of the engine's loads).
    /// </summary>
    public class ShipLevels : MissionBehavior
    {
        private bool _done;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (_done || Mission.Scene == null) return;
            _done = true;
            try
            {
                string file = System.IO.Path.Combine(WorldData.Root, $"ship_levels_{Mission.SceneName}.bin");
                string why = ShipLevelPatch.LoadWorld(file);
                Log.Info(why == null ? $"ship levels: upland water from {System.IO.Path.GetFileName(file)}" : $"ship levels: none ({why})");
            }
            catch (Exception e)
            {
                WorldHealth.Fail(nameof(ShipLevels), e);
            }
        }

        public override void OnRemoveBehavior()
        {
            ShipLevelPatch.ClearTable();
            base.OnRemoveBehavior();
        }
    }
}
