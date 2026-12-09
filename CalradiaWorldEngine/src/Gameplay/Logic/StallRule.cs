namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// KeepFightGoing's stall rule (OpenWorldBattles): the two steps a fight that has gone quiet takes. First every idle man is walked to the
    /// nearest enemy, wherever he is ("close in"); then, if it is still quiet, the weaker side leaves the field ("end"). Game-free, so the rule
    /// is tested without the game.
    /// <para>fight_stall_men_clock (vc8 run 20261126_205141, hideout_forest_15: 300 s and nobody fell): a blow on the player by one of his fight
    /// counts as the fight going (NoteBlowOnPlayer), so that a man alone under a hail of blows is not told his attackers "fled". But it also
    /// kept the close-in from ever coming while camp men struck the player (122 blows on him in 300 s) and his own 42 men never reached
    /// them. With the switch the close-in reads only blows between the fight's men; the end still reads every blow, the player's too.</para>
    /// </summary>
    public static class StallRule
    {
        public enum Step { None, CloseIn, End }

        /// <summary>The step due now. <paramref name="lastMenBlow"/>: the last blow between the fight's men; <paramref name="lastAnyBlow"/>: that
        /// or a blow on the player, whichever came later; <paramref name="closedIn"/>: the close-in has been made. Off, both steps read
        /// <paramref name="lastAnyBlow"/> (the rule as it always was).</summary>
        public static Step Next(bool menClock, float now, float lastMenBlow, float lastAnyBlow, bool closedIn, float stallSeconds)
        {
            if (!closedIn) return now - (menClock ? lastMenBlow : lastAnyBlow) >= stallSeconds ? Step.CloseIn : Step.None;
            return now - lastAnyBlow >= stallSeconds ? Step.End : Step.None;
        }

        /// <summary>Whether the close-in came while the player was being struck: the blows on him alone would have held it off.</summary>
        public static bool HeldOffByBlowsOnPlayer(float now, float lastMenBlow, float lastAnyBlow, float stallSeconds) =>
            now - lastMenBlow >= stallSeconds && now - lastAnyBlow < stallSeconds;
    }
}
