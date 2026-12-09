using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Camp;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:camp_evening (R-151; camp_life_fire and companion_requests on for the run). Launch:
        /// "livingnew town_V1 1 18 play:camp_evening realpace" (an evening start).
        /// The party: 30 men and two companions out in the field, the men owed their pay (the state a player meets; the word sets
        /// it, it does not choose the night). [T]'s own path makes camp in the world without the menu; tonight's event is the
        /// rules' pick. For a quarrel the player walks up to it; a deserter is brought in by the sentries. A companion comes over
        /// by himself; the first answer of each dialogue is taken. [T] again sleeps (the wait menu), and the camp is struck when
        /// it is broken. "camp_evening_shots": shots of the event and the companion walking up.
        /// "camp_incidents" (camp_incidents, incidents_in_world on): native's roll is the one step stood in for (its global cooldown
        /// keeps it 8-15 days away): the first of R-151's 30 incidents whose native condition holds is offered through the router
        /// (PhysicalIncidents.Offer, as native's InvokeIncident prefix does), held, played at tonight's fire in place of the
        /// rules' event, and answered with native's first option (its effects and cooldowns).
        /// </summary>
        private IEnumerable<float> CampEveningTest()
        {
            Pin("camp_pitch", TurnOn("camp_pitch"));
            Pin("camp_life_fire", TurnOn("camp_life_fire"));
            Pin("companion_requests", TurnOn("companion_requests"));
            PlayerCamp camp = _world.GetMissionBehavior<PlayerCamp>();
            CampEvening eve = _world.GetMissionBehavior<CampEvening>();
            Check(camp != null && eve != null, "the camp and the evening behaviours are in the world");
            if (camp == null || eve == null) yield break;
            bool shots = System.Array.IndexOf(AutoTest.Arguments, "camp_evening_shots") >= 0;
            foreach (float w in OutInTheField(30, 0.2f)) yield return w;
            foreach (float w in WithCompanions(2)) yield return w;
            MobileParty.MainParty.HasUnpaidWages = 1f;
            bool incidents = System.Array.IndexOf(AutoTest.Arguments, "camp_incidents") >= 0;
            if (incidents) foreach (float w in HoldACampIncident()) yield return w;
            float hour = CampaignTime.Now.CurrentHourInDay;
            Check(CampEveningRules.IsEvening(hour), $"the evening: {hour:F1}h");

            // [T]: camp in the world, no menu
            int evenings = CampEvening.Evenings;
            bool took = CampEvening.OnRestKey();
            yield return 6f;
            Check(took && eve.Active && CampEvening.Evenings == evenings + 1 && Campaign.Current.CurrentMenuContext == null && camp.Pitched,
                  $"[T] in the evening makes camp in the world: menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, pitched {camp.Pitched} ({camp.LastLayout})");
            Record($"  tonight: {CampEvening.LastEvent} ({CampEvening.LastWhy})");

            // tonight's event
            int played = CampEvening.EventsPlayed;
            for (int i = 0; i < 40 && CampEvening.EventsPlayed == played && !eve.EventDone; i++) yield return 1f;
            Check(CampEvening.EventsPlayed == played + 1 || eve.TonightsEvent == CampEveningRules.Event.None, $"the event began: {eve.TonightsEvent} with {eve.EventMan?.Name}");
            if (shots && eve.EventMan != null) { yield return 8f; SaveLoadShot("camp_evening_" + eve.TonightsEvent.ToString().ToLowerInvariant()); yield return 3f; }
            ConversationManager cm = Campaign.Current.ConversationManager;
            for (int i = 0; i < 240 && !eve.EventDone; i++)
            {
                Agent man = eve.EventMan;
                if (eve.TonightsEvent == CampEveningRules.Event.Quarrel && man != null && !cm.IsConversationInProgress && i == 20)
                {
                    Vec2 to = man.Position.AsVec2 + (_world.MainAgent.Position.AsVec2 - man.Position.AsVec2).Normalized() * 2.5f;
                    _world.MainAgent.TeleportToPosition(Ground(to));   // the player walks up to them
                    Record("  you walk up to the quarrel");
                }
                if (cm.IsConversationInProgress) { foreach (float w in TakeFirstAnswers(cm, "event")) yield return w; }
                yield return 1f;
            }
            Check(eve.EventDone, $"the event is over: {CampEvening.LastEvent}, answer {CampEvening.LastAnswer}, morale now {MobileParty.MainParty.Morale:F0}");
            if (incidents && _heldIncident != null)
                Check(eve.TonightsEvent == CampEveningRules.Event.Incident && CampIncidents.Answered == _answeredBefore + 1,
                      $"the held incident was played at the fire and answered: {CampIncidents.Last} (taken {CampIncidents.Taken}, played {CampIncidents.Played}, answered {CampIncidents.Answered}, unseen {CampIncidents.Unseen})");

            // a companion comes over
            int requests = CampEvening.Requests;
            for (int i = 0; i < 40 && eve.Comer == null && !eve.RequestDone; i++) yield return 1f;
            if (shots && eve.Comer != null) { yield return 3f; SaveLoadShot("camp_evening_companion"); }
            for (int i = 0; i < 40 && !eve.RequestDone; i++)
            {
                if (cm.IsConversationInProgress) { foreach (float w in TakeFirstAnswers(cm, "companion")) yield return w; }
                yield return 1f;
            }
            Check(CampEvening.Requests == requests + 1 && eve.RequestDone, $"a companion came to talk: {CampEvening.LastRequest}; answered {CampEvening.LastAnswer}");

            // [T] again: sleep; then break camp
            took = CampEvening.OnRestKey();
            yield return 3f;
            Check(took && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == CampRest.CampMenu && camp.Pitched, "[T] again: to sleep in the wait menu, the camp still up");
            CampRest.BreakCamp("You break camp (test).");
            yield return 5f;
            Check(!eve.Active && !camp.Pitched && Campaign.Current.CurrentMenuContext == null, $"the camp broken: evening over ({CampEvening.LastEnd}), struck, {camp.Props} props left to pack");
            GoHome();
        }

        private TaleWorlds.CampaignSystem.Incidents.Incident _heldIncident;
        private int _answeredBefore;

        /// <summary>camp_incidents: one of R-151's incidents whose native condition holds, offered through the router and held.</summary>
        private IEnumerable<float> HoldACampIncident()
        {
            Pin("camp_incidents", TurnOn("camp_incidents"));
            Pin("incidents_in_world", TurnOn("incidents_in_world"));
            CampIncidents ci = Campaign.Current.GetCampaignBehavior<CampIncidents>();
            ci?.RouteNow();
            yield return 1f;
            _heldIncident = null;
            _answeredBefore = CampIncidents.Answered;
            int fits = 0;
            foreach (var inc in TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObjectTypeList<TaleWorlds.CampaignSystem.Incidents.Incident>())
            {
                if (!CampIncidentRules.Ours(inc.StringId) || !Alive.PhysicalIncidents.CanInvoke(inc)) continue;
                fits++;
                if (_heldIncident == null) _heldIncident = inc;
            }
            Record($"  camp incidents: {fits} of R-151's {CampIncidentRules.Count} fit this party now; offering {_heldIncident?.StringId ?? "none"}");
            if (_heldIncident == null) yield break;
            bool taken = Alive.PhysicalIncidents.Offer(_heldIncident, "test word");
            Check(taken && ci?.Waiting == _heldIncident, $"the router gave {_heldIncident.StringId} to the evening fire: {Alive.PhysicalIncidents.LastRouted}");
        }

        private IEnumerable<float> TakeFirstAnswers(ConversationManager cm, string what)
        {
            for (int step = 0; step < 12 && cm.IsConversationInProgress; step++)
            {
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                if (options.Count == 0) { cm.ContinueConversation(); yield return 0.8f; continue; }
                Record($"  [{what}] \"{cm.CurrentSentenceText}\" -> \"{options[0].Text}\" (of {options.Count})");
                cm.DoOption(0);
                yield return 0.8f;
            }
            if (cm.IsConversationInProgress) { Record($"  [{what}] the talk did not close by itself"); cm.EndConversation(); }
        }
    }
}
