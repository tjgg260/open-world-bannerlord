namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// wildlife_hares' on path (vc14 item 15e, 2026-11-30): who takes a hare's roll in the open game. With the switch off, deer
    /// and boar have taken the hare's rolls since the open game (a third of the plain, a quarter of the steppe, all the game of the
    /// mountains). With it on but no cwe_hare in the game (its clips are not in: tools/assets/animals/hare/README.md), the roll
    /// stayed "hare", AnimalAssets.ItemFor("hare") gave nothing and the cell spawned nothing: switching hares on emptied the
    /// plains. Now the stand-ins take the roll whenever no hare can be shown, so the switch on is the switch off until the hare's
    /// pack is installed and its one run passes. Game-free, so it is tested without the game.
    /// </summary>
    public static class HareRules
    {
        /// <summary>Whether deer or boar take a hare's roll: the open game on, and the hare not showable (the switch off, or no
        /// cwe_hare item with every clip it needs).</summary>
        public static bool StandInTakesRoll(bool openGame, bool haresOn, bool hareItemReady) => openGame && !(haresOn && hareItemReady);
    }
}
