using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    /// <summary>
    /// A raid on a camp, started the native way minus the troop screen (HIDEOUTS_GAMEPLAY 3.2): HideoutCampaignBehavior's
    /// own "troops chosen" step runs with the player's whole party (HideoutNative.StartRaid), its trims and padding are
    /// skipped and its mission opener held in place (HideoutPatches), so native does its own bookkeeping -- the
    /// cooldown, the encounter, StartBattle's HideoutEventComponent MapEvent. That battle is then fought in place by
    /// OpenWorldBattles like any battle of the player's: the camp's men adopted where they stand (HideoutPresence.TakeMen),
    /// the player's whole column, falls and the result through the MapEvent's origins, and native's aftermath (loot,
    /// renown, relations, the hideout cleared) through the encounter.
    /// <para>Not yet (later steps of the design): the boss walking out to a duel (the boss party fights with the rest),
    /// recalled clan parties, choke points, and the stealth sneak.</para>
    /// </summary>
    public sealed class HideoutRaid : MissionLogic
    {
        public static HideoutRaid Instance => Mission.Current?.GetMissionBehavior<HideoutRaid>();

        /// <summary>Between asking native to start the raid and its battle being up (the opener prefix reads it).</summary>
        public static bool Starting { get; private set; }

        /// <summary>A raid's battle is on (fought by OpenWorldBattles) or being started.</summary>
        public static bool Running => Starting || Instance?._camp != null;

        private HideoutPresence.Camp _camp;
        private HideoutDefence _defence;   // recalled parties and the posts (hideout_recall, hideout_posts)
        private MapEvent _event;
        private float _t, _since;
        private int _rosterBefore, _rosterAfter;

        // For tests and logs.
        public static int Raids { get; private set; }
        public static string LastStart { get; private set; }
        public static string LastEnd { get; private set; }
        public static int CampMenBefore { get; private set; }
        public static int CampMenAtStart { get; private set; }
        public static bool OpenerCaught { get; internal set; }
        public static bool TrimsSkipped { get; internal set; }
        public MapEvent Event => _event;
        public HideoutPresence.Camp Camp => _camp;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>The raid on a camp the player is visiting (the native encounter is on): true if native's battle started.</summary>
        public static bool Begin(HideoutPresence.Camp c, string why)
        {
            HideoutRaid self = Instance;
            if (self == null || Running || c == null) return false;
            if (MobileParty.MainParty.CurrentSettlement != c.Spot.Settlement)
            {
                Log.Info($"hideouts: raid on {c.Spot.Id} not started -- the player is not at the camp (in {MobileParty.MainParty.CurrentSettlement?.Name?.ToString() ?? "no settlement"})");
                return false;
            }
            // camp_waits_for_column: the camp's own causes wait for his column (HideoutPresence.Hold); his own acts and the tests' starts go at once.
            if (HideoutPresence.Instance?.HoldTurn(c, why) == true) return false;
            CampMenBefore =c.Spot.Settlement.Parties.Where(p => p.IsBandit).Sum(p => p.MemberRoster.TotalManCount);
            Starting = true;
            OpenerCaught = TrimsSkipped = false;
            bool ok;
            try
            {
                ok = HideoutNative.StartRaid(c.Spot.Settlement);
            }
            catch (Exception e)
            {
                Log.Info($"hideouts: native raid start failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                ok = false;
            }
            finally
            {
                Starting = false;
            }
            MapEvent ev = MobileParty.MainParty.MapEvent ?? PlayerEncounter.Battle;
            if (!ok || ev == null)
            {
                Log.Info($"hideouts: raid on {c.Spot.Id} ({why}) did not start a battle (opener caught {OpenerCaught})");
                return false;
            }
            self._camp = c;
            self._event = ev;
            try { self._defence = new HideoutDefence(c, ev); }
            catch (Exception e) { Log.Info($"hideouts: the defence could not be set: {e.GetType().Name}: {e.Message}"); }
            self._since = self._t;
            self._rosterBefore = CampMenBefore;
            CampMenAtStart = ev.DefenderSide.Parties.Sum(p => p.Party.MemberRoster.TotalManCount);
            Raids++;
            LastStart = $"{c.Spot.Id}: {why}; {ev.EventType} {ev.AttackerSide.Parties.Sum(p => p.Party.MemberRoster.TotalManCount)} against {CampMenAtStart} " +
                        $"(camp before {CampMenBefore}); component {ev.Component?.GetType().Name ?? "none"}; opener caught {OpenerCaught}, trims skipped {TrimsSkipped}";
            Log.Info($"hideouts: raid -- {LastStart}");
            InformationManager.DisplayMessage(new InformationMessage("To arms! The bandits come at you.", Colors.Yellow));
            return true;
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_camp == null) return;
            try
            {
                bool fighting = OpenWorldCampaignContext.InPlayerFight;
                _defence?.Tick(dt);
                if (_event.IsFinalized || (!fighting && _t - _since > 10f && MobileParty.MainParty.MapEvent != _event))
                {
                    _rosterAfter = _camp.Spot.Settlement.Parties.Where(p => p.IsBandit).Sum(p => p.MemberRoster.TotalManCount);
                    LastEnd = $"{_camp.Spot.Id}: winner {(_event.HasWinner ? _event.WinningSide.ToString() : "none")}, camp {_rosterBefore} -> {_rosterAfter} men, " +
                              $"infested {_camp.Spot.Hideout?.IsInfested}, spotted {_camp.Spot.Settlement.IsVisible}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}";
                    Log.Info($"hideouts: raid over -- {LastEnd}");
                    HideoutPresence.Instance?.RaidOver();
                    _camp = null;
                    _event = null;
                    _defence = null;
                }
            }
            catch (Exception e)
            {
                Log.Info($"hideouts: raid tick failed: {e.GetType().Name}: {e.Message}");
                _camp = null;
                _event = null;
            }
        }

        protected override void OnEndMission()
        {
            _camp = null;
            _event = null;
            Starting = false;
        }
    }
}
