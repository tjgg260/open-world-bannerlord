using TaleWorlds.CampaignSystem;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    // R-148 (pass_barks; tools/design/PASS_REACTIONS.md "The lines"): what people say as they react to the player passing. The movement is
    // the animation lane's (PassReactions: step aside, greet, bow, stare, snub, flee); it fires PassReactions.Reacted as each reaction
    // shows and PlayerGreeted when the player's greeting key is answered. Here the reacting person says a line of their reaction's own set
    // (react_greet, react_bow, ... in the culture's table) in their own voice, with lip sync, as a bark: "Mind the horse!", "My lord.".
    public partial class AmbientTalk
    {
        private bool _reactHooked;
        public int Reacts;

        private void HookReactions()
        {
            if (_reactHooked || !BattleSettings.PassBarks) return;
            PassReactions.Reacted += OnReacted;
            PassReactions.PlayerGreeted += OnPlayerGreeted;
            _reactHooked = true;
        }

        /// <summary>The events are static: let go at the mission's end, or the next mission would call into this one.</summary>
        private void UnhookReactions()
        {
            if (!_reactHooked) return;
            PassReactions.Reacted -= OnReacted;
            PassReactions.PlayerGreeted -= OnPlayerGreeted;
            _reactHooked = false;
        }

        private void OnReacted(Agent a, string tag) => SayReaction(a, tag, false, false);

        private void OnPlayerGreeted(Agent a, bool hostile, Reaction answer) =>
            SayReaction(a, answer == Reaction.None ? null : PassReactionRules.Tag(answer), true, hostile);

        /// <summary>On the main thread (PassReactions' tick). Only people ambient talk already hears: voiced, grown, on foot, within its
        /// ring (Gather, refreshed each second). The line starts at the next quarter-second check.</summary>
        private void SayReaction(Agent a, string tag, bool answer, bool threatened)
        {
            if (!BattleSettings.PassBarks || !Enabled || _rules == null || a == null || tag == null || !a.IsActive()) return;
            Agent me = Mission.MainAgent;
            if (me == null) return;
            object place = PlaceNow;
            if (DuckState(place).Reason != null) return;
            int i = _peopleAgents.IndexOf(a);
            if (i < 0) return;
            if (_bark != null)
            {
                if (!answer || _bark.A == a && _bark.Scene.SetId == tag) return;
                End(ref _bark, "the player's greeting is answered");   // the player spoke to them: their answer comes before a passing bark
            }
            if (_convo != null && (_convo.A == a || _convo.B == a)) return;
            TalkScene scene = _rules.PlanReaction(Mission.CurrentTime, _people[i], tag, answer, threatened, Hero.MainHero?.IsFemale == true, _tags, HasClip);
            if (scene == null) return;
            _bark = new Play { Scene = scene, A = a, NextAt = Mission.CurrentTime, Place = place, Rules = _rules };
            Barks++;
            Reacts++;
            Note($"{scene} begins as they react ({tag}{(answer ? ", answering the player" : "")}{(threatened ? ", threatened" : "")}): {a.Name} (agent {a.Index}, {_voiceOf[a]}), {a.Position.Distance(me.Position):F1} m from the player");
        }
    }
}
