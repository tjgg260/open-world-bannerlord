using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        private static bool _voiceFlowAdded, _voiceArmed;

        /// <summary>
        /// play:voicetest (tools/design/VOICE_LIPSYNC.md; not in "all"): native's voice code in our own conversation, with native's clips.
        /// A townsman and a townswoman of the nearest town each say one of our lines twice: as a text with an id, then through a
        /// "{=!}{VAR}" shell holding that text (what most of our lines would be). Checks the sound path native finds, that the
        /// clip and its lip-sync file are on disk, that CampaignMissionComponent's sound is playing. Then a partner removed in
        /// mid-clip (the world can do that; native's missions hardly ever). Screenshots voicetest_* in the world's screens folder, during a
        /// clip and after it: the lips are the one thing only an eye can check.
        /// </summary>
        private IEnumerable<float> VoiceTest()
        {
            BattleSettings.Override("voice_test_mapping", "1");
            Check(VoiceProbe.Register(), "the test mapping read into native's voice table (ModuleData/VoiceTest)");
            GoHome();
            yield return 3f;
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            AddVoiceFlow();
            _voiceArmed = true;
            MBTextManager.SetTextVariable("CWE_VOICE_SHELL", VoiceProbe.LineText);
            try
            {
                foreach (CharacterObject who in new[] { town.Culture.Townsman, town.Culture.Townswoman })
                {
                    foreach (float w in VoiceTalk(who)) yield return w;
                }
                foreach (float w in VoicePartnerGone(town.Culture.Townsman)) yield return w;
            }
            finally
            {
                _voiceArmed = false;
            }
            GoHome();
            yield return 2f;
        }

        /// <summary>Above everything said at "start", only while the test is on. Same id, same words as the arm-wrestler's line, then the shell.</summary>
        private static void AddVoiceFlow()
        {
            if (_voiceFlowAdded) return;
            _voiceFlowAdded = true;
            Campaign.Current.ConversationManager.AddDialogFlow(DialogFlow.CreateDialogFlow("start", 10000)
                .NpcLine(new TextObject(VoiceProbe.LineText)).Condition(() => _voiceArmed)
                .NpcLine(new TextObject("{=!}{CWE_VOICE_SHELL}"))
                .CloseDialog());
        }

        private Agent VoicePartner(CharacterObject who)
        {
            Agent me = _world.MainAgent;
            Vec2 fwd = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            Vec3 at = me.Position + new Vec3(fwd.x * 2.2f, fwd.y * 2.2f, 0f);
            Vec2 dir = -fwd;
            var data = new AgentBuildData(who).TroopOrigin(new SimpleAgentOrigin(who, -1, null, default))
                .InitialPosition(in at).InitialDirection(in dir).NoHorses(true).CivilianEquipment(true).Controller(AgentControllerType.AI);
            return _world.SpawnAgent(data);
        }

        private IEnumerable<float> VoiceTalk(CharacterObject who)
        {
            if (who == null) { Fail("no townsperson of this culture"); yield break; }
            ConversationManager cm = Campaign.Current.ConversationManager;
            string tag = who.IsFemale ? "female" : "male";
            Agent partner = VoicePartner(who);
            yield return 1f;
            OpenWorldConversations talks = OpenWorldConversations.Instance;
            Check(talks != null && talks.StartTalk(partner), $"{who.Name} ({who.StringId}, culture {who.Culture?.StringId}, persona {who.GetPersona()?.StringId}) spoken to");

            // The line with an id.
            string path = VoiceProbe.SoundPathFor(new TextObject(VoiceProbe.LineText), who, out string id);
            Record($"  id line: voice id {id}, path \"{path}\" ({VoiceProbe.OnDisk(path)})");
            Check(path.Length > 0, $"native finds a sound path for {who.Name}'s line");
            yield return 0.3f;
            Check(cm.IsConversationInProgress && cm.SpeakerAgent == partner, $"{who.Name} is speaking (mission mode {_world.Mode}, partner visuals {(partner.AgentVisuals != null ? "up" : "NONE")})");
            SoundEvent sound = VoiceProbe.CurrentSound(_world);
            Check(sound != null && sound.IsPlaying(), $"the clip plays through CampaignMissionComponent (sound id {sound?.GetSoundId() ?? -1})");
            yield return 0.4f;
            SaveLoadShot($"voicetest_{tag}_during1");
            yield return 0.5f;
            SaveLoadShot($"voicetest_{tag}_during2");
            for (int i = 0; i < 40 && VoiceProbe.CurrentSound(_world) != null; i++) yield return 0.25f;   // native clears it when it stops
            Check(VoiceProbe.CurrentSound(_world) == null, "the clip ended and was let go");
            SaveLoadShot($"voicetest_{tag}_after");

            // The same text reached through a shell's variable.
            cm.ContinueConversation();
            string shell = VoiceProbe.SoundPathFor(new TextObject("{=!}{CWE_VOICE_SHELL}"), who, out string shellId);
            Record($"  shell line: voice id {shellId}, path \"{shell}\"");
            Check(shell.Length > 0 && shellId == VoiceProbe.LineId, "a {=!}{VAR} shell finds the voice of the text in its variable");
            yield return 0.3f;
            sound = VoiceProbe.CurrentSound(_world);
            Check(sound != null && sound.IsPlaying(), $"the shell's clip plays (sound id {sound?.GetSoundId() ?? -1})");
            yield return 1f;
            if (cm.IsConversationInProgress) cm.EndConversation();
            for (int i = 0; i < 10 && cm.IsConversationInProgress; i++) yield return 0.25f;
            Check(!cm.IsConversationInProgress && VoiceProbe.CurrentSound(_world) == null, "the talk over, no sound left");
            if (partner.IsActive()) partner.FadeOut(true, true);
            yield return 1f;
        }

        /// <summary>Native lets a line's sound go by reaching for the speaker's visuals, in the tick after the clip and at the talk's end. In the
        /// open world a partner can be removed in mid-talk: OpenWorldConversations ends the talk then, and here is what the sound does.</summary>
        private IEnumerable<float> VoicePartnerGone(CharacterObject who)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            Agent partner = VoicePartner(who);
            yield return 1f;
            Check(OpenWorldConversations.Instance?.StartTalk(partner) == true, "spoken to, to be removed in mid-clip");
            yield return 0.5f;
            Check(VoiceProbe.CurrentSound(_world)?.IsPlaying() == true, "the clip plays");
            Record("  removing the speaker in mid-clip");
            partner.FadeOut(true, true);
            for (int i = 0; i < 12; i++) yield return 0.25f;
            Check(!cm.IsConversationInProgress, "the talk ended with its partner gone");
            Check(VoiceProbe.CurrentSound(_world) == null, "and no sound is left");
            if (cm.IsConversationInProgress) cm.EndConversation();
            yield return 1f;
        }
    }
}
