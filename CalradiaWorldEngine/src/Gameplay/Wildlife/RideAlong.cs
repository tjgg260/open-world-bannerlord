using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// Riding with a patrol (WISHLIST_SOCIETY_WAR D.3, "Ask to join a hunt or a patrol"; battle_settings ask_hunt; the
    /// hunt half is WildlifeLogic's Hunters): in the native patrol talk (hail a settlement's patrol party in the world:
    /// `patrol_talk_start_1`) the player may ask "May I ride with your patrol a while?". A patrol not at war with the
    /// player, whose lord does not dislike them (relation -10 or better), says yes and goes on its rounds.
    /// <list type="bullet">
    /// <item>Each hour the player keeps within 400 m of it, its eyes are theirs: bandit parties within the patrol's
    /// spotting range are marked on the map (the native tracker) and named with their bearing, two an hour at
    /// most.</item>
    /// <item>A battle the patrol wins with the player on its side: relation +2 with the patrol's lord.</item>
    /// <item>Eight hours with it: the patrol thanks them (relation +2 with its lord, renown +1). Two hours away from it,
    /// or the patrol gone: the ride ends.</item>
    /// </list>
    /// The ride is the session's (not saved): a load ends it.
    /// </summary>
    public sealed class RideAlongBehavior : CampaignBehaviorBase
    {
        public const float Near = 400f;
        public const int Hours = 8, AwayHours = 2;

        private MobileParty _patrol;
        private int _with, _away;
        private readonly HashSet<MobileParty> _shown = new HashSet<MobileParty>();
        private bool _refused;

        public static RideAlongBehavior Instance { get; private set; }
        public MobileParty Patrol => _patrol;
        public int Rides { get; private set; }
        public int Sightings { get; private set; }
        public string Last { get; private set; } = "";

        public RideAlongBehavior()
        {
            Instance = this;
        }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, Hourly);
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        }

        public override void SyncData(IDataStore dataStore) { }

        private void AddDialogs(CampaignGameStarter st)
        {
            st.AddPlayerLine("cwe_patrol_ride", "patrol_talk_start_1", "cwe_patrol_ride_r", "{=!}May I ride with your patrol a while?", CanAsk, null, 90);
            st.AddDialogLine("cwe_patrol_ride_answer", "cwe_patrol_ride_r", "close_window", "{=!}{CWE_PATROL_ANSWER}", Answer, Consequence);
        }

        private bool CanAsk()
        {
            MobileParty p = MobileParty.ConversationParty;
            return BattleSettings.AskHunt && p != null && p.IsPatrolParty && _patrol == null && p.MapFaction != null && !p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction);
        }

        private bool Answer()
        {
            MobileParty p = MobileParty.ConversationParty;
            Hero lord = p?.HomeSettlement?.Owner;
            _refused = lord != null && lord != Hero.MainHero && lord.GetRelationWithPlayer() < -10f;
            MBTextManager.SetTextVariable("CWE_PATROL_ANSWER", _refused
                ? new TextObject($"{{=!}}{lord?.Name} would not thank us for it. Go your own way.")
                : new TextObject($"{{=!}}Ride with us if you like. We keep the roads round {p?.HomeSettlement?.Name}; keep up, and keep your eyes open."));
            return true;
        }

        private void Consequence()
        {
            MobileParty p = MobileParty.ConversationParty;
            if (!_refused && p != null) Start(p);
            if (PlayerEncounter.Current != null) PlayerEncounter.LeaveEncounter = true;
        }

        /// <summary>The ride begins (the talk's yes, or a test).</summary>
        public void Start(MobileParty patrol)
        {
            _patrol = patrol;
            _with = _away = 0;
            _shown.Clear();
            Rides++;
            Last = $"riding with {patrol.Name}";
            Log.Info($"ride along: the player rides with {patrol.Name} of {patrol.HomeSettlement?.Name}");
        }

        private void Hourly()
        {
            MobileParty p = _patrol;
            if (p == null) return;
            if (!BattleSettings.AskHunt || !p.IsActive) { End(false, "the patrol is gone"); return; }
            float d = (LivingWorld.MapToScene(p.Position.ToVec2()) - LivingWorld.MapToScene(MobileParty.MainParty.Position.ToVec2())).Length;
            if (d > Near)
            {
                if (++_away > AwayHours) End(false, "you lost the patrol");
                return;
            }
            _away = 0;
            _with++;
            Spot(p);
            if (_with >= Hours) End(true, "the patrol's rounds are done");
        }

        /// <summary>The patrol's eyes: bandit parties it can see, marked on the map (two an hour).</summary>
        public int Spot(MobileParty p)
        {
            int n = 0;
            float range = p.SeeingRange;
            Vec2 at = p.Position.ToVec2();
            foreach (MobileParty b in MobileParty.All)
            {
                if (n >= 2) break;
                if (!b.IsActive || !b.IsBandit || _shown.Contains(b)) continue;
                Vec2 d = b.Position.ToVec2() - at;
                if (d.Length > range) continue;
                _shown.Add(b);
                n++;
                Sightings++;
                try { Campaign.Current.VisualTrackerManager.RegisterObject(b); } catch (Exception) { }
                string text = $"The patrol has seen {b.Name} {Bearing(d)}.";
                InformationManager.DisplayMessage(new InformationMessage(text));
                Last = text;
                Log.Info("ride along: " + text);
            }
            return n;
        }

        private static string Bearing(Vec2 d)
        {
            string[] eight = { "to the north", "to the north-east", "to the east", "to the south-east", "to the south", "to the south-west", "to the west", "to the north-west" };
            float deg = (float)(Math.Atan2(d.x, d.y) * 180.0 / Math.PI);
            if (deg < 0f) deg += 360f;
            return eight[(int)Math.Round(deg / 45f) % 8];
        }

        private void OnMapEventEnded(MapEvent e)
        {
            MobileParty p = _patrol;
            if (p == null || e == null || !e.IsPlayerMapEvent || e.WinningSide == BattleSideEnum.None || e.WinningSide != e.PlayerSide) return;
            if (!e.GetMapEventSide(e.PlayerSide).Parties.Any(x => x.Party?.MobileParty == p)) return;
            Hero lord = p.HomeSettlement?.Owner;
            if (lord != null && lord != Hero.MainHero && lord.IsAlive) ChangeRelationAction.ApplyPlayerRelation(lord, 2, false, true);
            Last = "you fought beside the patrol";
            Log.Info("ride along: the player fought beside " + p.Name);
        }

        private void End(bool thanked, string why)
        {
            MobileParty p = _patrol;
            _patrol = null;
            Last = why;
            if (thanked && p != null)
            {
                Hero lord = p.HomeSettlement?.Owner;
                if (lord != null && lord != Hero.MainHero && lord.IsAlive) ChangeRelationAction.ApplyPlayerRelation(lord, 2, false, true);
                GainRenownAction.Apply(Hero.MainHero, 1f, false);
                InformationManager.DisplayMessage(new InformationMessage($"{p.Name}'s rounds are done. They thank you for your company."));
            }
            else InformationManager.DisplayMessage(new InformationMessage($"You part from the patrol ({why})."));
            Log.Info($"ride along: over ({why})");
        }
    }
}
