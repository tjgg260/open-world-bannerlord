using TaleWorlds.CampaignSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The campaign side of portage (tools/re/NAVAL_WISHLIST.md 1.3): whether the main party is hauling its ships
    /// overland. Saved with the campaign; nothing else changes in native data. While hauling, the fleet has no anchor
    /// (Anchor.ResetPosition) and the ships stay in the party (it stays naval-capable), so a launch at any shore takes
    /// them straight into the water. No War Sails type here: it is registered for every campaign.
    /// </summary>
    public class PortageBehavior : CampaignBehaviorBase
    {
        private bool _hauling;

        /// <summary>The main party is hauling its ships (Gameplay/Naval/Portage shows them in the world).</summary>
        public static bool Hauling { get; set; }

        /// <summary>A new or loaded game starts not hauling (a load sets it again in SyncData).</summary>
        internal static void Reset() => Hauling = false;

        public override void RegisterEvents()
        {
        }

        public override void SyncData(IDataStore dataStore)
        {
            if (dataStore.IsSaving) _hauling = Hauling;
            dataStore.SyncData("cwe_portage_hauling", ref _hauling);
            if (dataStore.IsLoading) Hauling = _hauling;
        }
    }
}
