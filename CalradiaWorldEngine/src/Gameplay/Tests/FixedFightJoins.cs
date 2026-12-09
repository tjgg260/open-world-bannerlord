using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TaleWorlds.CampaignSystem.Party;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// fixedfight (test word only): the encounter starts with the two parties the test chose and no others. Native's encounter
    /// start asks PlayerEncounter.FindAllNpcPartiesWhoWillJoinEvent for nearby parties to join either side; freezing their
    /// movement doesn't stop that (run R4F_aw30a: Achios' Party, 103 men, joined the player's side at the start, 299 fighters
    /// against 197). A postfix empties both lists while <see cref="On"/> is set, and logs whom it kept out.
    /// </summary>
    internal static class FixedFightJoins
    {
        public static bool On;
        public static int KeptOut;
        private static bool _patched;

        public static string Patch()
        {
            if (_patched) return "already patched";
            if (GameplayHost.Harmony == null) return "no Harmony";
            try
            {
                var m = AccessTools.Method(AccessTools.TypeByName("TaleWorlds.CampaignSystem.Encounters.PlayerEncounter"), "FindAllNpcPartiesWhoWillJoinEvent");
                if (m == null) return "PlayerEncounter.FindAllNpcPartiesWhoWillJoinEvent not found";
                GameplayHost.Harmony.Patch(m, postfix: new HarmonyMethod(typeof(FixedFightJoins), nameof(Postfix)));
                _patched = true;
                return "joins at the encounter's start kept out (PlayerEncounter.FindAllNpcPartiesWhoWillJoinEvent postfix)";
            }
            catch (Exception e) { return "patch failed: " + e.Message; }
        }

        private static void Postfix(List<MobileParty> partiesToJoinPlayerSide, List<MobileParty> partiesToJoinEnemySide)
        {
            if (!On) return;
            // the lists hold the two principals too (R4F_ffsr0: "Eren's Party" and "Looters"): only third parties go
            MobileParty main = MobileParty.MainParty;
            MobileParty enemy = TaleWorlds.CampaignSystem.Encounters.PlayerEncounter.EncounteredParty?.MobileParty;
            bool Principal(MobileParty p) => p == null || p == main || p == enemy || (p.AttachedTo != null && (p.AttachedTo == main || p.AttachedTo == enemy));
            var gone = new List<MobileParty>();
            foreach (var l in new[] { partiesToJoinPlayerSide, partiesToJoinEnemySide })
            {
                if (l == null) continue;
                gone.AddRange(l.Where(p => !Principal(p)));
                l.RemoveAll(p => !Principal(p));
            }
            if (gone.Count == 0) return;
            KeptOut += gone.Count;
            Log.Info($"autotest:   fixedfight: kept out of the encounter: {string.Join(", ", gone.Select(p => p.Name?.ToString() ?? "?"))}");
        }
    }
}
