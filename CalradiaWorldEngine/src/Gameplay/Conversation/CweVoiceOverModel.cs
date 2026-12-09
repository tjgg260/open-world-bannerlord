using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Conversation
{
    /// <summary>
    /// Our voiced lines' model (battle_settings voice_lines; added at game start only when it is on). It wraps the model before
    /// it (NavalDLC's, which maps the nord and southern_pirates accents, over SandBox's default) the way NavalDLC wraps
    /// SandBox's: a sentence native has a voice for, or one of nobody's, goes to that model unchanged; ours are chosen by
    /// <see cref="VoiceLines.PathFor"/> (one person, one voice). ConversationManager.ProcessSentence calls this for every
    /// sentence, so nothing of ours may throw into it: on an exception the line goes to the model below, as if ours were off.
    /// </summary>
    public sealed class CweVoiceOverModel : VoiceOverModel
    {
        private static int _thrown;

        public override string GetSoundPathForCharacter(CharacterObject character, VoiceObject voiceObject)
        {
            string ours = null;
            try
            {
                ours = VoiceLines.PathFor(character, voiceObject);
            }
            catch (Exception e)
            {
                if (_thrown++ < 5) Log.Info($"voice lines: choosing a clip threw {e.GetType().Name}: {e.Message} -- the line goes to native's model");
            }
            return ours ?? BaseModel.GetSoundPathForCharacter(character, voiceObject);
        }

        // (voice_accent_fallback: native reads culture.StringId; a troop a mod made with no culture would throw there. "" is its answer for a culture it does not know.)
        public override string GetAccentClass(CultureObject culture, bool isHighClass) =>
            culture == null && BattleSettings.VoiceAccentFallback ? "" : BaseModel.GetAccentClass(culture, isHighClass);
    }
}
