using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation.Tags;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Conversation
{
    /// <summary>
    /// The captain's voice after a fight (tools/design/CAPTAIN_REPORT_VOICE.md; switch captain_voice, 0 until proven; R-146's
    /// battle_summary_in_world calls it). His report is several whole sentences (CaptainReportRules), each its own clip in one
    /// voice, said back to back while the talk shows the whole report: the count sentences are recorded once each, so any fight's
    /// numbers are said in his own voice and pace. The voice: "&lt;accent&gt;/captain" (a man) or "/captainf" (a woman), the
    /// accent of the captain's culture (tools/voice/casts/captain_*.json). A report with any sentence his voice has no take of is
    /// not said at all (never half a report, never another voice). Lip sync as ambient talk does it since D162: the lips go when the
    /// words end, while the clip's silent tail still plays, and always before its sound is stopped.
    /// </summary>
    public sealed class CaptainVoice : MissionLogic
    {
        private const string VoiceEvent = "event:/Extra/voiceover";
        /// <summary>The breath between two sentences of the report.</summary>
        public const float Gap = 0.25f;

        public static CaptainVoice Instance => Mission.Current?.GetMissionBehavior<CaptainVoice>();

        private Agent _speaker;
        private readonly List<string> _clips = new List<string>();
        private int _next;
        private SoundEvent _sound;
        private string _clip;
        private float _startedAt, _nextAt;
        private bool _lipsLet = true;

        /// <summary>For tests and the log: sentences said, reports refused (and why, last), sentences whose sound did not start.</summary>
        public int Said, Refused, NotStarted;
        public string LastWhy = "";
        public bool Speaking => _speaker != null;

        /// <summary>The captain's voice ("accent/captain" or "accent/captainf"), or null when the pack has none for his culture.</summary>
        public static string VoiceOf(Agent captain)
        {
            if (!VoiceLines.Active || !(captain?.Character is CharacterObject c)) return null;
            string accent = Campaign.Current?.Models?.VoiceOverModel?.GetAccentClass(c.Culture, ConversationTagHelper.UsesHighRegister(c));
            if (accent == "imperial_high") accent = "imperial_low";   // one captain for the empire: a soldier, not a senator
            if (string.IsNullOrEmpty(accent)) accent = "vlandian";
            return accent + "/" + (captain.IsFemale ? "captainf" : "captain");
        }

        /// <summary>
        /// Says the lines (CaptainReportRules' sentences) on the captain, one after another; what he was saying before stops. False,
        /// and nothing said, when captain_voice is off or his voice has no take of any one of them (LastWhy says which).
        /// </summary>
        public bool Say(Agent captain, IList<string> lines)
        {
            Hush();
            if (!BattleSettings.CaptainVoice) { LastWhy = "captain_voice off"; Refused++; return false; }
            string voice = VoiceOf(captain);
            if (voice == null || lines == null || lines.Count == 0) { LastWhy = "no voice for the captain (" + (captain?.Name ?? "none") + ")"; Refused++; return false; }
            foreach (string line in lines)
            {
                string clip = VoiceLines.ClipPath(voice, VoiceLines.Key(line));
                if (clip == null) { _clips.Clear(); LastWhy = $"{voice} has no take of \"{line}\""; Refused++; return false; }
                _clips.Add(clip);
            }
            _speaker = captain;
            _next = 0;
            _nextAt = Mission.CurrentTime;
            LastWhy = $"{voice}: {lines.Count} sentences";
            return true;
        }

        /// <summary>Stops him at once (the talk ended, the player walked off, another report): the lips first, then the sound.</summary>
        public void Hush()
        {
            LetLips();
            if (_sound != null)
            {
                try { if (_sound.IsValid) _sound.Stop(); } catch (Exception) { }
                _sound = null;
            }
            _speaker = null;
            _clips.Clear();
        }

        private void LetLips()
        {
            if (_lipsLet || _speaker == null) { _lipsLet = true; return; }
            _lipsLet = true;
            try { _speaker.AgentVisuals?.StartRhubarbRecord("", -1); } catch (Exception) { }
        }

        public override void OnMissionTick(float dt)
        {
            if (_speaker == null) return;
            if (!_speaker.IsActive()) { Hush(); return; }
            float now = Mission.CurrentTime;
            if (_sound != null)
            {
                float talk = VoiceLines.TalkSeconds(_clip);
                bool playing = _sound.IsPlaying();
                // the words over: by the clip's talk length (its sound still alive in its silent tail), else when its sound stops
                bool over = talk > 0f ? now - _startedAt >= talk || (!playing && now - _startedAt > 0.15f) : !playing && now - _startedAt > 0.15f;
                if (!over) return;
                LetLips();
                try { if (_sound.IsValid) _sound.Stop(); } catch (Exception) { }
                _sound = null;
                _nextAt = now + Gap;
                if (_next >= _clips.Count) { _speaker = null; _clips.Clear(); }
                return;
            }
            if (now < _nextAt || _next >= _clips.Count) return;
            Play(_clips[_next++], now);
        }

        private void Play(string clip, float now)
        {
            SoundEvent se = SoundEvent.CreateEventFromExternalFile(VoiceEvent, clip, Mission.Scene, false, false);
            if (se == null || !se.IsValid) { NotStarted++; Hush(); return; }
            se.SetPosition(_speaker.GetEyeGlobalPosition());
            bool started = se.Play();
            int id = se.GetSoundId();
            _sound = se;
            _clip = clip;
            _startedAt = now;
            Said++;
            if (!started || id < 0 || !se.IsValid) { NotStarted++; _lipsLet = true; return; }   // D162: no lips on a sound that is not playing
            try { _speaker.AgentVisuals?.StartRhubarbRecord(clip.Substring(0, clip.Length - 4) + ".xml", id); _lipsLet = false; }
            catch (Exception) { _lipsLet = true; }
        }

        protected override void OnEndMission() => Hush();
        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow) { if (affected == _speaker) Hush(); }
    }
}
