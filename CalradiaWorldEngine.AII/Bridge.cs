using System;
using System.Collections.Generic;
using AIInfluence.Modding;
using CalradiaWorldEngine.Gameplay.Compat;

namespace CalradiaWorldEngine.AII
{
    /// <summary>
    /// R-158 (tools/design/AII_BRIDGE.md): the glue between AI Influence's official Modding API and our world. No rules live
    /// here: it registers the prompt providers, which read AiiFacts.Current (an immutable snapshot), and passes AI Influence's
    /// main-thread events to AiiFacts. No reflection into AIInfluence.dll, no LLM calls of our own.
    /// </summary>
    public sealed class Bridge : IAiiBridge
    {
        public const int MinApi = 7;
        private int _notes, _turns, _errors;

        public string Health => $"api {LoadedApi()}, notes {_notes}, turns {_turns}, errors {_errors}, spoke {AiiFacts.Spoke}, requests {AiiFacts.Requests}, " +
                                $"misses {AiiFacts.Misses}, rebuilds {AiiFacts.Rebuilds} (worst {AiiFacts.WorstRebuildMs:F2} ms), ours muted {AiiFacts.OursMuted}; wave 1: {AiiFacts.Wave1Health}";

        /// <summary>The loaded AIInfluence.Modding's own Version (a const: AIInfluenceApi.Version here would be the one we compiled against).</summary>
        private static int LoadedApi()
        {
            try { return Convert.ToInt32(typeof(AIInfluenceApi).GetField("Version").GetRawConstantValue()); }
            catch (Exception) { return -1; }
        }

        public bool Start(out string why)
        {
            int api = LoadedApi();
            if (api < MinApi) { why = $"AI Influence's Modding API is {api}, we need {MinApi}+"; return false; }
            if (AiiFacts.ContextOn)
            {
                AIInfluenceApi.Prompt.SetWorldRules(AiiFacts.ModId, AiiFacts.WorldRulesNow);
                AIInfluenceApi.Prompt.RegisterCharacterNotes(AiiFacts.ModId, Notes);
                AIInfluenceApi.Prompt.RegisterTurnContext(AiiFacts.ModId, Turn);
            }
            AIInfluenceApi.Events.NpcSpoke += OnNpcSpoke;
            AIInfluenceApi.Events.PlayerSpoke += OnPlayerSpoke;
            AIInfluenceApi.Events.RequestStarted += OnRequestStarted;
            AIInfluenceApi.Events.RequestFinished += OnRequestFinished;
            if (AiiFacts.ReplyEditsOn) { AIInfluenceApi.Events.ReplyReceived += OnReplyReceived; _replies = true; }
            why = $"API {api}, AI Influence {AIInfluenceApi.ModVersion ?? "?"}";
            return true;
        }

        public void Stop()
        {
            AIInfluenceApi.Events.NpcSpoke -= OnNpcSpoke;
            AIInfluenceApi.Events.PlayerSpoke -= OnPlayerSpoke;
            AIInfluenceApi.Events.RequestStarted -= OnRequestStarted;
            AIInfluenceApi.Events.RequestFinished -= OnRequestFinished;
            if (_replies) { AIInfluenceApi.Events.ReplyReceived -= OnReplyReceived; _replies = false; }
            AIInfluenceApi.UnregisterAll(AiiFacts.ModId);
        }

        public bool SayLine(string text)
        {
            try { return AIInfluenceApi.IsReady && AIInfluenceApi.Scene.SubmitPlayerLine(AiiFacts.ModId, text); }
            catch (Exception) { _errors++; return false; }
        }

        public bool Approach(string personId, string situation)
        {
            try { return AIInfluenceApi.IsReady && AIInfluenceApi.Scene.ApproachPlayer(AiiFacts.ModId, personId, situation); }
            catch (Exception) { _errors++; return false; }
        }

        // ---------------- R-158 wave 1 ----------------

        private bool _replies;

        public void RegisterAction(string name, string usage, string description, Func<string, bool> offeredTo, Action<string, Func<string, string>> execute)
        {
            AIInfluenceApi.Actions.Register(AiiFacts.ModId, new ModAction
            {
                Name = name,
                Usage = usage,
                Description = description,
                // Any thread. Only in a talk with the player, in a scene: there is someone to point for and a map to mark.
                IsAvailable = turn =>
                {
                    try { return turn != null && turn.InScene && turn.PlayerPresent && turn.Kind == TalkKind.Conversation && turn.Speaker != null && !turn.Speaker.IsHero && offeredTo(turn.Speaker.Id); }
                    catch (Exception) { _errors++; return false; }
                },
                // Main thread, when the line is delivered.
                Execute = call =>
                {
                    try { if (call?.Line != null) execute(call.Line.SpeakerId, call.Get); }
                    catch (Exception) { _errors++; }
                },
            });
        }

        public bool ReportLocalNews(string description, string settlementId, string heroId)
        {
            try
            {
                return AIInfluenceApi.IsReady && AIInfluenceApi.World.ReportLocalNews(AiiFacts.ModId,
                    new LocalNewsDraft { Description = description, SettlementId = settlementId, HeroId = heroId });
            }
            catch (Exception) { _errors++; return false; }
        }

        public bool AddHistoryNote(string heroId, string text)
        {
            try
            {
                if (!AIInfluenceApi.IsReady) return false;
                // A hero AI Influence has no data for yet gets it made first (the same data it makes when the hero comes near the
                // player; the model writes nothing until their first talk).
                if (AIInfluenceApi.Npcs.Get(heroId) == null && !AIInfluenceApi.Npcs.Initialize(AiiFacts.ModId, heroId)) return false;
                return AIInfluenceApi.Npcs.AddHistoryNote(AiiFacts.ModId, heroId, text);
            }
            catch (Exception) { _errors++; return false; }
        }

        // Not the main thread: reads our board, edits the command list, calls nothing in the game.
        private void OnReplyReceived(NpcReply reply)
        {
            try { if (reply?.Commands != null) AiiFacts.ReplyReceived(reply.SpeakerId, reply.SpeakerIsHero, reply.Commands); }
            catch (Exception) { _errors++; }
        }

        // Any thread: read the snapshot only.
        private string Notes(PromptSubject who)
        {
            try
            {
                if (who == null || who.IsHero) return null;
                AiiRules.Snapshot s = AiiFacts.Current;
                string n = s.NotesFor(who.Id);
                if (n.Length == 0) { AiiFacts.Missed(); return null; }
                _notes++;
                return n;
            }
            catch (Exception) { _errors++; return null; }
        }

        private string Turn(PromptTurn turn)
        {
            try
            {
                if (turn == null || !turn.InScene || turn.Kind == TalkKind.Remote || turn.Kind == TalkKind.Letter) return null;
                string t = AiiFacts.Current.TurnFor(turn.Speaker?.Id);
                if (t.Length == 0) { AiiFacts.Missed(); return null; }
                _turns++;
                return t;
            }
            catch (Exception) { _errors++; return null; }
        }

        // Main thread.
        private static void OnNpcSpoke(NpcLine line) { if (line != null) AiiFacts.NpcSpoke(line.SpeakerId, line.Text); }
        private static void OnPlayerSpoke(PlayerLine line) { if (line != null) AiiFacts.PlayerSpoke(line.AddressedId, line.Text); }
        private static void OnRequestStarted(AiRequestInfo r) => AiiFacts.RequestStarted();
        private static void OnRequestFinished(AiRequestInfo r) => AiiFacts.RequestFinished();
    }
}
