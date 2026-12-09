using System;
using TaleWorlds.CampaignSystem;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>
    /// The campaign's salt for the draws that pick among true things (R-126, Sim/WorldSalt): native's own id for this campaign,
    /// <c>Campaign.UniqueGameId</c>. Native sets it once, when a new campaign is made (Campaign.OnNewGameCreatedInternal:
    /// MiscHelper.GenerateCampaignId(12)), and saves it (SaveableProperty 80), so a campaign keeps its salt through every save and load and a
    /// new campaign has its own. Empty with world_quests_salt off, and before the id exists, so every draw is then exactly as before.
    /// Read on the main thread (campaign ticks, talks, the wayside's checks): no allocation once read.
    /// </summary>
    internal static class QuestSalt
    {
        private static readonly WeakReference<Campaign> _for = new WeakReference<Campaign>(null);
        private static string _salt = "", _prefix = "";

        /// <summary>The salt now: the campaign's id, or empty.</summary>
        public static string Now
        {
            get
            {
                if (!BattleSettings.WorldQuestsSalt) return "";
                Campaign c = Campaign.Current;
                if (c == null) return "";
                if (_salt.Length == 0 || !_for.TryGetTarget(out Campaign had) || had != c)
                {
                    string id = c.UniqueGameId ?? "";
                    _for.SetTarget(c);
                    if (id != _salt)
                    {
                        _salt = id;
                        _prefix = id.Length == 0 ? "" : id + "#";
                        if (id.Length > 0) Log.Info($"world quests: this campaign's salt is {id}");
                    }
                }
                return _salt;
            }
        }

        /// <summary>What goes before a hashed key: the salt and a separator, or nothing (the old hash exactly).</summary>
        public static string Prefix => Now.Length == 0 ? "" : _prefix;
    }
}
