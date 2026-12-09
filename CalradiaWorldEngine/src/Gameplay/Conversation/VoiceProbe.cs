using System;
using System.IO;
using System.Linq;
using System.Reflection;
using SandBox.Missions.MissionLogics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Conversation
{
    /// <summary>
    /// The voice plumbing, proved with no new assets (tools/design/VOICE_LIPSYNC.md, battle_settings voice_test_mapping, off in the
    /// shipping profile): one of our lines is mapped to native's own clips by the same registration a module's
    /// ModuleData/Languages/language_data.xml gets at start-up, only later and from ModuleData/VoiceTest. With the switch on the
    /// arm-wrestler's "What's the wager?" plays a native clip with native's lip sync in a real game too; the words won't match.
    /// Nothing is copied: the mapping's paths climb out to SandBox and NavalDLC. The test word play:voicetest is AutoTestVoice.
    /// </summary>
    internal static class VoiceProbe
    {
        /// <summary>Alive/ArmWrestle.cs's line, word for word: voices are found by the id.</summary>
        public const string LineId = "cwe_arm_stake";
        public const string LineText = "{=cwe_arm_stake}Ha! You? Sit, then. What's the wager?";

        private static bool _registered;

        /// <summary>Reads the test mapping into native's voice table: AddLocalizationXml as Module.LoadSingleModule does, then native
        /// reloads the language's voice files, ours among them. Main thread; idempotent. The voice table is reloaded whole, so
        /// native's own lines come back too (logged).</summary>
        public static bool Register()
        {
            if (!BattleSettings.VoiceTestMapping) return false;
            if (_registered) return true;
            try
            {
                // Relative, the form native's module folders have ("..\..\Modules\SandBox"): the engine opens these from the bin folder.
                string root = BasePath.Name + "Modules/" + Path.GetFileName(ModulePaths.Own) + "/ModuleData/VoiceTest";
                string file = root + "/ModuleData/Languages/language_data.xml";
                if (!File.Exists(file))
                {
                    Log.Info($"voice probe: {file} is not there (from {Directory.GetCurrentDirectory()})");
                    return false;
                }
                LocalizedTextManager.AddLocalizationXml(root);
                bool changed = MBTextManager.TryChangeVoiceLanguage("English");
                VoiceObject ours = LocalizedVoiceManager.GetLocalizedVoice(LineId);
                VoiceObject native = LocalizedVoiceManager.GetLocalizedVoice("Bm7U7TgG");   // a looter's line: the reload kept native's
                string first = ours != null && ours.VoicePaths.Count > 0 ? ours.VoicePaths[0].Replace("$PLATFORM", "PC") + ".ogg" : null;
                Log.Info($"voice probe: registered from {root}; voice language reloaded {changed}; {LineId} has {ours?.VoicePaths.Count ?? 0} clips, native's Bm7U7TgG {native?.VoicePaths.Count ?? 0}; " +
                         $"first clip {first ?? "none"} {(first != null && File.Exists(first) ? "on disk" : "NOT on disk")}");
                _registered = ours != null;
                return _registered;
            }
            catch (Exception e)
            {
                Log.Info($"voice probe: registering threw {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        /// <summary>What native finds for a line and a speaker, the same call ConversationManager.ProcessSentence makes: empty is silence.
        /// (This call also writes native's "[VOICEOVER]Sound path found:" line to the rgl log when it finds one.)</summary>
        public static string SoundPathFor(TextObject line, CharacterObject speaker, out string voiceId)
        {
            voiceId = null;
            if (speaker == null || !MBTextManager.TryGetVoiceObject(line, out VoiceObject vo, out voiceId)) return "";
            return Campaign.Current.Models.VoiceOverModel.GetSoundPathForCharacter(speaker, vo);
        }

        /// <summary>Whether a clip and its lip-sync file are on disk, from the game's working directory as the engine sees them.</summary>
        public static string OnDisk(string soundPath)
        {
            if (string.IsNullOrEmpty(soundPath)) return "no path";
            string xml = soundPath.Substring(0, soundPath.LastIndexOf('.')) + ".xml";
            return $"ogg {(File.Exists(soundPath) ? new FileInfo(soundPath).Length + " bytes" : "MISSING")}, xml {(File.Exists(xml) ? new FileInfo(xml).Length + " bytes" : "MISSING")}";
        }

        private static readonly FieldInfo SoundEventField = typeof(CampaignMissionComponent).GetField("_soundEvent", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>CampaignMissionComponent's playing sound, or null: the one thing it keeps of a line.</summary>
        public static SoundEvent CurrentSound(Mission mission) =>
            mission?.GetMissionBehavior<CampaignMissionComponent>() is CampaignMissionComponent c ? SoundEventField?.GetValue(c) as SoundEvent : null;
    }
}
