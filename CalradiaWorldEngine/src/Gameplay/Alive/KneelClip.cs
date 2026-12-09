namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// anim_kneel_from (the NPC audit's item 42): where native's act_main_story_conspirator_kneel_down_1 is started. It is a 17 s
    /// cutscene clip that walks the man 4.4 m in from behind his place before he kneels; played from 0 he was drawn behind the
    /// block, the shrine or the mourner's spot and walked in for about six seconds. From 0.355 his front foot is planted at his
    /// place and he is down by 0.455, head bowed by 0.50 (play:animlife's sampler, 11-10, on the parked animations branch, commit
    /// 22d375d4). The engine still chains the clip's own _continue loop at its end.
    /// </summary>
    internal static class KneelClip
    {
        public const string Name = "act_main_story_conspirator_kneel_down_1";
        public const float From = 0.355f, Down = 0.50f;

        /// <summary>The start progress to pass for this action: From for kneel_down_1 with the switch on, else 0 (as before).</summary>
        public static float StartOf(string action) => BattleSettings.AnimKneelFrom && action == Name ? From : 0f;
    }
}
