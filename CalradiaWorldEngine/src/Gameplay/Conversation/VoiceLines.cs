using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using SandBox.Missions.MissionLogics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Conversation.Tags;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Conversation
{
    /// <summary>
    /// Our own voiced lines (tools/design/VOICE_LIPSYNC.md; battle_settings voice_lines, 0 in the shipping profile). The pack in
    /// ModuleData/Voice (tools/voice/voice_pack.py: synthetic voices, each designed from a written description, Rhubarb lip sync)
    /// is read into native's voice table at run time, the way a module's ModuleData/Languages is read at start-up, so native's
    /// own player (CampaignMissionComponent) plays a clip and its lip sync like any of native's.
    /// <list type="bullet">
    /// <item><b>Which line:</b> our lines mostly carry no id native can find a voice by, so a line is found by its words: the key
    /// is "cwe_v_" + SHA-1 (8 hex) of the line as rendered, without a {=id} prefix or tags, whitespace collapsed, lower case.
    /// The lookup sits in our VoiceOverModel (<see cref="CweVoiceOverModel"/>), which ConversationManager.ProcessSentence calls
    /// for every sentence right after MBTextManager.TryGetVoiceObject: when native found nothing, the model hashes the sentence
    /// on screen (ConversationManager.CurrentSentenceText). (Not a Harmony postfix on TryGetVoiceObject, as section 3a had it:
    /// that method is a few bytes of IL the JIT may inline into ProcessSentence, where a patch would never run; the model is
    /// always called through its virtual method.)</item>
    /// <item><b>Which voice:</b> one person keeps one voice. The pack's clip names are native's scheme plus a voice name,
    /// &lt;accent&gt;_&lt;gender&gt;_&lt;persona&gt;_&lt;voice&gt;_&lt;key&gt;; a voice serves a role (guard, keeper, merchant, towns,
    /// townsold = an elder). A speaker's role comes from the character's occupation, the voice within it from a stable seed
    /// (a hero's id; anyone else's agent index and character id), the elder voices for speakers 50 and older. A line that
    /// voice has no take of stays silent rather than change voices mid-talk. Lords, wanderers and companions are left to native
    /// (they speak with native's actors elsewhere); the player never speaks.</item>
    /// <item><b>A speaker removed mid-clip</b> (battle_settings voice_removed_guard): native lets a line's sound go by reaching for
    /// the speaker's visuals in a later tick; the open world can remove a partner in mid-talk (OpenWorldConversations.OnAgentRemoved),
    /// so the clip is stopped and its lip sync let go while the agent is still whole.</item>
    /// </list>
    /// </summary>
    internal static partial class VoiceLines
    {
        public const string PackFolder = "ModuleData/Voice";
        public const string KeyPrefix = "cwe_v_";

        private static bool _tried, _registered;
        private static readonly HashSet<string> OurKeys = new HashSet<string>();
        /// <summary>accent|gender|role -> voice names, sorted.</summary>
        private static readonly Dictionary<string, List<string>> Cast = new Dictionary<string, List<string>>();
        private static readonly Dictionary<string, HashSet<string>> VoiceKeys = new Dictionary<string, HashSet<string>>();

        public static bool Registered => _registered;
        public static bool Active => _registered && BattleSettings.VoiceLines;
        public static int KeyCount => OurKeys.Count;
        public static int ClipCount { get; private set; }
        public static string CastSummary => string.Join("; ", Cast.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}: {string.Join(" ", kv.Value)}"));

        /// <summary>What the model decided for the last sentence it was asked about (tests and the log).</summary>
        public sealed class Decision
        {
            public string Text, Key, Speaker, CharacterId, Role, Voice, Path, Why;
            public int AgentIndex = -1, Seq;
            public bool Ours;
            public void Because(string why) => Why = Why == null ? why : Why + "; " + why;
            public override string ToString() =>
                $"{Speaker} ({CharacterId}, agent {AgentIndex}, role {Role}, voice {Voice ?? "-"}): \"{Text}\" key {Key} -> {(string.IsNullOrEmpty(Path) ? "silent" : Path)}{(Why != null ? " (" + Why + ")" : "")}";
        }

        public static Decision Last;
        /// <summary>Every decision on one of our lines, numbered (the last 64): a test reads what was said since its last look.</summary>
        public static readonly List<Decision> Recent = new List<Decision>();
        public static int Seq;
        public static int Played, Silent, Released, BySourceWords;
        private static readonly Dictionary<string, string> VoiceByPerson = new Dictionary<string, string>();

        private static readonly FieldInfo SentenceTextField = typeof(ConversationManager).GetField("_currentSentenceText", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo TextContextField = typeof(MBTextManager).GetField("TextContext", BindingFlags.Static | BindingFlags.NonPublic);
        private static FieldInfo _contextVariables;
        private static readonly Regex Shell = new Regex(@"^\s*\{([A-Za-z0-9_]+)\}\s*$");

        /// <summary>
        /// The key of the sentence on screen from its English source words, when the text language is not English: a TextObject's
        /// Value is always the English it was written in ("{=6SppoTum}Yes? What do you want?"), translated only as it renders. The
        /// words after the id are rendered with the line's own variables and the global ones ({?PLAYER.GENDER}...) but no
        /// translation ("{=!}"). A shell "{=!}{NAME}" (DoorGuardTalk's refusal, AskDialogue's answers) stands for its variable's
        /// line, as native's own voice lookup reads it (MBTextManager.ProcessTextForVocalization). Null for a line with no id
        /// (it renders the same in every language, so the rendered key already said all there is), on any failure, and always in
        /// English (where the rendered key is the source key).
        /// </summary>
        public static string SourceKey(ConversationManager cm)
        {
            if (MBTextManager.ActiveTextLanguage == "English") return null;
            TextObject to = SentenceTextField?.GetValue(cm) as TextObject;
            for (int depth = 0; to != null && depth < 4; depth++)
            {
                string v = to.Value ?? "";
                if (v.Length < 3 || v[0] != '{' || v[1] != '=') return null;
                int close = v.IndexOf('}');
                if (close < 0) return null;
                string id = v.Substring(2, close - 2), body = v.Substring(close + 1);
                if (id != "!")
                {
                    string english = new TextObject("{=!}" + body, to.Attributes).ToString();
                    return string.IsNullOrWhiteSpace(english) ? null : Key(MBTextManager.DiscardAnimationTags(english));
                }
                Match m = Shell.Match(body);
                if (!m.Success) return null;
                to = ShellVariable(m.Groups[1].Value, to);
            }
            return null;
        }

        /// <summary>A shell's variable: the line's own first, then the global ones (MBTextManager.SetTextVariable).</summary>
        private static TextObject ShellVariable(string name, TextObject parent)
        {
            if (parent.Attributes != null && parent.Attributes.TryGetValue(name, out object own)) return own as TextObject;
            object context = TextContextField?.GetValue(null);
            if (context == null) return null;
            if (_contextVariables == null) _contextVariables = context.GetType().GetField("_variables", BindingFlags.Instance | BindingFlags.NonPublic);
            return _contextVariables?.GetValue(context) is Dictionary<string, TextObject> vars && vars.TryGetValue(name, out TextObject t) ? t : null;
        }

        /// <summary>The key of a line as the game renders it (tools/voice/voice_pack.py voice_key computes the same).</summary>
        public static string Key(string rendered)
        {
            string t = rendered ?? "";
            t = Regex.Replace(t, @"^\{=[^}]*\}", "");
            t = Regex.Replace(t, "<[^>]*>", "");
            t = string.Join(" ", t.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
            using (SHA1 sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(t));
                var sb = new StringBuilder(KeyPrefix, 14);
                for (int i = 0; i < 4; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>Reads the pack into native's voice table (main thread). Called from OpenWorldConversations.AfterStart, so each world
        /// checks it is still there (a reload of the voice language elsewhere would have dropped it) and reads it again if not.</summary>
        public static bool Register()
        {
            if (!BattleSettings.VoiceLines) return false;
            if (_tried && OurKeys.Count == 0) return false;   // no pack: said once
            if (_registered && LocalizedVoiceManager.GetLocalizedVoice(OurKeys.First()) != null) return true;
            _tried = true;
            _registered = false;
            try
            {
                // Relative, the form native's module folders have ("../../Modules/SandBox"): the engine opens clips from the bin folder.
                // <module>/voice_pack.txt may name another folder under Modules that holds ModuleData/Voice (a test run's pack kept
                // out of the shared test module: run_autotest -RunFiles "voice_pack.txt=CalradiaWorldEngineVoicePack").
                string packModule = Path.GetFileName(ModulePaths.Own);
                string pointer = Path.Combine(ModulePaths.Own, "voice_pack.txt");
                if (File.Exists(pointer))
                {
                    string other = File.ReadAllText(pointer).Trim('﻿', ' ', '\t', '\r', '\n');
                    if (other.Length > 0 && other.IndexOfAny(Path.GetInvalidFileNameChars()) < 0) packModule = other;
                    Log.Info($"voice lines: voice_pack.txt names the pack's folder: Modules/{packModule}");
                }
                string root = BasePath.Name + "Modules/" + packModule + "/" + PackFolder;
                string languages = root + "/ModuleData/Languages";
                string table = languages + "/VoicedLines/cwe_voiced_lines_en.xml";
                if (!File.Exists(languages + "/language_data.xml") || !File.Exists(table))
                {
                    Log.Info($"voice lines: no pack at {languages} (from {Directory.GetCurrentDirectory()}) -- our lines stay silent");
                    return false;
                }
                _languagesRoot = languages;   // ambient talk (VoiceLines.Ambient.cs) plays clips by path
                if (OurKeys.Count == 0) ReadIndex(table);
                if (OurKeys.Count == 0) { Log.Info($"voice lines: {table} holds no cwe_v_ lines"); return false; }
                LocalizedTextManager.AddLocalizationXml(root);   // a second call adds nothing: LanguageData keeps a voice file once
                string language = ActiveVoiceLanguage();
                bool reloaded = MBTextManager.TryChangeVoiceLanguage(language);
                string probe = OurKeys.FirstOrDefault();
                VoiceObject vo = probe != null ? LocalizedVoiceManager.GetLocalizedVoice(probe) : null;
                string first = vo != null && vo.VoicePaths.Count > 0 ? vo.VoicePaths[0].Replace("$PLATFORM", "PC") + ".ogg" : null;
                _registered = vo != null;
                Log.Info($"voice lines: pack {root} read into native's voice table (language {language}, reloaded {reloaded}): {OurKeys.Count} lines, {ClipCount} clips; " +
                         $"cast {CastSummary}; first clip {first ?? "none"} {(first != null && File.Exists(first) ? "on disk" : "NOT on disk")}" +
                         (_registered ? "" : " -- NOT registered: our lines stay silent"));
                // D162: the lip guard ends a line at its words' length (the table's talk="..."); a table without them (an old pack, or new
                // clips copied under an old table: run 20261202_205856) leaves the guard nothing to act on. Said once, plainly, at load.
                Log.Info($"voice lines: D162 talk lengths for {TalkByClip.Count} of {ClipCount} clips" +
                         (BattleSettings.LipSyncGuard && TalkByClip.Count < ClipCount ? $" -- lip_sync_guard is on but {ClipCount - TalkByClip.Count} clips have no talk length: their lips go only when their sound is seen stopped (the old risk)" : ""));
                return _registered;
            }
            catch (Exception e)
            {
                Log.Info($"voice lines: registering threw {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        private static string ActiveVoiceLanguage()
        {
            try
            {
                FieldInfo f = typeof(MBTextManager).GetField("_activeVoiceLanguageId", BindingFlags.Static | BindingFlags.NonPublic);
                if (f?.GetValue(null) is string s && s.Length > 0) return s;
            }
            catch (Exception)
            {
            }
            return "English";
        }

        /// <summary>Our own index of the pack: its keys, and the cast by accent, gender and role, read from the clip names.</summary>
        private static void ReadIndex(string table)
        {
            var doc = new XmlDocument();
            doc.Load(table);
            foreach (XmlNode vo in doc.GetElementsByTagName("VoiceOver"))
            {
                string key = vo.Attributes?["id"]?.Value;
                if (key == null || !key.StartsWith(KeyPrefix)) continue;
                OurKeys.Add(key);
                foreach (XmlNode v in vo.ChildNodes)
                {
                    if (v.Name != "Voice") continue;
                    if (!ParseClip(v.Attributes?["path"]?.Value, out string accent, out string gender, out string voice, out string clipKey) || clipKey != key) continue;
                    ClipCount++;
                    string slot = accent + "|" + gender + "|" + RoleOfVoice(voice);
                    if (!Cast.TryGetValue(slot, out List<string> names)) Cast[slot] = names = new List<string>();
                    if (!names.Contains(voice)) { names.Add(voice); names.Sort(StringComparer.Ordinal); }
                    if (!VoiceKeys.TryGetValue(voice, out HashSet<string> keys)) VoiceKeys[voice] = keys = new HashSet<string>();
                    keys.Add(key);
                    NoteClip(accent, voice, key, v.Attributes?["path"]?.Value, v.Attributes?["talk"]?.Value);
                    if (!CastVoices.TryGetValue(accent, out List<VoiceCasting.Voice> list)) CastVoices[accent] = list = new List<VoiceCasting.Voice>();
                    if (!list.Exists(x => x.Name == voice)) list.Add(VoiceCasting.FromName(accent, voice, gender == "female"));
                }
            }
            // The pack's cast table (voice_pack.py finish): the voices' ages and classes as cast. Voices it does not list keep their names' traits.
            string castFile = Path.Combine(Path.GetDirectoryName(table) ?? "", "cwe_cast.tsv");
            int rows = 0;
            if (File.Exists(castFile))
                foreach (string line in File.ReadAllLines(castFile))
                {
                    VoiceCasting.Voice row = VoiceCasting.ParseRow(line);
                    if (row == null || !CastVoices.TryGetValue(row.Accent, out List<VoiceCasting.Voice> list)) continue;
                    int i = list.FindIndex(x => x.Name == row.Name && x.Female == row.Female);
                    if (i < 0) continue;   // a voice with no clips in this pack
                    list[i] = row;
                    rows++;
                }
            Log.Info($"voice lines: casting from {(rows > 0 ? rows + " cast rows" : "the voices' names (no cast table)")}: {string.Join("; ", CastVoices.Values.SelectMany(l => l).Select(v => v.ToString()))}");
        }

        /// <summary>The pack's voices by accent with their cast traits (voice_casting).</summary>
        private static readonly Dictionary<string, List<VoiceCasting.Voice>> CastVoices = new Dictionary<string, List<VoiceCasting.Voice>>();
        private static readonly List<VoiceCasting.Voice> CastScratch = new List<VoiceCasting.Voice>(8);
        /// <summary>People whose speech no voice fits (on screen only), for the log and tests.</summary>
        public static int Uncast { get; private set; }

        /// <summary>…/&lt;accent&gt;_&lt;gender&gt;_&lt;persona&gt;_&lt;voice&gt;_cwe_v_xxxxxxxx (the accent may hold underscores: imperial_low).</summary>
        private static bool ParseClip(string path, out string accent, out string gender, out string voice, out string key)
        {
            accent = gender = voice = key = null;
            if (string.IsNullOrEmpty(path)) return false;
            string name = path.Substring(Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\')) + 1);
            int k = name.IndexOf("_" + KeyPrefix, StringComparison.Ordinal);
            if (k < 0) return false;
            key = name.Substring(k + 1);
            string[] p = name.Substring(0, k).Split('_');
            if (p.Length < 4) return false;
            voice = p[p.Length - 1];
            gender = p[p.Length - 3];
            accent = string.Join("_", p, 0, p.Length - 3);
            return gender == "male" || gender == "female";
        }

        private static string RoleOfVoice(string voice) => voice.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');

        /// <summary>The accent of the realm or party a speaker walks with (his clan's culture, else the party he is talking for), "" when there is none.</summary>
        internal static string SideAccent(CharacterObject character)
        {
            try
            {
                CultureObject side = character?.HeroObject?.Clan?.Culture ?? TaleWorlds.CampaignSystem.Party.MobileParty.ConversationParty?.Party?.Culture;
                return side == null ? "" : Campaign.Current.Models.VoiceOverModel.GetAccentClass(side, false) ?? "";
            }
            catch (Exception) { return ""; }
        }

        /// <summary>The role a speaker's voice is chosen within.</summary>
        public static string RoleOf(CharacterObject c)
        {
            switch (c.Occupation)
            {
                case Occupation.Tavernkeeper: return "keeper";
                case Occupation.Merchant: case Occupation.GoodsTrader: case Occupation.Weaponsmith: case Occupation.Armorer: case Occupation.HorseTrader:
                case Occupation.Blacksmith: case Occupation.ShopWorker: case Occupation.Artisan:
                    return "merchant";
                case Occupation.Guard: case Occupation.PrisonGuard: case Occupation.Soldier:
                    return "guard";
                default: return "towns";
            }
        }

        /// <summary>
        /// The clip for a sentence, or null to leave it to the model below ours. Called by <see cref="CweVoiceOverModel"/> with what
        /// native found (nativeVo: null when native has no voice for the line).
        /// </summary>
        public static string PathFor(CharacterObject character, VoiceObject nativeVo)
        {
            if (!Active || character == null || character.IsPlayerCharacter) return null;
            ConversationManager cm = Campaign.Current?.ConversationManager;
            if (cm == null) return null;
            VoiceObject vo = nativeVo;
            string key = null, text = null, found = null;
            if (vo != null)
            {
                // Native found a voice by the line's id: ours only if its clips are ours (a {=cwe_v_...} id).
                string mine = vo.VoicePaths.FirstOrDefault(p => p.Contains("_" + KeyPrefix));
                if (mine == null || !ParseClip(mine, out _, out _, out _, out key)) return null;
            }
            else
            {
                try { text = cm.CurrentSentenceText; } catch (Exception) { return null; }
                if (string.IsNullOrWhiteSpace(text)) return null;
                key = Key(text);
                if (!OurKeys.Contains(key))
                {
                    // Another text language (battle_settings voice_lines_other_languages): our own lines have no translation and
                    // render the same in every language, but a line that reuses native's words (a door guard's "Yes? What do you
                    // want?") is shown translated, so its rendered words miss. Its English source words find it, as native finds
                    // its own voiced lines by id whatever the text language.
                    string source = BattleSettings.VoiceLinesOtherLanguages ? SourceKey(cm) : null;
                    if (source == null || !OurKeys.Contains(source)) return null;
                    key = source;
                    found = $"found by its English words (text language {MBTextManager.ActiveTextLanguage})";
                }
                vo = LocalizedVoiceManager.GetLocalizedVoice(key);
                if (vo == null) return null;
            }
            Agent speaker = cm.SpeakerAgent as Agent;
            var d = new Decision { Text = text ?? cm.CurrentSentenceText, Key = key, Speaker = character.Name?.ToString(), CharacterId = character.StringId,
                                   AgentIndex = speaker?.Index ?? -1, Role = RoleOf(character), Ours = true, Seq = ++VoiceLines.Seq, Why = found };
            if (found != null) BySourceWords++;
            Last = d;
            Recent.Add(d);
            if (Recent.Count > 64) Recent.RemoveAt(0);
            Hero hero = character.HeroObject;
            if (hero != null && !hero.IsNotable)
            {
                d.Because("a hero who is not a notable: left to native");
                return null;
            }
            string accent = Campaign.Current.Models.VoiceOverModel.GetAccentClass(character.Culture, ConversationTagHelper.UsesHighRegister(character));
            if (string.IsNullOrEmpty(accent))
            {
                // A culture with no accent of its own (a minor faction's mercenary): native's model then takes any accent's clip
                // (its last regex is ".+_.+"); ours takes the town's accent, else any the pack has.
                var here = TaleWorlds.CampaignSystem.Settlements.Settlement.CurrentSettlement;
                string local = here?.Culture != null ? Campaign.Current.Models.VoiceOverModel.GetAccentClass(here.Culture, false) : null;
                if (BattleSettings.VoiceAccentFallback)
                {
                    // His side's accent first (the realm or party he walks with), then the town's, then one the pack has, the same for his culture each time.
                    accent = Compat.ModPartyRules.AccentFor("", SideAccent(character), local, CastVoices.Keys, character.Culture?.StringId);
                }
                else
                    accent = !string.IsNullOrEmpty(local) && Cast.Keys.Any(k => k.StartsWith(local + "|")) ? local
                           : Cast.Keys.Select(k => k.Substring(0, k.IndexOf('|'))).OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault() ?? "";
                d.Because($"no accent of its own ({character.Culture?.StringId ?? "no culture"}): {accent}'s");
            }
            string gender = character.IsFemale ? "female" : "male";
            float age = hero?.Age ?? speaker?.Age ?? character.Age;
            string voice = ChooseVoice(accent, gender, d.Role, age, hero, speaker, character);
            d.Voice = voice;
            if (voice == null)
            {
                d.Because($"no {accent} {gender} voice in the pack");
                Silent++;
                return "";
            }
            // The speaker's own accent and gender first: voice names repeat across accents (towns1 is a Vlandian and, with a second
            // culture's pack, a Sturgian), and a clip's file name starts with its accent and gender (R-94, the multi-culture pack).
            string accentGender = accent + "_" + gender + "_";
            string path = vo.VoicePaths.FirstOrDefault(p => p.EndsWith("_" + voice + "_" + key, StringComparison.Ordinal) &&
                                                            p.Substring(Math.Max(p.LastIndexOf('/'), p.LastIndexOf('\\')) + 1).StartsWith(accentGender, StringComparison.Ordinal));
            if (path == null)
            {
                d.Because($"voice {voice} has no take of this line: silent rather than another voice");
                Silent++;
                Log.Info("voice lines: " + d);
                return "";
            }
            d.Path = path.Replace("$PLATFORM", "PC") + ".ogg";
            Played++;
            Debug.Print("[VOICEOVER]Sound path found: " + BasePath.Name + path + " (cwe voice " + voice + ")");
            Log.Info("voice lines: " + d);
            return d.Path;
        }

        /// <summary>One voice per person: the role's voices of the speaker's accent and gender (an elder's for 50 and older,
        /// when there is one), picked by a stable seed and remembered for the person.</summary>
        private static string ChooseVoice(string accent, string gender, string role, float age, Hero hero, Agent speaker, CharacterObject character,
                                          ICollection<string> avoid = null)
        {
            string person = hero != null ? "h:" + hero.StringId : speaker != null ? $"a:{speaker.Index}:{character.StringId}" : "c:" + character.StringId;
            if (VoiceByPerson.TryGetValue(person, out string known)) return known;
            if (BattleSettings.VoiceCasting)
            {
                // Cast from the speaker: accent, sex, age band and class must all fit; nothing fits -> no voice (the line stays on screen).
                VoiceCasting.Voice cast = null;
                if (CastVoices.TryGetValue(accent, out List<VoiceCasting.Voice> voices))
                {
                    bool inTown = TaleWorlds.CampaignSystem.Settlements.Settlement.CurrentSettlement?.IsTown == true;
                    var s = new VoiceCasting.Speaker
                    {
                        Accent = accent, Female = gender == "female", Age = age,
                        Class = VoiceCasting.ClassOf(character.Occupation.ToString(), age, inTown),
                    };
                    cast = VoiceCasting.Cast(voices, s, Fnv(person), BattleSettings.VoiceNeighbours ? avoid : null, CastScratch);
                    if (cast == null && Uncast++ < 40) Log.Info($"voice lines: no {accent} voice fits {character.Name} ({gender}, {age:F0}, {s.Class}): on screen only");
                }
                VoiceByPerson[person] = cast?.Name;
                return cast?.Name;
            }
            List<string> pool = null;
            if (role == "towns" && age >= 50f) Cast.TryGetValue(accent + "|" + gender + "|townsold", out pool);
            if (pool == null || pool.Count == 0) Cast.TryGetValue(accent + "|" + gender + "|" + role, out pool);
            if (pool == null || pool.Count == 0) Cast.TryGetValue(accent + "|" + gender + "|towns", out pool);
            if (pool == null || pool.Count == 0) Cast.TryGetValue(accent + "|" + gender + "|townsold", out pool);
            if (pool == null || pool.Count == 0) return null;
            string voice = VoicePick.Pick(pool, Fnv(person), BattleSettings.VoiceNeighbours ? avoid : null);
            VoiceByPerson[person] = voice;
            return voice;
        }

        private static uint Fnv(string s)
        {
            uint h = 2166136261;
            foreach (char c in s) { h ^= c; h *= 16777619; }
            return h;
        }

        private static readonly FieldInfo SoundEventField = typeof(CampaignMissionComponent).GetField("_soundEvent", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo AgentSoundsField = typeof(CampaignMissionComponent).GetField("_agentSoundEvents", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>The voice_removed_guard: a conversation partner leaves the world while its clip plays. Stops the clip, lets its lip
        /// sync go and forgets it in native's player, while the agent is still whole (OpenWorldConversations.OnAgentRemoved, main
        /// thread). Without it native reaches for that agent's visuals in a later tick.</summary>
        public static void ReleaseSpeaker(Mission mission, Agent gone)
        {
            if (!BattleSettings.VoiceRemovedGuard || gone == null) return;
            try
            {
                var c = mission?.GetMissionBehavior<CampaignMissionComponent>();
                if (c == null || !(AgentSoundsField?.GetValue(c) is Dictionary<Agent, int> sounds) || !sounds.TryGetValue(gone, out int id)) return;
                if (SoundEventField?.GetValue(c) is SoundEvent se && se.GetSoundId() == id)
                {
                    se.Stop();
                    SoundEventField.SetValue(c, null);
                }
                try { gone.AgentVisuals?.StartRhubarbRecord("", -1); } catch (Exception e) { Log.Info($"voice lines: letting the lip sync go threw {e.GetType().Name}"); }
                sounds.Remove(gone);
                Released++;
                Log.Info($"voice lines: {gone.Name} left mid-clip -- the clip stopped and its lip sync let go before native reaches for the agent");
            }
            catch (Exception e)
            {
                Log.Info($"voice lines: releasing a removed speaker's clip threw {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
