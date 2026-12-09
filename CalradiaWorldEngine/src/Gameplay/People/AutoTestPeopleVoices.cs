using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Interiors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;

namespace CalradiaWorldEngine.Gameplay.People
{
    public partial class AutoTestPeople
    {
        private readonly Dictionary<int, HashSet<string>> _voicesByAgent = new Dictionary<int, HashSet<string>>();
        private int _voicedLines, _silentLines, _shots;

        /// <summary>
        /// "people:voices" (not in "all"; run with set:voice_lines=1 set:voice_removed_guard=1 on the mode line, since the model is
        /// added at game start): our synthetic voices in the town's real people (tools/design/VOICE_LIPSYNC.md, tools/voice/sargot_*).
        /// In the street a townsman, a townswoman, a merchant and a guard, in the tavern its keeper and a patron, are each spoken
        /// to as a player would: "I have some questions..." (the opening line), "Tell me about this land." (a long line: the
        /// lip-sync shots), the weather, "That's all.". Every line our model voices is checked: the clip it picked, ogg and xml on
        /// disk, native's player playing it, one voice per person. Then a speaker leaves the world in mid-clip. Shots
        /// voices_&lt;who&gt;_{during1,during2,after}.png in the world's screens folder: the mouth moving is for the eye.
        /// "textlang:Deutsch" holds the talks in another text language (with set:voice_lines_other_languages=1, the door guard's
        /// native-worded lines are checked to be found by their English words).
        /// </summary>
        private IEnumerable<float> VoicesStep()
        {
            Check(BattleSettings.VoiceLines, "voice_lines on (set:voice_lines=1 on the mode line: the model is added at game start)");
            VoiceOverModelName(out string modelName);
            Check(Campaign.Current.Models.VoiceOverModel is CweVoiceOverModel, $"our voice model is the campaign's ({modelName})");
            Check(VoiceLines.Registered, $"the pack is in native's voice table: {VoiceLines.KeyCount} lines, {VoiceLines.ClipCount} clips; cast {VoiceLines.CastSummary}");
            if (!VoiceLines.Registered) yield break;
            // "textlang:<id>" (Deutsch, Français, ...): the talks in another text language, as a player who chose it hears them. Only
            // MBTextManager's active language changes (as the options screen does before it saves); BannerlordConfig is not touched,
            // so nothing is saved, and the language is put back at the end.
            string lang = AutoTest.Arguments.FirstOrDefault(x => x.StartsWith("textlang:"))?.Substring("textlang:".Length);
            string before = TaleWorlds.Localization.MBTextManager.ActiveTextLanguage;
            int bySource = VoiceLines.BySourceWords;
            if (lang != null)
            {
                bool changed = TaleWorlds.Localization.MBTextManager.ChangeLanguage(lang);
                Check(changed && TaleWorlds.Localization.MBTextManager.ActiveTextLanguage == lang,
                      $"text language {before} -> {TaleWorlds.Localization.MBTextManager.ActiveTextLanguage} for the talks; voice_lines_other_languages={(BattleSettings.VoiceLinesOtherLanguages ? 1 : 0)}");
                if (!changed) yield break;
            }
            try
            {
                foreach (float w in VoicesTalks()) yield return w;
            }
            finally
            {
                if (lang != null) TaleWorlds.Localization.MBTextManager.ChangeLanguage(before);
            }
            if (lang != null)
            {
                int found = VoiceLines.BySourceWords - bySource;
                Record($"  in {lang}: {found} line(s) that reuse native's words found by their English words; our own lines voiced {_voicedLines}, silent {_silentLines}");
                if (BattleSettings.VoiceLinesOtherLanguages && _guardTalked)
                    Check(found >= 1, $"in {lang}, the door guard's native-worded lines are voiced by their English words ({found})");
                Record($"  text language back to {TaleWorlds.Localization.MBTextManager.ActiveTextLanguage}");
            }
        }

        private bool _guardTalked;

        private IEnumerable<float> VoicesTalks()
        {
            // A party may have caught the test's hero before the run made it ignored (19:00 run: looters at the gate, a field battle
            // over a second after the visit gave up): the battle is waited out first.
            int fought = 0;
            for (; fought < 150 && TaleWorlds.CampaignSystem.Party.MobileParty.MainParty?.MapEvent != null; fought++) yield return 1f;
            if (fought > 0) Record($"  (a battle the player was in, waited out: {fought} s{(TaleWorlds.CampaignSystem.Party.MobileParty.MainParty?.MapEvent != null ? ", STILL ON" : "")})");
            foreach (float w in Quiet()) yield return w;
            foreach (float w in IntoTown()) yield return w;
            if (_failed) yield break;
            SettlementPeople people = SettlementPeople.Instance;
            for (int i = 0; i < 90 && people.People.Count(p => p.Location == "center" && p.Agent != null) < 6; i++) yield return 1f;
            yield return 3f;
            var used = new HashSet<Agent>();
            var centre = people.People.Where(p => p.Location == "center" && p.Agent != null && p.Agent.IsActive()).ToList();
            Record($"  centre: {centre.Count} agents -- {Census(centre)}");

            Agent Pick(Func<CharacterObject, bool> who, Func<Agent, bool> also = null) =>
                centre.Where(p => !used.Contains(p.Agent) && Grown(p.Agent) && who(p.Character.Character) && (also == null || also(p.Agent))).Select(p => p.Agent)
                      .OrderBy(a => (a.Position - _world.MainAgent.Position).LengthSquared).FirstOrDefault();
            // Townsfolk who answer "I have some questions...": not beggars, dancers, notaries or a gang leader's bodyguard (19:15 run:
            // "You best talk to the boss.", a beggar's own talk).
            bool Plain(CharacterObject c) => !c.IsHero && c.Occupation == Occupation.Townsfolk &&
                                             ((c.StringId ?? "").StartsWith("townsman") || (c.StringId ?? "").StartsWith("townswoman"));

            var street = new List<(string tag, Agent agent)>();
            void Add(string tag, Agent ag) { street.Add((tag, ag)); if (ag != null) used.Add(ag); }
            Add("townsman", Pick(c => Plain(c) && !c.IsFemale, ag => ag.Age < 50f) ?? Pick(c => Plain(c) && !c.IsFemale));
            Add("townswoman", Pick(c => Plain(c) && c.IsFemale && (c.StringId ?? "").StartsWith("townswoman")) ?? Pick(c => Plain(c) && c.IsFemale));
            Add("elder", Pick(c => Plain(c), ag => ag.Age >= 50f));
            // A merchant notable first: a smith or a stall keeper only has native's trade options (11-13 run: a weaponsmith's first
            // option opened his wares, which paused the mission and every sound after).
            Add("merchant", Pick(c => c.IsHero && c.HeroObject.IsNotable && VoiceLines.RoleOf(c) == "merchant")
                            ?? Pick(c => VoiceLines.RoleOf(c) == "merchant" && (!c.IsHero || c.HeroObject.IsNotable)));
            // A guard: at a barred door (DoorGuardTalk's opening line), else one of the street's.
            Agent guard = _world.Agents.Where(a => a.IsActive() && a.IsHuman && !a.IsMainAgent && DoorGuards.Instance?.LocationOf(a) != null)
                .OrderBy(a => (a.Position - _world.MainAgent.Position).LengthSquared).FirstOrDefault()
                ?? Pick(c => !c.IsHero && VoiceLines.RoleOf(c) == "guard");
            Add("guard", guard);
            foreach (var (tag, agent) in street)
            {
                if (agent == null) { Record($"  no {tag} in {_town.Name}'s street now"); continue; }
                if (tag == "guard" && DoorGuards.Instance?.LocationOf(agent) != null) _guardTalked = true;
                foreach (float w in VoiceTalk(agent, tag)) yield return w;
                foreach (float w in Quiet()) yield return w;
            }
            Check(street[0].agent != null, "a townsman was found to speak to");

            // The tavern: its keeper, then a patron.
            for (int i = 0; i < 180 && !Interiors.Interiors.IsReady(_town.StringId, "tavern"); i++) yield return 1f;
            if (Interiors.Interiors.IsReady(_town.StringId, "tavern"))
            {
                foreach (float w in ToDoor("tavern")) yield return w;
                if (UseDoor("tavern"))
                {
                    for (int i = 0; i < 20 && !Interiors.Interiors.IsInside; i++) yield return 0.5f;
                    for (int i = 0; i < 20 && people.People.Count(p => p.Location == "tavern" && p.Agent != null) == 0; i++) yield return 1f;
                    yield return 2f;
                    var tavern = people.People.Where(p => p.Location == "tavern" && p.Agent != null && p.Agent.IsActive()).ToList();
                    Record($"  tavern: {Census(tavern)}");
                    Agent keeper = tavern.FirstOrDefault(p => p.Character.Character.Occupation == Occupation.Tavernkeeper)?.Agent;
                    if (keeper != null) { foreach (float w in VoiceTalk(keeper, "keeper")) yield return w; foreach (float w in Quiet()) yield return w; }
                    else Fail("  no tavern keeper in the tavern");
                    Agent patron = tavern.Select(p => p.Agent).FirstOrDefault(a => a != keeper && Grown(a) && Alive.TavernBrawl.IsPatron(a));
                    if (patron != null) { foreach (float w in VoiceTalk(patron, "patron")) yield return w; foreach (float w in Quiet()) yield return w; }
                    else Record("  no patron in the tavern now");
                    foreach (float w in Leave()) yield return w;
                }
                else Fail("  the tavern door did not take the player in");
            }
            else Record("  the tavern was not loaded: its keeper not heard");

            // One voice per person.
            foreach (var kv in _voicesByAgent) Check(kv.Value.Count == 1, $"agent {kv.Key} kept one voice ({string.Join(", ", kv.Value)})");
            Check(_voicedLines >= 6, $"{_voicedLines} lines voiced by our pack, {_silentLines} left silent by it; model: played {VoiceLines.Played}, silent {VoiceLines.Silent}");

            // HOTFIX row 9 on this load (an English run only): the door guard's native-worded opener in German text, as shipped
            // (voice_lines_other_languages=0: silent) and with the fix (=1: voiced by its English words).
            if (AutoTest.Arguments.All(x => !x.StartsWith("textlang:")) && _guardTalked && guard != null && guard.IsActive())
                foreach (float w in GuardInGerman(guard)) yield return w;

            // A speaker leaves the world in mid-clip (the open world can; native's missions hardly ever).
            centre = people.People.Where(p => p.Location == "center" && p.Agent != null && p.Agent.IsActive()).ToList();
            Agent gone = Pick(Plain);
            if (gone != null) foreach (float w in VoiceGone(gone)) yield return w;
            else Record("  nobody left in the street to remove in mid-clip");
        }

        private static void VoiceOverModelName(out string name)
        {
            var m = Campaign.Current?.Models?.VoiceOverModel;
            name = m == null ? "none" : m.GetType().Name;
        }

        private static bool Grown(Agent a)
        {
            if (a == null || !(a.Character is CharacterObject c)) return false;
            string id = c.StringId ?? "";
            return a.Age >= 16f && !id.Contains("child") && !id.Contains("infant") && !id.Contains("teenager");
        }

        private Camera _faceCam;

        /// <summary>A close-up of the speaker's face for the lip-sync shots (the play camera sits behind the player, and the plumbing
        /// run's shots showed a horse's head over the mouth): MissionScreen.CustomCamera, as AutoTestPair.PlacePairCamera does,
        /// 0.85 m in front of the eyes and a little to the side, looking at the mouth. Set again before each shot.</summary>
        private bool FaceCamera(Agent a)
        {
            try
            {
                MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                       ?? _world.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
                if (screen == null || a == null || !a.IsActive()) return false;
                Vec3 head = a.GetEyeGlobalPosition();
                Vec2 f = a.LookDirection.AsVec2;
                if (f.LengthSquared < 0.01f) f = (_world.MainAgent.Position.AsVec2 - a.Position.AsVec2);
                f = f.LengthSquared > 0.0001f ? f.Normalized() : new Vec2(0f, 1f);
                var fwd = new Vec3(f.x, f.y, 0f);
                var right = new Vec3(f.y, -f.x, 0f);
                Vec3 eye = head + fwd * 0.85f + right * 0.18f + new Vec3(0f, 0f, 0.03f);
                Vec3 mouth = head + new Vec3(0f, 0f, -0.07f);
                if (_faceCam == null) _faceCam = Camera.CreateCamera();
                _faceCam.LookAt(eye, mouth, Vec3.Up);
                _faceCam.SetFovVertical(26f * (float)Math.PI / 180f, Screen.AspectRatio, 0.05f, 2000f);
                screen.CustomCamera = _faceCam;
                return true;
            }
            catch (Exception e)
            {
                Record($"    (the face camera threw {e.GetType().Name}: {e.Message})");
                return false;
            }
        }

        private void FaceCameraOff()
        {
            try
            {
                MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                       ?? _world.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
                if (screen != null && _faceCam != null && screen.CustomCamera == _faceCam) screen.CustomCamera = null;
            }
            catch (Exception)
            {
            }
        }

        private void VoiceShot(string tag)
        {
            try
            {
                string dir = System.IO.Path.Combine(WorldData.Root, "screens");
                System.IO.Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, tag + ".png"));
                _shots++;
            }
            catch (Exception)
            {
            }
        }

        private int _seenSeq;

        /// <summary>Talks to one person as a player would, checking each line our model voices; options by id, in this order.</summary>
        private IEnumerable<float> VoiceTalk(Agent a, string tag)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            if (cm.IsConversationInProgress) { cm.EndConversation(); yield return 1f; }
            Vec2 fwd = a.LookDirection.AsVec2.LengthSquared > 0.01f ? a.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            Vec2 xy = a.Position.AsVec2 + fwd * 1.4f;
            _world.MainAgent.TeleportToPosition(new Vec3(xy.x, xy.y, a.Position.z + 0.1f));
            _world.MainAgent.LookDirection = new Vec3(-fwd.x, -fwd.y, 0f);
            yield return 1f;
            var c = (CharacterObject)a.Character;
            Record($"  --- {tag}: {a.Name} ({c.StringId}, {c.Occupation}, {(c.IsFemale ? "female" : "male")}, age {a.Age:F0}, agent {a.Index})");
            _seenSeq = VoiceLines.Seq;
            bool started = InteractionHub.Instance != null && InteractionHub.Instance.TryInteract(a);
            Check(started && cm.IsConversationInProgress, $"talking to the {tag}");
            if (!cm.IsConversationInProgress) yield break;
            foreach (float w in VoiceLine(tag, "open")) yield return w;
            // Stage 0: into our questions (townsfolk, merchants, the keeper), or a patron's drink, or a door guard's "I want to
            // visit..." (his refusal or his price); then the land, the weather, "That's all."; then the talk is ended.
            string[][] want =
            {
                new[] { "cwe_ask_hub", "cwe_brawl_drink", "cwe_door_guard_hall", "cwe_door_guard_prison" },
                new[] { "cwe_ask_lore" }, new[] { "cwe_ask_weather" }, new[] { "cwe_ask_done" },
            };
            string[] never = { "leave", "never", "goodbye", "_exit", "_bye", "attack", "fight", "insult", "threat", "barter", "surrender", "bribe" };
            bool Out(ConversationSentenceOption o) => o.Id != null && (o.Id.Contains("leave") || o.Id.Contains("never") || o.Id.Contains("goodbye") || o.Id.Contains("_exit") || o.Id.Contains("_bye"));
            int stage = 0, guess = 0;
            string last = "the opening";
            for (int step = 0; step < 20 && cm.IsConversationInProgress; step++)
            {
                BackToWorld(last);
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                if (options.Count == 0)
                {
                    cm.ContinueConversation();
                    if (cm.IsConversationInProgress) foreach (float w in VoiceLine(tag, "next")) yield return w;
                    continue;
                }
                if (stage >= want.Length) break;   // "That's all." answered: the talk is ended below
                int pick = -1;
                while (pick < 0 && stage < want.Length)
                {
                    string[] ids = want[stage];
                    pick = options.FindIndex(o => o.IsClickable && o.Id != null && ids.Any(x => o.Id.StartsWith(x)));
                    if (pick >= 0 || stage == 0) break;
                    stage++;   // a topic not offered (the weather on a day with no weather effects): the next one
                }
                if (pick >= 0) stage++;
                else if (stage == 0 && guess++ < 4)
                    pick = options.FindIndex(o => o.IsClickable && o.Id != null && !never.Any(x => o.Id.Contains(x)));   // a greeting's neutral answer
                if (pick < 0) pick = options.FindIndex(Out);
                if (pick < 0) break;
                Record($"    options: {string.Join(" | ", options.Select(o => o.Id))} -> {options[pick].Id}");
                string id = options[pick].Id ?? "";
                last = id;
                cm.DoOption(pick);   // the player's line, then the partner's reply (played now, if voiced)
                if (cm.IsConversationInProgress) foreach (float w in VoiceLine(tag, id == "cwe_ask_lore" ? "lore" : "reply")) yield return w;
            }
            if (cm.IsConversationInProgress) cm.EndConversation();
            yield return 1f;
            BackToWorld(last);
            Check(VoiceProbe.CurrentSound(_world) == null, $"the {tag}'s talk over, no sound left");
        }

        /// <summary>HOTFIX row 9 (0.1.1), both arms on one load: the text language set to German (MBTextManager only, as textlang:
        /// does), then the door guard spoken to twice, voice_lines_other_languages 0 (as shipped in 0.1) then 1 (the fix), each by
        /// BattleSettings.Override as a set: word would; both put back after.</summary>
        private IEnumerable<float> GuardInGerman(Agent g)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            string before = TaleWorlds.Localization.MBTextManager.ActiveTextLanguage;
            string was = BattleSettings.Raw("voice_lines_other_languages");   // (null: unset, the profile's value; Override(null) puts that back)
            if (!TaleWorlds.Localization.MBTextManager.ChangeLanguage("Deutsch")) { Record("  row 9: the text language would not change to Deutsch"); yield break; }
            Record($"  --- row 9: the door guard ({g.Name}, agent {g.Index}) in German text, voice_lines_other_languages 0 then 1");
            try
            {
                foreach (string arm in new[] { "0", "1" })
                {
                    BattleSettings.Override("voice_lines_other_languages", arm);
                    if (cm.IsConversationInProgress) { cm.EndConversation(); yield return 1f; }
                    Vec2 fwd = g.LookDirection.AsVec2.LengthSquared > 0.01f ? g.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
                    Vec2 xy = g.Position.AsVec2 + fwd * 1.4f;
                    _world.MainAgent.TeleportToPosition(new Vec3(xy.x, xy.y, g.Position.z + 0.1f));
                    _world.MainAgent.LookDirection = new Vec3(-fwd.x, -fwd.y, 0f);
                    yield return 1f;
                    int seq = VoiceLines.Seq;
                    bool started = InteractionHub.Instance != null && InteractionHub.Instance.TryInteract(g);
                    if (!started || !cm.IsConversationInProgress) { Record($"  row 9, arm {arm}: the guard would not talk"); continue; }
                    for (int i = 0; i < 6 && VoiceLines.Seq == seq; i++) yield return 0.1f;
                    string said = cm.CurrentSentenceText;
                    VoiceLines.Decision d = VoiceLines.Recent.LastOrDefault(x => x.Seq > seq);
                    bool voiced = d != null && !string.IsNullOrEmpty(d.Path);
                    Record($"  row 9, voice_lines_other_languages={arm}: the guard says \"{said}\" -- {(voiced ? d.ToString() : "no clip of ours")}");
                    if (arm == "0")
                        Check(!voiced && said != "Yes? What do you want?", $"row 9 as shipped (0): in German text the guard's \"{said}\" is silent");
                    else
                        Check(voiced && d.Why != null && d.Why.Contains("English words"), $"row 9 with the fix (1): in German text the guard's \"{said}\" is voiced by its English words");
                    yield return 0.2f;
                    for (int i = 0; i < 100 && VoiceProbe.CurrentSound(_world) != null; i++) yield return 0.25f;
                    if (cm.IsConversationInProgress) cm.EndConversation();
                    yield return 1f;
                }
            }
            finally
            {
                BattleSettings.Override("voice_lines_other_languages", was);
                TaleWorlds.Localization.MBTextManager.ChangeLanguage(before);
            }
            Record($"  row 9: voice_lines_other_languages back to {was ?? "the profile's"} ({(BattleSettings.VoiceLinesOtherLanguages ? 1 : 0)}), text language back to {TaleWorlds.Localization.MBTextManager.ActiveTextLanguage}");
        }

        /// <summary>A talk option can open a screen over the world (a smith's first option: his wares, the inventory), which pauses
        /// the mission and with it every sound (11-13 04:30 run: each later clip "not let go", then "the world goes on" FAIL). The test
        /// closes it and says so: a fault of the test's pick, not of the voices.</summary>
        private void BackToWorld(string option)
        {
            var gsm = Game.Current?.GameStateManager;
            if (gsm == null || gsm.ActiveState is MissionState) return;
            Record($"    (test fault: \"{option}\" opened {gsm.ActiveState?.GetType().Name}; closed to go on)");
            try { gsm.PopState(); } catch (Exception e) { Record($"    (closing it threw {e.GetType().Name}: {e.Message})"); }
        }

        /// <summary>The partner's line just said: what our model decided for it (its numbered decisions since the last look), the clip
        /// on disk and playing; the long line's shots (a close-up on the speaker); waits for the clip to end.</summary>
        private IEnumerable<float> VoiceLine(string tag, string what)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            for (int i = 0; i < 6 && VoiceLines.Seq == _seenSeq; i++) yield return 0.1f;
            List<VoiceLines.Decision> fresh = VoiceLines.Recent.Where(x => x.Seq > _seenSeq).ToList();
            _seenSeq = VoiceLines.Seq;
            if (fresh.Count == 0)
            {
                SoundEvent native = VoiceProbe.CurrentSound(_world);
                Record($"    says: \"{cm.CurrentSentenceText}\" -- not one of our lines ({(native != null ? "a native clip plays" : "silent")})");
                if (native != null) for (int i = 0; i < 40 && VoiceProbe.CurrentSound(_world) != null; i++) yield return 0.25f;
                yield break;
            }
            VoiceLines.Decision d = fresh[fresh.Count - 1];
            foreach (VoiceLines.Decision x in fresh) Record($"    [voice] {x}");
            if (string.IsNullOrEmpty(d.Path)) { _silentLines++; yield break; }
            _voicedLines++;
            if (!_voicesByAgent.TryGetValue(d.AgentIndex, out HashSet<string> vs)) _voicesByAgent[d.AgentIndex] = vs = new HashSet<string>();
            vs.Add(d.Voice);
            string disk = VoiceProbe.OnDisk(d.Path);
            Check(!disk.Contains("MISSING"), $"{tag} \"{Short(d.Text)}\": clip and lip sync on disk ({disk})");
            yield return 0.2f;   // (the event starts in the engine's next update)
            SoundEvent sound = VoiceProbe.CurrentSound(_world);
            Check(sound != null && sound.IsPlaying(), $"{tag} \"{Short(d.Text)}\": native's player plays it (sound id {sound?.GetSoundId() ?? -1})");
            Agent speaker = _world.Agents.FirstOrDefault(x => x.Index == d.AgentIndex);
            bool shots = what == "lore" || (what == "open" && (tag == "guard" || tag == "patron"));
            if (shots)
            {
                bool cam = FaceCamera(speaker);
                yield return 0.4f;
                FaceCamera(speaker);
                VoiceShot($"voices_{tag}_during1");
                yield return 0.7f;
                FaceCamera(speaker);
                VoiceShot($"voices_{tag}_during2");
                Record($"    shots during the clip (face camera {(cam ? "on" : "NOT set: the play camera")})");
            }
            for (int i = 0; i < 100 && VoiceProbe.CurrentSound(_world) != null; i++) yield return 0.25f;   // native lets it go when it stops
            Check(VoiceProbe.CurrentSound(_world) == null, $"{tag} \"{Short(d.Text)}\": the clip ended and was let go");
            if (shots)
            {
                FaceCamera(speaker);
                yield return 0.3f;
                FaceCamera(speaker);
                VoiceShot($"voices_{tag}_after");
                FaceCameraOff();
            }
        }

        private static string Short(string s) => s == null ? "" : s.Length <= 40 ? s : s.Substring(0, 37) + "...";

        /// <summary>A talk whose speaker is removed while its clip plays: the talk ends, no sound is left, the world goes on.</summary>
        private IEnumerable<float> VoiceGone(Agent a)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            Record($"  --- removed in mid-clip: {a.Name} (agent {a.Index}); voice_removed_guard={(BattleSettings.VoiceRemovedGuard ? 1 : 0)}");
            Vec2 fwd = a.LookDirection.AsVec2.LengthSquared > 0.01f ? a.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            Vec2 xy = a.Position.AsVec2 + fwd * 1.4f;
            _world.MainAgent.TeleportToPosition(new Vec3(xy.x, xy.y, a.Position.z + 0.1f));
            yield return 1f;
            if (InteractionHub.Instance == null || !InteractionHub.Instance.TryInteract(a) || !cm.IsConversationInProgress) { Fail("  could not talk to the one to remove"); yield break; }
            yield return 0.5f;
            for (int step = 0; step < 8 && cm.IsConversationInProgress; step++)
            {
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                int hub = options.FindIndex(o => o.Id != null && o.Id.StartsWith("cwe_ask_hub"));
                int lore = options.FindIndex(o => o.Id == "cwe_ask_lore");
                if (lore >= 0) { cm.DoOption(lore); break; }
                if (hub >= 0) cm.DoOption(hub);
                else if (options.Count == 0) cm.ContinueConversation();
                else cm.DoOption(Math.Max(0, options.FindIndex(o => o.IsClickable)));
                yield return 0.7f;
            }
            yield return 0.8f;
            SoundEvent sound = VoiceProbe.CurrentSound(_world);
            Check(sound != null && sound.IsPlaying(), $"the long line plays before the removal ({VoiceLines.Last})");
            int released = VoiceLines.Released, removed = OpenWorldConversations.PartnersRemoved;
            a.FadeOut(true, true);
            for (int i = 0; i < 12; i++) yield return 0.25f;
            Check(OpenWorldConversations.PartnersRemoved > removed && !cm.IsConversationInProgress, "the talk ended with its speaker gone");
            Check(VoiceProbe.CurrentSound(_world) == null, $"no sound left (guard released {VoiceLines.Released - released})");
            if (cm.IsConversationInProgress) cm.EndConversation();
            for (int i = 0; i < 8; i++) yield return 0.5f;   // native's ticks that would reach for the gone speaker
            Check(WorldRunning(), "the world goes on");
        }
    }
}
