using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using psai.Editor;
using PsaiCore = psai.net.PsaiCore;
using PsaiResult = psai.net.PsaiResult;
using TaleWorlds.ModuleManager;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Pb
{
    /// <summary>R-141 (pb_music): Persistent Bannerlord's tunes in native music, never replacing it.
    /// <list type="bullet">
    /// <item><b>Travel.</b> Every module whose project.mbproj names soln_soundtrack adds its Music/soundtrack.xml, and PSAI
    /// merges them as whole themes (Logik.LoadSoundtrackFromProjectFile, PsaiProject.MergeProjects: _themes.AddRange). The
    /// companion's themes are PbRules.ThemeBase + a native theme id. A prefix on PsaiProject.BuildPsaiDotNetSoundtrackFromProject
    /// (the one call that turns the merged project into the playing soundtrack) moves their groups into that native theme
    /// when pb_music is on, and drops them when it is off: native then picks among its own tracks and ours by its own
    /// weights (intensity, play count, a group never following itself).</item>
    /// <item><b>The load can beat the patch.</b> MBMusicManager loads the soundtrack on a thread-pool job started before
    /// the sub-modules load; Module.EnsureAsyncJobsAreFinished waits for it only after them. If it built before our prefix
    /// was in, the main menu reloads it once (PsaiCore.LoadSoundtrackFromProjectFile, public) before any music has played.</item>
    /// <item><b>Taverns and halls.</b> The companion's pb_r141_music_tracks.xml (SettlementMusicData) is loaded by code after
    /// SandBox registers the type (SandBoxSubModule.OnGameInitializationFinished), so native's SettlementMusiciansCampaignBehavior
    /// and our TavernLife.PlayListFor see it; with the switch off it is never read. Each track plays a module sound
    /// (pb_r141_music_sounds.xml) by name, as MusicianGroup does (SoundEvent.GetEventIdFromString).</item>
    /// </list></summary>
    public static class PbMusic
    {
        public const string Companion = "CalradiaWorldEnginePB";
        private static bool _built;
        public static int Merged, Dropped;

        /// <summary>Only when the companion module is loaded: without it nothing of ours is in the soundtrack.</summary>
        public static bool CompanionLoaded
        {
            get
            {
                try { return Array.IndexOf(TaleWorlds.Engine.Utilities.GetModulesNames(), Companion) >= 0; }
                catch (Exception) { return true; }   // no engine (the offline harmonycheck): patch, so the target is checked
            }
        }

        public static void Apply(Harmony h)
        {
            if (!CompanionLoaded) return;
            var m = AccessTools.Method(typeof(PsaiProject), nameof(PsaiProject.BuildPsaiDotNetSoundtrackFromProject));
            if (m == null) { Log.Info("pb_music: PsaiProject.BuildPsaiDotNetSoundtrackFromProject not found; PB themes not merged"); return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(PbMusic), nameof(BuildPrefix)));
        }

        private static void BuildPrefix(PsaiProject __instance)
        {
            try
            {
                bool on = BattleSettings.PbMusic;
                if (on && !AudioStaged()) { on = false; Log.Info("pb_music: the companion's Music/PC audio is not staged (stage_pb.ps1 -Music): PB tunes left out"); }
                Merge(__instance, on);
                _built = true;
            }
            catch (Exception e) { Log.Info("pb_music: merge threw " + e.GetType().Name + ": " + e.Message); }
        }

        /// <summary>The rendered tunes are where PSAI opens them (module/Music/PC/name.ogg: PlatformLayerStandalone).</summary>
        private static bool AudioStaged()
        {
            string dir = CompanionDir();
            try { return dir != null && File.Exists(Path.Combine(dir, "Music", "PC", "pb_kalenda_maya.ogg")); }
            catch (Exception) { return false; }
        }

        /// <summary>The companion's folder, or null when it is not loaded: ModuleHelper.GetModuleFullPath throws
        /// KeyNotFoundException for a module that isn't in the load (vc13 run 1, 11-30: pb_music=1 without the companion).
        /// vc14 run 20261201_161229: the try caught it, but the throw still reached CrashProbe's first-chance log at every
        /// load, so the module list is asked first and nothing is thrown.</summary>
        private static string CompanionDir()
        {
            if (!CompanionLoaded) return null;
            try { return ModuleHelper.GetModuleFullPath(Companion); }
            catch (Exception) { return null; }
        }

        /// <summary>Our themes into native's (on) or out (off), by PbRules.Step.</summary>
        public static void Merge(PsaiProject project, bool on)
        {
            var native = new HashSet<int>();
            foreach (Theme t in project.Themes) if (!PbRules.IsPbTheme(t.Id)) native.Add(t.Id);
            int merged = 0, dropped = 0;
            for (int i = project.Themes.Count - 1; i >= 0; i--)
            {
                Theme t = project.Themes[i];
                switch (PbRules.Step(t.Id, on, native, out int target))
                {
                    case PbRules.MergeStep.MoveInto:
                        Theme into = project.GetThemeById(target);
                        foreach (Group g in t.Groups) { into.Groups.Add(g); merged++; }
                        project.Themes.RemoveAt(i);
                        break;
                    case PbRules.MergeStep.Drop:
                        dropped += t.Groups.Count;
                        project.Themes.RemoveAt(i);
                        break;
                }
            }
            project.DoUpdateAllParentThemeIdsAndGroupsOfChildPsaiEntities();
            Merged = merged; Dropped = dropped;
            if (merged + dropped > 0) Log.Info($"pb_music: {merged} PB tunes joined native travel themes, {dropped} left out (pb_music {(on ? 1 : 0)})");
        }

        /// <summary>The main menu: the soundtrack is loaded (Module.EnsureAsyncJobsAreFinished) and no music has played. If it
        /// was built before our prefix, build it again with it.</summary>
        public static void OnBeforeInitialModuleScreenSetAsRoot()
        {
            if (_built || !CompanionLoaded) return;
            var modules = new List<string>();
            bool pb = false;
            foreach (MbObjectXmlInformation x in XmlResource.MbprojXmls)
            {
                if (x.Id != "soln_soundtrack") continue;
                modules.Add(x.ModuleName);
                pb |= x.ModuleName == Companion;
            }
            if (!pb) return;
            PsaiResult r = PsaiCore.Instance.LoadSoundtrackFromProjectFile(modules);
            Log.Info($"pb_music: the soundtrack had loaded before the merge; reloaded ({r}; {Merged} joined, {Dropped} left out)");
        }

        /// <summary>After SandBox registers MusicTrack (its OnGameInitializationFinished runs before ours: it is a dependency).</summary>
        public static void OnGameInitializationFinished()
        {
            if (!BattleSettings.PbMusic) return;
            string dir = CompanionDir();
            if (dir == null) { Log.Info("pb_music: " + Companion + " is not loaded: taverns keep native's tracks only"); return; }
            string path = Path.Combine(dir, "ModuleData", "pb_r141_music_tracks.xml");
            if (!File.Exists(path)) { Log.Info("pb_music: no " + path + " (companion not staged): taverns keep native's tracks only"); return; }
            MBObjectManager.Instance.LoadOneXmlFromFile(path, null, true);
            int n = 0;
            foreach (SandBox.Objects.SettlementMusicData m in MBObjectManager.Instance.GetObjectTypeList<SandBox.Objects.SettlementMusicData>())
                if (m.StringId.StartsWith("pb_", StringComparison.Ordinal)) n++;
            Log.Info($"pb_music: {n} PB tavern and hall tracks loaded beside native's");
        }
    }
}
