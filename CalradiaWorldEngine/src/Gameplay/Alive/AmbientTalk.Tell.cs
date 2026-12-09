using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    // "What news?" said aloud (news_ask, Knowledge/NewsTell, tools/design/NEWS_ASK.md): the answer's line is a frame of the culture
    // table ("A carter brought it in. Raiders burned {village}, {when}."), so no one clip holds it and native's conversation voice finds
    // nothing; it is played here, part by part in the speaker's own voice with their lip sync, as ambient talk plays its frames. Unlike
    // ambient talk it plays in a conversation (it is the conversation) and stops when the talk moves on or ends.
    public partial class AmbientTalk
    {
        private sealed class Tell
        {
            public Agent Speaker;
            public string Voice;
            public List<KeyValuePair<string, string>> Segs;
            public int Seg;
            public SoundEvent Sound;
            public float StartedAt;
            public HeardLine Line;
            public string Clip;   // D162: the playing part's clip
        }

        private Tell _tell;

        /// <summary>The line tables, read on first need (ambient talk off at the mission's start reads them here, once).</summary>
        internal static TalkTable TableOf(string culture)
        {
            LoadTables();
            return culture != null && Tables.TryGetValue(culture, out TalkTable t) ? t : null;
        }

        internal static TalkNames NamesTable { get { LoadTables(); return Names; } }

        /// <summary>Says a told line in the conversation partner's voice: a frame (with its fact) or a plain line (fact null). False when
        /// it cannot (no voice, a part with no clip): the line then stays on screen, unsaid.</summary>
        public bool SayInTalk(Agent speaker, string voice, TalkLine line, TalkFact fact, string text)
        {
            StopTell("a new answer");
            if (speaker == null || !speaker.IsActive() || voice == null || line == null) return false;
            List<KeyValuePair<string, string>> segs = TalkFrames.Segments(line, fact, Names);
            foreach (KeyValuePair<string, string> s in segs) if (VoiceLines.ClipPath(voice, s.Key) == null) return false;
            var h = new HeardLine
            {
                Seq = ++Seq, At = Mission.CurrentTime, AgentIndex = speaker.Index, Kind = "tell", Set = line.Set, Text = text, Voice = voice,
                Speaker = speaker.Name?.ToString(), Dist = Mission.MainAgent != null ? speaker.Position.Distance(Mission.MainAgent.Position) : 0f,
                Parts = segs.Count, Fact = fact?.ToString(), OnDisk = true, LipSync = true,
            };
            Heard.Add(h);
            if (Heard.Count > 400) Heard.RemoveAt(0);
            _tell = new Tell { Speaker = speaker, Voice = voice, Segs = segs, Line = h };
            if (!PlayTellPart(_tell)) { StopTell("a part would not play"); return false; }
            Told++;
            Log.Info("ambient talk: told in a conversation: " + h);
            return true;
        }

        public int Told;
        public bool Telling => _tell != null;

        /// <summary>Every frame (from Tick): the next part when one ends; stops when the conversation ends or moves to another speaker.</summary>
        private void TickTell()
        {
            Tell t = _tell;
            if (t == null) return;
            if (Mission.Mode != MissionMode.Conversation || !t.Speaker.IsActive()) { StopTell("the conversation ended"); return; }
            float now = Mission.CurrentTime;
            if (t.Sound != null && !ClipOver(t.Sound, t.Clip, now - t.StartedAt, 0.15f) && now - t.StartedAt < 25f) return;
            if (t.Seg + 1 >= t.Segs.Count) { StopTell(null); return; }
            StopTellSound(t);
            t.Seg++;
            if (!PlayTellPart(t)) StopTell("a part would not play");
        }

        private bool PlayTellPart(Tell t)
        {
            string path = VoiceLines.ClipPath(t.Voice, t.Segs[t.Seg].Key);
            if (t.Seg == 0) t.Line.Path = path;
            t.Clip = path;
            if (path == null) { t.Line.OnDisk = false; return false; }
            SoundEvent se = SoundEvent.CreateEventFromExternalFile(VoiceEvent, path, Mission.Scene, true, false);
            if (se == null || !se.IsValid) return false;
            // close by: the partner of a talk is a pace or two away, so the near distance holds it at full volume
            float near = BattleSettings.AmbientTalkNear, far = Math.Max(BattleSettings.AmbientTalkFar, near + 1f);
            se.SetEventMinMaxDistance(new Vec3(near, far, 0f));
            se.SetPosition(t.Speaker.GetEyeGlobalPosition());
            bool started = se.Play();
            t.Line.Started = t.Seg == 0 ? started : t.Line.Started && started;
            string xml = path.Substring(0, path.Length - 4) + ".xml";
            if (BattleSettings.AmbientNoLips) t.Line.LipSync = false;   // D162 fallback: no lip sync on ambient sounds at all
            else if (BattleSettings.LipSyncGuard && (!started || se.GetSoundId() < 0 || !se.IsValid))
            {
                t.Line.LipSync = false;   // D162: never lips on a sound that is not playing
                Note($"lip sync skipped for a told part: the sound did not start ({path})");
            }
            else
            {
                try { t.Speaker.AgentVisuals?.StartRhubarbRecord(xml, se.GetSoundId()); }
                catch (Exception) { t.Line.LipSync = false; }
            }
            t.Sound = se;
            t.StartedAt = Mission.CurrentTime;
            return started;
        }

        private static void StopTellSound(Tell t)
        {
            if (t.Sound == null) return;
            try { if (t.Sound.IsValid) t.Sound.Stop(); } catch (Exception) { }
            t.Sound = null;
        }

        /// <summary>Lets the told line go: its sound, and the speaker's lips (ours, so ours to close even in a native talk).</summary>
        private void StopTell(string why)
        {
            Tell t = _tell;
            if (t == null) return;
            _tell = null;
            // D162: the lips first, while the sound they read is still alive; then the sound.
            try { if (t.Speaker.IsActive()) t.Speaker.AgentVisuals?.StartRhubarbRecord("", -1); } catch (Exception) { }
            StopTellSound(t);
            if (why != null) Note($"the told line stopped: {why}");
        }
    }
}
