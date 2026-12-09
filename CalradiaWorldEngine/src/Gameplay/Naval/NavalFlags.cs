namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>Naval state other code reads without loading the War Sails types (this class has none).</summary>
    public static class NavalFlags
    {
        /// <summary>A road ferry is carrying the player across (RoadFerry): the party's map position waits for the landing
        /// (LivingWorld does not write it from the player on the water).</summary>
        public static bool Crossing;

        /// <summary>The party has lost its last ship at sea and drifts ashore (NavalAtSea: War Sails' raft state): the party's
        /// map position is the campaign's and then the landing's, not the player's in the water (LivingWorld).</summary>
        public static bool Adrift;

        /// <summary>Naval play is off in this game: nobody can sail, so nothing may ask the player to (NavalGateOff: Set sail;
        /// NavalContracts: sea work). False with the gate open, whatever the switch says; that is all these two systems read.</summary>
        public static bool SailingShut => !NavalWorld.Enabled && BattleSettings.NavalGateOffGuard;

        private static float _useKeyClaimedAt = -1f;

        /// <summary>The use key's press belongs to one system: the first of ours to act on it this tick takes it (ShipBoardPrompt comes
        /// first in the mission's list, then the nets, the raid, the wreck). They each read the key, and a prompt that has just
        /// acted reads as no prompt to the others, so one press could cast the nets and land a raid together.</summary>
        public static bool ClaimUseKey()
        {
            float now = TaleWorlds.MountAndBlade.Mission.Current?.CurrentTime ?? -1f;
            if (now == _useKeyClaimedAt) return false;
            _useKeyClaimedAt = now;
            return true;
        }

        /// <summary>The native fleet key (GenericCampaignPanels 45, U by default) pressed this frame at sea: it opens the fleet
        /// screen there (NavalAtSea) -- not the notice panel, nor native's "cannot open it here" (MapBarKeyGuard, NoticeView).
        /// Only with naval play on.</summary>
        public static bool FleetKeyAtSea()
        {
            if (!NavalWorld.Enabled || !BattleSettings.NavalFleetScreen) return false;
            TaleWorlds.CampaignSystem.Party.MobileParty mp = TaleWorlds.CampaignSystem.Party.MobileParty.MainParty;
            if (mp == null || !mp.IsCurrentlyAtSea) return false;
            TaleWorlds.InputSystem.InputKey key = TaleWorlds.InputSystem.HotKeyManager.GetCategory("GenericCampaignPanelsGameKeyCategory")?.GetGameKey(45)?.KeyboardKey?.InputKey
                                                  ?? TaleWorlds.InputSystem.InputKey.U;
            return TaleWorlds.InputSystem.Input.IsKeyPressed(key);
        }

        /// <summary>Parties whose ship another naval system shows in the world now (a sea raid's ship off the beach, a
        /// raider camp's moored ship sailing off with its party, a shown sea battle): NavalPartyMirror leaves them alone.
        /// Key: the party; value: who holds it (for the log).</summary>
        public static readonly System.Collections.Generic.Dictionary<TaleWorlds.CampaignSystem.Party.MobileParty, string> Claimed =
            new System.Collections.Generic.Dictionary<TaleWorlds.CampaignSystem.Party.MobileParty, string>();

        /// <summary>A raid from the sea shown with its ship (SeaRaids, naval_sea_raids): the beach below the ship, where the
        /// raid's looters walk back to when it ends (RaidPresence).</summary>
        public static readonly System.Collections.Generic.Dictionary<TaleWorlds.CampaignSystem.MapEvents.MapEvent, TaleWorlds.Library.Vec3> RaidBeaches =
            new System.Collections.Generic.Dictionary<TaleWorlds.CampaignSystem.MapEvents.MapEvent, TaleWorlds.Library.Vec3>();
    }
}
