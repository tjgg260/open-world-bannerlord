using System.Collections.Generic;
using System.IO;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation.Tags;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Conversation
{
    // Ambient talk's door into the voice pack (R-94, tools/design/AMBIENT_TALK.md; Alive/AmbientTalk): the same voice per person as
    // in a conversation (ChooseVoice), and each clip's path, so a line heard in passing and a line said in a talk sound the same.
    internal static partial class VoiceLines
    {
        private static string _languagesRoot;
        private static readonly HashSet<string> AvoidScratch = new HashSet<string>();
        /// <summary>voice|key -> the clip's path without ".ogg", as the engine opens it (relative to the bin folder, $PLATFORM as PC).</summary>
        private static readonly Dictionary<string, string> ClipPaths = new Dictionary<string, string>();

        /// <summary>Clips listed in the pack's table but missing on disk (the clip or its Rhubarb lip sync): never played.</summary>
        public static int ClipsMissing { get; private set; }

        /// <summary>At the pack's reading (game start, not in play): the clip's path, only when the clip and its lip sync are both on
        /// disk. So ambient talk never asks the disk on the main thread in play, and never plays a clip without its lips.</summary>
        private static void NoteClip(string accent, string voice, string key, string path, string talk = null)
        {
            if (_languagesRoot == null || string.IsNullOrEmpty(path)) return;
            string p = _languagesRoot + "/" + path.Replace("$PLATFORM", "PC");
            if (!File.Exists(p + ".ogg") || !File.Exists(p + ".xml")) { ClipsMissing++; return; }
            // keyed by accent too: voice names repeat across cultures' casts (AmbientVoice returns "accent/voice")
            ClipPaths[accent + "/" + voice + "|" + key] = p;
            if (talk != null && float.TryParse(talk, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s) && s > 0f)
                TalkByClip[p + ".ogg"] = s;
        }

        /// <summary>D162: clip (".ogg" path) -> the seconds its words take. A clip made since D162 runs on in silence after its words
        /// (voice_pack.py TAIL), so its sound is still alive when the line ends and its lip sync is let go.</summary>
        private static readonly Dictionary<string, float> TalkByClip = new Dictionary<string, float>();

        /// <summary>The seconds a clip's words take (its "talk" in the pack's table), or 0 for a clip without (made before D162: it ends
        /// when its words end).</summary>
        public static int TalkCount => TalkByClip.Count;

        public static float TalkSeconds(string clipPath) => clipPath != null && TalkByClip.TryGetValue(clipPath, out float s) ? s : 0f;

        /// <summary>Whether the voice ("accent/voice", as AmbientVoice gives it) has a take of the line (the line table's key), on disk
        /// with its lip sync.</summary>
        public static bool HasClip(string voice, string key) => voice != null && key != null && ClipPaths.ContainsKey(voice + "|" + key);

        /// <summary>The clip (".ogg") of a voice's take of a line, or null. Its lip sync is the same path with ".xml".</summary>
        public static string ClipPath(string voice, string key) =>
            voice != null && ClipPaths.TryGetValue(voice + "|" + key, out string p) ? p + ".ogg" : null;

        /// <summary>
        /// The voice a person speaks with, as PathFor would choose it in a talk, or null: our pack not read, a hero who is not a
        /// notable (native's actors speak for lords and wanderers), the player, or no voice of their accent and gender. Called
        /// once per person when ambient talk first sees them (the choice is remembered), never per frame.
        /// </summary>
        public static string AmbientVoice(CharacterObject character, Agent agent, ICollection<string> nearbyVoices = null)
        {
            if (!Active || character == null || character.IsPlayerCharacter) return null;
            Hero hero = character.HeroObject;
            if (hero != null && !hero.IsNotable) return null;
            string accent = Campaign.Current.Models.VoiceOverModel.GetAccentClass(character.Culture, ConversationTagHelper.UsesHighRegister(character));
            if (string.IsNullOrEmpty(accent))
            {
                var here = TaleWorlds.CampaignSystem.Settlements.Settlement.CurrentSettlement;
                accent = here?.Culture != null ? Campaign.Current.Models.VoiceOverModel.GetAccentClass(here.Culture, false) : null;
                if (BattleSettings.VoiceAccentFallback)
                    accent = Compat.ModPartyRules.AccentFor("", SideAccent(character), accent, CastVoices.Keys, character.Culture?.StringId);   // (a mod's culture on the road: no town to borrow)
                if (string.IsNullOrEmpty(accent)) return null;
            }
            float age = hero?.Age ?? agent?.Age ?? character.Age;
            // nearbyVoices ("accent/voice", as ambient talk keeps them): the voices of people already standing near, so a neighbour gets another (voice_neighbours).
            HashSet<string> avoid = null;
            if (nearbyVoices != null && nearbyVoices.Count > 0)
            {
                avoid = AvoidScratch;
                avoid.Clear();
                string prefix = accent + "/";
                foreach (string v in nearbyVoices) if (v != null && v.StartsWith(prefix, System.StringComparison.Ordinal)) avoid.Add(v.Substring(prefix.Length));
            }
            string voice = ChooseVoice(accent, character.IsFemale ? "female" : "male", RoleOf(character), age, hero, agent, character, avoid);
            return voice == null ? null : accent + "/" + voice;
        }
    }
}
