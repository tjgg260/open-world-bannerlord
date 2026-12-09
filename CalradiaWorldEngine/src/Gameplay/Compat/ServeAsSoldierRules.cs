namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_serveassoldier (R-112; tools/design/ENLISTED.md "Under Serve as Soldier"): the pure rules of living beside the Serve as Soldier
    /// mod (SaS 1.5.7.6, module id ServeAsSoldier), which replaces our Enlist. Game-free, for the xUnit tests.
    /// </summary>
    public static class ServeAsSoldierRules
    {
        public const string ModuleId = "ServeAsSoldier";

        /// <summary>SaS's own wait menu (EnlistmentBehavior: AddWaitGameMenu "party_wait"), the one it holds the player in while his army
        /// idles or marches, as native holds him in "army_wait". It covers the world, so it is kept unseen while he walks with the army.
        /// The other menus SaS opens are choices or events the player must answer, and stay shown: sas_bait_run, sas_sortie,
        /// battle_wait (reserve in a fight, with its "join" option), bandit_ambush, illegal_poachers, gang_war, robbery_aftermath,
        /// abandoned_orphan(_2), and sas_service_record / party_wait_talk_to_other_members (opened from party_wait by the player).</summary>
        public const string WaitMenu = "party_wait";

        /// <summary>How long the army's leader must have stood still before the army counts as halted (s).</summary>
        public const float HaltSeconds = 10f;

        /// <summary>The army is halted: its leader has not moved for <see cref="HaltSeconds"/>, or it is camped (AiCamps, party_camp).</summary>
        public static bool Halted(float secondsStill, bool camped) => camped || secondsStill >= HaltSeconds;

        /// <summary>Whether this menu is SaS's idle wait menu, to be kept unseen: SaS stands our Enlist down, the player is attached to an
        /// army, and the army is moving. While it is halted or camped the menu shows, so SaS's service record, kit and leave stay reachable
        /// (the relay, 12-06: no menu over the world except dialogue, but those must be reachable).</summary>
        public static bool HidesMenu(string menuId, bool standsDown, bool attachedToArmy, bool armyHalted) =>
            standsDown && attachedToArmy && !armyHalted && menuId == WaitMenu;

        /// <summary>Whether the army-fight adapter (EnlistBehavior.FightTick, which starts the player's encounter when the army he is
        /// attached to fights and native starts none) runs: for our own serving soldier, and for any attached member while SaS has
        /// stood our Enlist down (native puts him in the fight and starts no encounter for him, whoever enlisted him).</summary>
        public static bool FightAdapterRuns(bool recordAndEnlistOn, bool standsDown) => recordAndEnlistOn || standsDown;
    }
}
