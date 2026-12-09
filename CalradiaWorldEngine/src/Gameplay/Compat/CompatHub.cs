using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.ModuleManager;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>The master compat patch's hub (switch compat_hub; tools/design/MASTER_COMPAT.md). Once per campaign, at the first hour after
    /// the session starts (when every bridge has looked for its mod), it reads the loaded modules and the master manifest
    /// (ModuleData/compat_manifest.tsv), and writes compat_report.txt beside cwe_log.txt: one line per mod, which of our bridges and
    /// integration submods serve it, and what needs the player's attention. One line on screen only when something does. It changes no
    /// mod's behaviour: the bridges stay behind their own switches and gates. Rules: CompatHubRules.</summary>
    public sealed class CompatHub : CampaignBehaviorBase
    {
        public const string ManifestPath = "ModuleData/compat_manifest.tsv";
        private bool _done;

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHour);
        }

        public override void SyncData(IDataStore dataStore) { }

        private void OnHour()
        {
            if (_done) return;
            _done = true;
            try { Run(); }
            catch (Exception e) { Log.Info("compat hub: report failed: " + e.GetType().Name + ": " + e.Message); }
        }

        /// <summary>Whether our integration submod for a mod is on (its gate found the mod's types and its switch is on).</summary>
        public static bool? SubmodActive(string submod)
        {
            try
            {
                switch (submod)
                {
                    case "sas": return SaSBridge.Ready || ServeAsSoldierCompat.StandsDown;
                    case "diplomacy": return DiplomacyCompat.Loaded || Diplomacy.DiplomacyCompat.EnvoysOn || Diplomacy.DiplomacyCompat.PactsOn;
                    case "bellum": return Bellum.BellumCompat.On;
                    case "fourberie": return FourberieWorldBehavior.Loaded && (FourberieWorldBehavior.RumoursOn || FourberieWorldBehavior.WitnessesOn);
                    case "living_economy": return LivingEconomyBridge.Active;
                    case "customspawns": return CustomSpawnsCompat.Active;
                    case "aii": return AiiFacts.AiiLoaded;
                    case "retinues": return RetinuesCombatCache.Loaded;
                    case "feastmod": return FeastMod.FeastModCompat.Loaded;
                    case "tournaments": return Tournaments.TournamentCompat.Txp || Tournaments.TournamentCompat.Aor || Tournaments.TournamentCompat.Mae;
                }
            }
            catch (Exception) { return false; }
            return null;
        }

        private static void Run()
        {
            string path = Path.Combine(ModulePaths.Own, ManifestPath.Replace('/', Path.DirectorySeparatorChar));
            CompatHubRules.Manifest m = CompatHubRules.Parse(File.Exists(path) ? File.ReadAllText(path) : null);
            var loaded = new List<CompatHubRules.Loaded>();
            foreach (string id in TaleWorlds.Engine.Utilities.GetModulesNames())
            {
                string name = id, version = "";
                try
                {
                    var info = ModuleHelper.GetModuleInfo(id);
                    if (info != null) { name = info.Name ?? id; version = info.Version.ToString(); }
                }
                catch (Exception) { }
                loaded.Add(new CompatHubRules.Loaded(id, name, version));
            }
            List<CompatHubRules.Line> lines = CompatHubRules.Report(m, loaded, SubmodActive);
            int attention = CompatHubRules.Count(lines, CompatHubRules.Level.Attention);
            var sb = new StringBuilder();
            sb.AppendLine($"Open World compat report, {DateTime.Now:yyyy-MM-dd HH:mm}: {loaded.Count} modules loaded, {m.Rows.Count} in the master manifest, {attention} need attention");
            foreach (string p in m.Problems) sb.AppendLine("manifest problem: " + p);
            foreach (CompatHubRules.Line l in lines) sb.AppendLine(l.ToString());
            string report = Path.Combine(ModulePaths.Own, "compat_report.txt");
            try { File.WriteAllText(report, sb.ToString()); }
            catch (Exception e) { Log.Info("compat hub: could not write compat_report.txt: " + e.Message); }
            Log.Info($"compat hub: {loaded.Count} modules, {CompatHubRules.Count(lines, CompatHubRules.Level.Ok)} served, " +
                     $"{CompatHubRules.Count(lines, CompatHubRules.Level.Info)} generic, {attention} need attention, {m.Problems.Count} manifest problems (compat_report.txt)",
                     onScreen: attention > 0);
            foreach (CompatHubRules.Line l in lines) if (l.Level == CompatHubRules.Level.Attention) Log.Info("compat hub: " + l.Text);
        }
    }
}
