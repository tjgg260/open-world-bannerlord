using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Patches;
using CalradiaWorldEngine.Gameplay.Save;
using CalradiaWorldEngine.Gameplay.Wilderness;
using HarmonyLib;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.SaveSystem.Load;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// "play:tollledger" (HOTFIX_0_1_1.md row 11): the caravan toll records (FrontierBehavior's D.Tolled, saved as one JSON string
        /// in "cwe_frontier"). A save archive stores each entry's length in 16 bits, so one string over 32,767 bytes saves but can
        /// never be loaded (TravelFamiliarityBehavior's note: "Array dimensions exceeded").
        /// <list type="number">
        /// <item>How a campaign grows it: days of rest in camp, the table's entries and JSON length logged each day (read by
        /// reflection; nothing of the behaviour's is changed).</item>
        /// <item>An oversized table: 600 entries older than 24 h (never read again: the only reader checks now - t &lt; 24) and 600
        /// from the last hour, about 70 KB of JSON; saved, back to the main menu, loaded. As shipped the load is expected to
        /// fail. Fixed, the old entries go at the save, the rest is saved in chunks, the save loads and the 600 recent entries
        /// are there and the old ones are not.</item>
        /// </list>
        /// Run it as the run's last word: when the load fails there is no world to go on in.
        /// </summary>
        private IEnumerable<float> TollLedger()
        {
            FrontierBehavior fb = FrontierBehavior.Instance;
            if (fb == null) { Fail("FrontierBehavior MISSING"); yield break; }
            Record($"  wilderness {BattleSettings.Wilderness}, caravan_tolls {BattleSettings.CaravanTolls}");

            // 1. Days of rest: how the table grows by itself.
            double start = CampaignTime.Now.ToDays;
            const int Days = 8;
            for (int d = 1; d <= Days; d++)
            {
                foreach (float w in RestUntil(start + d, 150f)) yield return w;
                fb = FrontierBehavior.Instance;
                Dictionary<string, double> t = TolledOf(fb);
                double now = CampaignTime.Now.ToHours;
                Record($"  day {d} ({CampaignTime.Now}): {t?.Count ?? -1} toll entries, {t?.Count(kv => now - kv.Value < 24) ?? -1} from the last 24 h; " +
                       $"cwe_frontier {JsonOf(fb)} characters; {fb?.TollsPaid ?? -1} tolls paid in all");
            }

            // 2. A 0.1 save, as 0.1 writes it (one "cwe_frontier" string; under the limit, so it loads): 300 passages older than a
            // day and 50 recent. The save is written in 0.1's form by a test prefix on SyncData (test code only); the load is
            // the build's own. Fixed, the old string is read and cut to the last day of passages it holds.
            Dictionary<string, double> tolled = TolledOf(fb);
            if (tolled == null) { Fail("the toll table can't be read"); yield break; }
            double at = CampaignTime.Now.ToHours;
            for (int i = 0; i < 300; i++) tolled[$"cwe_test_caravan_v1old_{i:D4}|wild_fort_test"] = at - 30.0 - i * 0.01;
            for (int i = 0; i < 50; i++) tolled[$"cwe_test_caravan_v1new_{i:D4}|wild_fort_test"] = at - 1.0;
            Record($"  a save in 0.1's form: 300 entries older than 24 h and 50 from the last hour injected, {tolled.Count} entries, cwe_frontier {JsonOf(fb)} characters");
            var harmony = new Harmony("cwe.test.tollv1");
            bool patched = false;
            try
            {
                harmony.Patch(AccessTools.Method(typeof(FrontierBehavior), "SyncData"), prefix: new HarmonyMethod(typeof(AutoTestPlay), nameof(FrontierSaveAsV1)));
                patched = true;
            }
            catch (Exception e) { Record($"  (the 0.1-form prefix could not be applied: {e.GetType().Name}: {e.Message}; this step is skipped)"); }
            if (patched)
            {
                _tollV1Writes = 0;
                bool ok1 = false;
                foreach (float w in TollSaveReload("cwe_test_tollv1_" + Guid.NewGuid().ToString("N").Substring(0, 8), b => ok1 = b, () => harmony.UnpatchAll("cwe.test.tollv1"))) yield return w;
                Record($"  (written in 0.1's form: {_tollV1Writes} save(s) through the prefix, which is off again for the load)");
                Check(ok1, "a save in 0.1's form (one cwe_frontier string) loads");
                if (!ok1) { Record("  (no world to go on in: the run ends here)"); yield break; }
                fb = FrontierBehavior.Instance;
                Dictionary<string, double> v1 = TolledOf(fb);
                int v1Old = v1?.Keys.Count(k => k.StartsWith("cwe_test_caravan_v1old_")) ?? -1, v1New = v1?.Keys.Count(k => k.StartsWith("cwe_test_caravan_v1new_")) ?? -1;
                Record($"  after loading the 0.1-form save: {v1?.Count ?? -1} entries ({v1New} of the 50 recent, {v1Old} of the 300 old), cwe_frontier {JsonOf(fb)} characters");
                Check(v1New == 50 && v1Old == 0, $"the 0.1-form table is cut to its last day on load: recent {v1New} of 50 kept, old {v1Old} of 300 left");
                tolled = TolledOf(fb);
                if (tolled == null) { Fail("the toll table can't be read after the load"); yield break; }
                at = CampaignTime.Now.ToHours;
            }

            // 3. An oversized table, saved and loaded.
            for (int i = 0; i < 600; i++) tolled[$"cwe_test_caravan_old_{i:D4}|wild_fort_test"] = at - 30.0 - i * 0.01;
            for (int i = 0; i < 600; i++) tolled[$"cwe_test_caravan_new_{i:D4}|wild_fort_test"] = at - 1.0;
            Record($"  injected 600 entries older than 24 h and 600 from the last hour: {tolled.Count} entries, cwe_frontier {JsonOf(fb)} characters before the save");
            int pruned = TolledOf(fb).Count(kv => at - kv.Value < 24);
            bool ok2 = false;
            foreach (float w in TollSaveReload("cwe_test_toll_" + Guid.NewGuid().ToString("N").Substring(0, 8), b => ok2 = b, null)) yield return w;
            Check(ok2, "the save with the big toll table loads");
            if (!ok2) { Record("  (no world to go on in: the run ends here)"); yield break; }
            fb = FrontierBehavior.Instance;
            Dictionary<string, double> after = TolledOf(fb);
            int recent = after?.Keys.Count(k => k.StartsWith("cwe_test_caravan_new_")) ?? -1, stale = after?.Keys.Count(k => k.StartsWith("cwe_test_caravan_old_")) ?? -1;
            int chars = JsonOf(fb);
            Check(recent == 600, $"after the load the 600 recent entries are there ({recent})");
            Check(stale == 0, $"after the load the entries older than 24 h are gone ({stale})");
            // (Over 32,767 characters it could only have come back in chunks: one string that size can't be read.)
            Record($"  after the load: {after?.Count ?? -1} entries ({pruned} of the last 24 h were saved), cwe_frontier {chars} characters = {(chars + 7999) / 8000} chunks of 8,000 " +
                   $"(cwe_frontier_v2_0 .. _{(chars + 7999) / 8000 - 1}); over the 32,767 limit for one string: {chars > 32767}");
            Check(chars > 32767, $"the table that came back is larger than one save string can hold ({chars} > 32,767), so it was read from chunks");
            MobileParty.MainParty?.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(60f));
        }

        private static int _tollV1Writes;

        /// <summary>Test only: FrontierBehavior's save written in 0.1's form (the whole Data as one "cwe_frontier" string).</summary>
        private static bool FrontierSaveAsV1(FrontierBehavior __instance, IDataStore dataStore)
        {
            if (!dataStore.IsSaving) return true;
            object d = FrontierData(__instance);
            if (d == null) return true;
            string json = JsonConvert.SerializeObject(d);
            dataStore.SyncData("cwe_frontier", ref json);
            _tollV1Writes++;
            return false;
        }

        /// <summary>Saved under <paramref name="name"/>, back to the main menu (<paramref name="beforeLoad"/> run there), loaded and
        /// the world opened again; <paramref name="done"/> is told whether it loaded. The save is deleted after.</summary>
        private IEnumerable<float> TollSaveReload(string name, Action<bool> done, Action beforeLoad)
        {
            Check(SaveService.SaveAs(name), $"save as {name}");
            for (int i = 0; i < 60 && SaveService.IsSaving; i++) yield return 0.5f;
            Check(MBSaveLoad.IsSaveGameFileExists(name), "saved");
            GameplayPatches.AllowEndOpenWorld = true;
            Record("  ending the game (to the main menu)");
            MBGameManager.EndGame();
            for (int i = 0; i < 120 && !(Game.Current == null && GameStateManager.Current?.ActiveState is InitialState); i++) yield return 0.5f;
            GameplayPatches.AllowEndOpenWorld = false;
            beforeLoad?.Invoke();
            LoadResult loaded = TryLoad(name, out string error);
            Record($"  {name}: {(loaded == null ? "no result" : loaded.Successful ? "loaded" : "NOT loaded")}{(error != null ? "; " + error : "")}");
            if (loaded == null || !loaded.Successful)
            {
                try { MBSaveLoad.DeleteSaveGame(name); } catch (Exception) { }
                done(false);
                yield break;
            }
            MBGameManager.StartNewGame(new SandBox.SandBoxGameManager(loaded));
            Mission old = _world;
            for (int i = 0; i < 400 && !(OpenWorldCampaignContext.Current != null && OpenWorldCampaignContext.Current.Mission != old && OpenWorldCampaignContext.Current.Mission.MainAgent != null && OpenWorldCampaignContext.Current.Mission.CurrentTime > 10f); i++) yield return 0.5f;
            if (OpenWorldCampaignContext.Current != null) _world = OpenWorldCampaignContext.Current.Mission;
            yield return 3f;
            try { MBSaveLoad.DeleteSaveGame(name); } catch (Exception) { }
            done(FrontierBehavior.Instance != null && _world != old);
        }

        private static LoadResult TryLoad(string name, out string error)
        {
            error = null;
            try { return MBSaveLoad.LoadSaveGameData(name); }
            catch (Exception e) { error = $"{e.GetType().Name}: {e.Message}"; return null; }
        }

        private static object FrontierData(FrontierBehavior fb) =>
            fb == null ? null : typeof(FrontierBehavior).GetField("D", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(fb);

        private static Dictionary<string, double> TolledOf(FrontierBehavior fb)
        {
            object d = FrontierData(fb);
            return d?.GetType().GetField("Tolled", BindingFlags.Public | BindingFlags.Instance)?.GetValue(d) as Dictionary<string, double>;
        }

        private static int JsonOf(FrontierBehavior fb)
        {
            object d = FrontierData(fb);
            try { return d == null ? -1 : JsonConvert.SerializeObject(d).Length; }
            catch (Exception) { return -1; }
        }
    }
}
