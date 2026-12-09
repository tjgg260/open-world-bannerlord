using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Incidents;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:incidents (ALIVE_WORLD 1.5; alive_incidents on for the run): with the switch off a pending native incident
        /// stays on the map screen unseen (native's way in the world); on, one with a physical form is staged ahead on the
        /// road out of view, met by walking up, its native options chosen (InvokeOption: effects and cooldown); one
        /// without a form is shown over the world; one ridden past is resolved unseen; the people leave unseen.
        /// </summary>
        private IEnumerable<float> IncidentsTest()
        {
            PhysicalIncidents pi = PhysicalIncidents.Instance;
            MapState ms = Game.Current.GameStateManager.LastOrDefault<MapState>();
            Check(pi != null && ms != null, $"incidents in the world; the map screen underneath ({Game.Current.GameStateManager.ActiveState?.GetType().Name} on top)");
            if (pi == null || ms == null) yield break;
            var all = MBObjectManager.Instance.GetObjectTypeList<Incident>().ToList();
            var physical = PhysicalIncidents.Forms.Keys.Select(id => all.FirstOrDefault(x => x.StringId == id)).Where(x => x != null && PhysicalIncidents.CanInvoke(x)).ToList();
            var plain = all.Where(x => !PhysicalIncidents.Forms.ContainsKey(x.StringId) && PhysicalIncidents.CanInvoke(x)).ToList();
            Record($"  {all.Count} native incidents; invokable now: {physical.Count} with a physical form ({string.Join(", ", physical.Select(x => x.StringId))}), {plain.Count} without");

            // 1. Off: native's way -- left on the map screen, never seen.
            BattleSettings.Override("alive_incidents", "0");
            Incident any = physical.FirstOrDefault() ?? plain.FirstOrDefault();
            if (any != null)
            {
                ms.NextIncident = any;
                yield return 3f;
                Check(ms.NextIncident == any && !pi.InquiryUp, $"switched off: {any.StringId} stays pending on the map screen, unseen (the world's state is {Game.Current.GameStateManager.ActiveState?.GetType().Name})");
                ms.NextIncident = null;
            }
            BattleSettings.Override("alive_incidents", "1");
            GoHome();
            yield return 2f;
            Vec2 out0 = _world.MainAgent.Position.AsVec2;

            // 2. A physical one: staged ahead, met, chosen.
            Incident inc = physical.FirstOrDefault(x => x.StringId == "incident_broken_wagon") ?? physical.FirstOrDefault();
            if (inc == null)
            {
                // None meets native's conditions in the test campaign: one forced (its native options still apply).
                inc = all.FirstOrDefault(x => x.StringId == "incident_broken_wagon") ?? all.FirstOrDefault(x => PhysicalIncidents.Forms.ContainsKey(x.StringId));
                PhysicalIncidents.TestForce = inc;
                Record($"  no physical incident meets native's conditions now: {inc?.StringId} forced");
            }
            if (inc == null) Fail("no incident with a physical form");
            else
            {
                int met0 = pi.Met, res0 = pi.Resolved;
                ms.NextIncident = inc;
                for (int i = 0; i < 40 && pi.State != "waiting"; i++) yield return 0.5f;
                Vec3 anchor = pi.Anchor;
                Check(pi.State == "waiting" && pi.CastCount >= 1 && anchor.IsValid && (anchor - _world.MainAgent.Position).Length >= 45f,
                      $"{inc.StringId} staged ahead: {pi.CastCount} people, {(anchor.IsValid ? (anchor - _world.MainAgent.Position).Length : -1f):F0} m off, out of view");
                if (anchor.IsValid)
                {
                    Vec2 back = (_world.MainAgent.Position.AsVec2 - anchor.AsVec2).Normalized();
                    _world.MainAgent.TeleportToPosition(Ground(anchor.AsVec2 + back * 4f));
                    for (int i = 0; i < 20 && !pi.InquiryUp; i++) yield return 0.5f;
                    Check(pi.Met > met0 && pi.InquiryUp && pi.Current == inc.StringId, $"walked up to it: its native options ({inc.NumOfOptions}: {string.Join(" | ", Enumerable.Range(0, inc.NumOfOptions).Select(k => inc.GetOptionText(k)))})");
                    pi.Choose(0);
                    yield return 2f;
                    Check(pi.Resolved > res0 && pi.LastChoice.StartsWith(inc.StringId), $"chosen: {pi.LastChoice}");
                    _world.MainAgent.TeleportToPosition(Ground(anchor.AsVec2 + back * 350f));
                    for (int i = 0; i < 40 && pi.State != "none"; i++) yield return 1f;
                    Check(pi.State == "none", $"its people gone unseen ({pi.State})");
                }
            }

            // 3. One without a physical form: over the world.
            Incident flat = plain.FirstOrDefault();
            if (flat == null) Record("  no incident without a physical form can be invoked now: skipped");
            else
            {
                int shown0 = pi.ShownOverWorld, res0 = pi.Resolved;
                ms.NextIncident = flat;
                for (int i = 0; i < 20 && !pi.InquiryUp; i++) yield return 0.5f;
                Check(pi.ShownOverWorld > shown0 && pi.InquiryUp, $"{flat.StringId} shown over the world: \"{flat.Title}\"");
                pi.Choose(0);
                yield return 2f;
                Check(pi.Resolved > res0, $"chosen: {pi.LastChoice}");
            }

            // 4. One ridden past: resolved unseen.
            if (inc != null)
            {
                int ign0 = pi.Ignored;
                GoHome();
                yield return 2f;
                ms.NextIncident = inc;
                for (int i = 0; i < 40 && pi.State != "waiting"; i++) yield return 0.5f;
                Vec3 anchor = pi.Anchor;
                if (anchor.IsValid)
                {
                    Vec2 away = (_world.MainAgent.Position.AsVec2 - anchor.AsVec2).Normalized();
                    _world.MainAgent.TeleportToPosition(Ground(anchor.AsVec2 + away * (PhysicalIncidents.GiveUpMetres + 100f)));
                    for (int i = 0; i < 20 && pi.Ignored == ign0; i++) yield return 0.5f;
                    Check(pi.Ignored > ign0, "ridden past: resolved unseen (its cooldown, no effect)");
                    for (int i = 0; i < 40 && pi.State != "none"; i++) yield return 1f;
                    Check(pi.State == "none", $"and torn down unseen ({pi.State})");
                }
                else Fail("the second staging found no place");
            }
            // 5. incidents_dialogue (D153; the user 12-01: no menus but dialogue): no popup -- a person comes to the player
            //    (standing still: from behind, out of view) and speaks it; the choice is a line in a real talk.
            Incident spoken = plain.Skip(1).FirstOrDefault() ?? flat;
            if (spoken == null) Record("  dialogue: no incident without a physical form can be invoked now: skipped");
            else
            {
                BattleSettings.Override("incidents_dialogue", "1");
                GoHome();
                yield return 2f;
                TaleWorlds.CampaignSystem.Conversation.ConversationManager cm = TaleWorlds.CampaignSystem.Campaign.Current.ConversationManager;
                int res0 = pi.Resolved, spoken0 = IncidentTalk.Spoken, shown0 = pi.ShownOverWorld;
                ms.NextIncident = spoken;
                for (int i = 0; i < 120 && !cm.IsConversationInProgress; i++) yield return 0.5f;
                Agent who = IncidentTalk.SpeakerNow;
                Check(cm.IsConversationInProgress && IncidentTalk.Spoken > spoken0 && pi.ShownOverWorld == shown0 && !InformationManager.IsAnyInquiryActive(),
                      $"{spoken.StringId} ({spoken.TypeId}) is spoken by {who?.Name} ({(who != null ? (who.Position - _world.MainAgent.Position).Length : -1f):F1} m off), with no popup");
                Record($"  dialogue: \"{IncidentTalk.LastLine}\"");
                bool picked = false;
                var seen = new List<string>();
                for (int step = 0; step < 12 && cm.IsConversationInProgress; step++)
                {
                    var options = cm.CurOptions ?? new List<TaleWorlds.CampaignSystem.Conversation.ConversationSentenceOption>();
                    if (options.Count == 0) { cm.ContinueConversation(); yield return 0.7f; continue; }
                    seen.AddRange(options.Select(o => o.Id));
                    int pick = options.FindIndex(o => o.Id != null && o.Id.StartsWith("cwe_inc_opt_"));
                    if (pick < 0) pick = options.Count - 1;
                    else if (!picked) { picked = true; Record($"  dialogue: the player's lines: {string.Join(" | ", options.Select(o => o.Text))}"); }
                    cm.DoOption(pick);
                    yield return 0.8f;
                }
                if (cm.IsConversationInProgress) cm.EndConversation();
                Check(picked && pi.Resolved > res0, $"the choice was a line in the talk and resolved it ({pi.LastChoice}; their last line: \"{IncidentTalk.LastLine}\"; options seen {string.Join(", ", seen.Distinct())})");
                for (int i = 0; i < 80 && IncidentTalk.Busy; i++) yield return 1f;
                Check(!IncidentTalk.Busy, "the speaker went on his way");
                BattleSettings.Override("incidents_dialogue", "0");
            }

            PhysicalIncidents.TestForce = null;
            BattleSettings.Override("alive_incidents", "0");
            GoHome();
            yield return 2f;
        }
    }
}
