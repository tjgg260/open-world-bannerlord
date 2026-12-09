using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.LogEntries;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// The knowledge layer's one native hook: CampaignInformationManager.NewLogEntryAdded (internal), which every log
    /// entry passes after LogEntry.AddLogEntry / AddActionLog and which shows the chat line. Each chat-line entry
    /// becomes a fact (KnowledgeBehavior.Add). Whether the chat line still shows at once is PlayerNews' call
    /// (news_physical). The log itself is never touched: the encyclopedia, lords' comments, villagers' rumours and
    /// every other reader of the history keep working.
    /// </summary>
    internal static class KnowledgePatches
    {
        private static bool _applied;
        public static int Recorded { get; private set; }
        public static int HeldBack { get; private set; }

        public static void Apply(Harmony h)
        {
            if (_applied || h == null) return;
            _applied = true;
            MethodBase target = AccessTools.Method(typeof(CampaignInformationManager), "NewLogEntryAdded");
            if (target == null) { Log.Info("knowledge: CampaignInformationManager.NewLogEntryAdded not found; not patched"); return; }
            try
            {
                h.Patch(target, prefix: new HarmonyMethod(typeof(KnowledgePatches), nameof(NewLogEntryPrefix)));
                Log.Info("knowledge: log entries become facts");
            }
            catch (Exception e)
            {
                Log.Info("knowledge: patching NewLogEntryAdded failed: " + e.Message);
            }
            PlayerNews.ApplyPatches(h);
            Companions.DeedsSpoken.ApplyPatches(h);   // R-150 prices by your name (deeds_spoken; the postfix checks the switch)
        }

        /// <summary>True: the native chat line shows now. False: the news waits until it reaches the player.</summary>
        private static bool NewLogEntryPrefix(LogEntry log)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !KnowledgeBehavior.Active || log == null) return true;
            Fact f;
            try
            {
                f = LogFacts.From(log);
                if (f == null) return true;
                k.Add(f);
                Recorded++;
            }
            catch (Exception e)
            {
                Log.Info($"knowledge: recording {log.GetType().Name} failed: {e.GetType().Name}: {e.Message}");
                return true;
            }
            if (PlayerNews.ShowsAtOnce(f)) return true;
            HeldBack++;
            return false;
        }
    }
}
