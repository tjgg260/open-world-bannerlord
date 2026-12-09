using System;
using System.Linq;
using HarmonyLib;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Embark anywhere (wishlist; tools/re/NAVAL_WISHLIST.md 2): the party's ships launched from any shore with deep
    /// water, and the party put ashore anywhere from its ship. Behind battle_settings.txt embark_anywhere=1.
    /// Our player is not path-moving on the map (LivingWorld writes MainParty.Position), so none of War Sails' own
    /// shore checks (CheckTransitionParallel, CanPlayerNavigateToPosition) stand in the way; the native pieces are
    /// called as they are:
    /// <list type="bullet">
    /// <item><b>Ctrl+B ashore</b>, with deep water within <see cref="Reach"/> m (NavalShore: physical depth, the
    /// campaign's naval faces). The ships come as War Sails times an embarking away from port: at once with the fleet
    /// anchored near (under 10 map units), else after GetTransitionTimeForEmbarking (the fleet comes round,
    /// pow(d, 0.95)/35 h, 48 h with no anchor; capped by embark_fleet_hours_max). Hauled ships (Portage) are at hand.
    /// Then the flagship is a live ship at the shore, heading out, and the party boards it (NavalBoarding.BoardAt:
    /// the hero at the helm, a deck crew from the roster, MainParty.SetSailAtPosition).</item>
    /// <item><b>Ctrl+B at sea</b>, with dry ground within reach of the ship: ashore (NavalBoarding.GoAshore,
    /// MobileParty.DisembarkToPosition). The fleet stays anchored there as natively (Anchor.Position at the ship,
    /// the last disembark position ashore), and the ship stays in the world, anchored, while the player is within
    /// <see cref="ParkedShowRadius"/> m; it is shown again when they come back. Ctrl+B by it boards it at once.</item>
    /// <item><b>Ctrl+G</b> (portage on): at sea, ashore hauling the ships; ashore by the parked ship, start hauling it;
    /// hauling at a shore, set the ships in the water there, anchored.</item>
    /// </list>
    /// </summary>
    public class ShoreLaunch : MissionLogic
    {
        public static float Reach = 40f, LandReach = 70f, ParkedShowRadius = 1500f, WaitRadius = 80f, DockRadius = 350f;

        public static ShoreLaunch Instance => Mission.Current?.GetMissionBehavior<ShoreLaunch>();

        private float _t, _next;
        private bool _shoreHint, _landHint;
        private NavalShore.Spot _waitSpot;
        private CampaignTime _waitUntil = CampaignTime.Never;
        private MissionShip _parked;

        public bool Waiting => _waitUntil != CampaignTime.Never;
        public float WaitHours { get; private set; }
        public MissionShip Parked => _parked != null && !_parked.IsSinking ? _parked : null;
        public MissionShip Boarded { get; private set; }
        public int Launches { get; private set; }
        public int Landings { get; private set; }
        public string LastReport { get; private set; } = "";

        private static bool On => BattleSettings.EmbarkAnywhere || BattleSettings.Portage;

        // ---------------------------------------------------------------- tests of where we are

        /// <summary>The party can put to sea here: ashore, ships in hand or at an anchorage, nothing else going on, deep
        /// water within reach.</summary>
        public bool CanLaunchHere(out NavalShore.Spot spot, out string why)
        {
            spot = default;
            why = "";
            Agent me = Mission.MainAgent;
            MobileParty party = MobileParty.MainParty;
            if (!On) { why = "embarking anywhere is off"; return false; }
            if (me == null || !me.IsActive()) { why = "no player"; return false; }
            if (party.IsCurrentlyAtSea) { why = "already at sea"; return false; }
            if (party.Ships.Count == 0) { why = "the party has no ships"; return false; }
            if (!BattleSettings.EmbarkAnywhere && !PortageBehavior.Hauling && Parked == null) { why = "embarking anywhere is off (only hauled ships)"; return false; }
            if (Busy(out why)) return false;
            return NavalShore.FindWater(Mission.Scene, me.Position.AsVec2, Reach, out spot, out why);
        }

        /// <summary>The party can go ashore here: at sea, on a ship, dry ground within reach.</summary>
        public bool CanLandHere(out MissionShip ship, out Vec3 land, out CampaignVec2 landMap, out string why)
        {
            ship = null;
            land = Vec3.Invalid;
            landMap = CampaignVec2.Invalid;
            why = "";
            Agent me = Mission.MainAgent;
            if (!On) { why = "embarking anywhere is off"; return false; }
            if (me == null || !me.IsActive()) { why = "no player"; return false; }
            if (!MobileParty.MainParty.IsCurrentlyAtSea) { why = "not at sea"; return false; }
            if (MobileParty.MainParty.IsInFerryState) { why = "you are a passenger on the ferry"; return false; }
            if (Busy(out why)) return false;
            ship = Mission.GetMissionBehavior<NavalShipsLogic>()?.AllShips.FirstOrDefault(s => !s.IsSinking && s.GetIsAgentOnShip(me));
            if (ship == null) { why = "not aboard a ship"; return false; }
            if (!NavalShore.FindLand(Mission.Scene, me.Position.AsVec2, LandReach, out land, out landMap)) { why = $"no dry ground within {LandReach:F0} m"; return false; }
            if (!Helpers.NavigationHelper.IsPositionValidForNavigationType(landMap, MobileParty.NavigationType.Default)) { why = "the campaign map has water there"; return false; }
            return true;
        }

        private bool Busy(out string why)
        {
            why = "";
            if (MobileParty.MainParty.CurrentSettlement != null) why = "in a settlement";
            else if (PlayerEncounter.Current != null) why = "in an encounter";
            else if (Campaign.Current.ConversationManager?.IsConversationInProgress == true) why = "talking";
            else if (Context.OpenWorldCampaignContext.InPlayerFight) why = "fighting";
            else if (Waiting) why = "the fleet is coming round";
            return why.Length > 0;
        }

        // ---------------------------------------------------------------- launching

        /// <summary>Ctrl+B ashore.</summary>
        public bool Launch(out string report)
        {
            if (!CanLaunchHere(out NavalShore.Spot spot, out report)) return false;
            Ship flag = PartyBase.MainParty.FlagShip ?? MobileParty.MainParty.Ships.First();
            Agent me = Mission.MainAgent;
            // The party's own ship left at this shore: aboard at once.
            MissionShip parked = Parked;
            if (parked != null && (parked.GlobalFrame.origin.AsVec2 - me.Position.AsVec2).Length < WaitRadius)
            {
                _parked = null;
                if (!NavalShore.NavalAt(parked.GlobalFrame.origin.AsVec2, out CampaignVec2 map)) map = spot.Map;
                Boarded = NavalBoarding.BoardLive(parked, map, "the ship left at this shore", out report);
                return Done(report);
            }
            // Hauled ships: into the water here.
            if (PortageBehavior.Hauling)
            {
                Portage.Instance?.SetDown();
                return Board(flag, spot, "hauled into the water", out report);
            }
            float hours = Math.Min(FleetHours(spot.Map), Math.Max(0f, BattleSettings.EmbarkFleetHoursMax));
            if (hours < 0.05f) return Board(flag, spot, "the fleet at hand", out report);
            _waitSpot = spot;
            WaitHours = hours;
            _waitUntil = CampaignTime.HoursFromNow(hours);
            report = $"the fleet is coming round from {(MobileParty.MainParty.Anchor.IsValid ? MobileParty.MainParty.Anchor.Name?.ToString() ?? "its anchorage" : "wherever it lies")}: about {hours:F0} h";
            LastReport = report;
            Say($"Your fleet is coming round to this shore (about {Math.Max(1f, hours):F0} hours). Stay near the water.");
            Log.Info("shore launch: " + report);
            return true;
        }

        private bool Board(Ship flag, NavalShore.Spot spot, string how, out string report)
        {
            try
            {
                Boarded = NavalBoarding.BoardAt(flag, NavalShore.FrameAt(Mission.Scene, spot), spot.Map, out report);
                report = $"{how}: {report}; {spot.Distance:F0} m from the player, {spot.Depth:F1} m deep";
                return Done(report);
            }
            catch (Exception e)
            {
                report = $"launching failed: {e.GetType().Name}: {e.Message}";
                Log.Info($"shore launch: {report}\n{e.StackTrace}");
                return false;
            }
        }

        private bool Done(string report)
        {
            Launches++;
            LastReport = report;
            _shoreHint = false;
            Log.Info("shore launch: " + report);
            return true;
        }

        /// <summary>War Sails' embarking time for a party away from port (NavalDLCPartyTransitionModel reads
        /// EndPositionForNavigationTransition, set here for the question only).</summary>
        public static float FleetHours(CampaignVec2 end)
        {
            MobileParty party = MobileParty.MainParty;
            var prop = AccessTools.Property(typeof(MobileParty), nameof(MobileParty.EndPositionForNavigationTransition));
            CampaignVec2 before = party.EndPositionForNavigationTransition;
            try
            {
                prop?.SetValue(party, end);
                return (float)Campaign.Current.Models.PartyTransitionModel.GetTransitionTimeForEmbarking(party).ToHours;
            }
            catch (Exception e)
            {
                Log.Info("shore launch: the embarking time could not be asked: " + e.Message);
                return party.Anchor.IsValid ? 12f : 48f;
            }
            finally
            {
                prop?.SetValue(party, before);
            }
        }

        // ---------------------------------------------------------------- going ashore

        /// <summary>Ctrl+B (or Ctrl+G, hauling) at sea.</summary>
        public bool GoAshore(bool haul, out string report)
        {
            if (!CanLandHere(out MissionShip ship, out Vec3 land, out CampaignVec2 landMap, out report)) return false;
            if (haul && !Portage.CanHaul(out report)) return false;
            if (!haul && !BattleSettings.EmbarkAnywhere) { report = "embarking anywhere is off (only hauling ashore)"; return false; }
            Vec2 shipAt = ship.GlobalFrame.origin.AsVec2;
            int below = NavalBoarding.GoAshore(ship, land, landMap);
            MobileParty party = MobileParty.MainParty;
            var ships = Mission.GetMissionBehavior<NavalShipsLogic>();
            Settlement port = haul ? null : PortHere(land.AsVec2);
            if (port != null)
            {
                // As a native arrival by sea (EnterSettlementAction): the fleet docked at the port, moored at its berth, there
                // for its menu (repair, manage, set sail).
                ships.RemoveShip(ship);
                party.Anchor.Settlement = port;
                NavalPortStreamer.Instance?.Refresh(port);
                report = $"ashore at the port of {port.Name}, {(land.AsVec2 - shipAt).Length:F0} m from the ship, {below} men off the deck; the fleet docked there (anchor at the port {party.Anchor.IsAtSettlement(port)})";
            }
            else if (haul)
            {
                ships.RemoveShip(ship);
                Portage.Instance.StartHauling(shipAt, (land.AsVec2 - shipAt).Normalized(), out string hauled);
                report = $"ashore {(land.AsVec2 - shipAt).Length:F0} m from the ship, {below} men off the deck; {hauled}";
            }
            else
            {
                // As War Sails lands a party away from port: the fleet anchored where it is, the way back aboard ashore.
                ship.SetAnchor(true, true);
                _parked = ship;
                if (NavalShore.NavalAt(shipAt, out CampaignVec2 anchor)) party.Anchor.Position = anchor;
                party.Anchor.SetLastUsedDisembarkPosition(landMap);
                report = $"ashore {(land.AsVec2 - shipAt).Length:F0} m from the ship, {below} men off the deck; the fleet anchored there " +
                         $"(anchor {(party.Anchor.IsValid ? "set" : "NOT set")})";
            }
            Landings++;
            Boarded = null;
            LastReport = report;
            _landHint = false;
            Log.Info("shore launch: " + report);
            return true;
        }

        /// <summary>The port whose quay is near this landing, if the fleet can lie there (not an enemy's, not besieged).</summary>
        private static Settlement PortHere(Vec2 land)
        {
            if (!BattleSettings.NavalDockAtPort) return null;
            IFaction mine = MobileParty.MainParty.MapFaction;
            return Settlement.All.Where(s => s.HasPort && !s.IsUnderSiege && s.MapFaction != null && !s.MapFaction.IsAtWarWith(mine))
                .Select(s => (s, d: (PortQuays.Quay(s) - land).Length)).Where(x => x.d < DockRadius).OrderBy(x => x.d).Select(x => x.s).FirstOrDefault();
        }

        /// <summary>Ctrl+G ashore: start hauling the ship left at this shore, or set hauled ships in the water here.</summary>
        public bool Haul(out string report)
        {
            Agent me = Mission.MainAgent;
            report = "";
            if (me == null) return false;
            if (PortageBehavior.Hauling)
            {
                if (!NavalShore.FindWater(Mission.Scene, me.Position.AsVec2, Reach, out NavalShore.Spot spot, out report)) return false;
                Portage.Instance?.SetDown();
                Ship flag = PartyBase.MainParty.FlagShip ?? MobileParty.MainParty.Ships.First();
                var ships = Mission.GetMissionBehavior<NavalShipsLogic>();
                _parked = NavalWorldLogic.Spawn(ships, flag, NavalShore.FrameAt(Mission.Scene, spot), Mission.PlayerTeam, true, out long ms);
                MobileParty.MainParty.Anchor.Position = spot.Map;
                MobileParty.MainParty.Anchor.SetLastUsedDisembarkPosition(new CampaignVec2(LivingWorld.SceneToMap(me.Position.AsVec2), true));
                report = $"the ships set in the water and anchored here ({ms} ms)";
            }
            else
            {
                MissionShip parked = Parked;
                if (parked == null || (parked.GlobalFrame.origin.AsVec2 - me.Position.AsVec2).Length > WaitRadius) { report = "no ship of yours at this shore"; return false; }
                if (!Portage.CanHaul(out report)) return false;
                Vec2 at = parked.GlobalFrame.origin.AsVec2;
                Mission.GetMissionBehavior<NavalShipsLogic>().RemoveShip(parked);
                _parked = null;
                Portage.Instance.StartHauling(at, (me.Position.AsVec2 - at).Normalized(), out report);
            }
            LastReport = report;
            Log.Info("shore launch: " + report);
            return true;
        }

        // ---------------------------------------------------------------- tick

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!On || Campaign.Current == null) return;
            try
            {
                Keys();
                if (_t < _next) return;
                _next = _t + 1f;
                Wait();
                Hints();
                KeepParked();
            }
            catch (Exception e)
            {
                Log.Info($"shore launch: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _next = _t + 5f;
            }
        }

        private void Keys()
        {
            if (Mission.MainAgent == null || Mission.Mode == MissionMode.Conversation) return;
            bool ctrl = Input.IsKeyDown(InputKey.LeftControl) || Input.IsKeyDown(InputKey.RightControl);
            if (!ctrl) return;
            string report;
            if (Input.IsKeyPressed(InputKey.B))
            {
                bool ok = MobileParty.MainParty.IsCurrentlyAtSea ? GoAshore(false, out report) : Launch(out report);
                if (!ok) Say(Capital(report) + ".");
            }
            else if (Input.IsKeyPressed(InputKey.G) && BattleSettings.Portage)
            {
                bool ok = MobileParty.MainParty.IsCurrentlyAtSea ? GoAshore(true, out report) : Haul(out report);
                if (!ok) Say(Capital(report) + ".");
            }
        }

        /// <summary>The fleet coming round: aboard when it is here, called off if the player leaves the shore.</summary>
        private void Wait()
        {
            if (!Waiting) return;
            Agent me = Mission.MainAgent;
            bool away = me == null || (me.Position.AsVec2 - _waitSpot.Water).Length > WaitRadius + Reach || MobileParty.MainParty.CurrentSettlement != null || PlayerEncounter.Current != null;
            if (away)
            {
                _waitUntil = CampaignTime.Never;
                Say("You left the shore: your fleet turns back to its anchorage.");
                Log.Info("shore launch: the fleet's coming round called off");
                return;
            }
            if (!_waitUntil.IsPast) return;
            _waitUntil = CampaignTime.Never;
            Ship flag = PartyBase.MainParty.FlagShip ?? MobileParty.MainParty.Ships.FirstOrDefault();
            if (flag == null) return;
            Say("Your fleet has come round.");
            Board(flag, _waitSpot, $"the fleet came round ({WaitHours:F1} h)", out _);
        }

        private void Hints()
        {
            if (MobileParty.MainParty.IsInFerryState) return;
            if (MobileParty.MainParty.IsCurrentlyAtSea)
            {
                _shoreHint = false;
                bool can = CanLandHere(out _, out _, out _, out _);
                if (can && !_landHint)
                {
                    Settlement port = PortHere(Mission.MainAgent.Position.AsVec2);
                    Say((port != null ? $"The port of {port.Name}: Ctrl+B docks and goes ashore" : "Dry ground within reach: Ctrl+B goes ashore") + (BattleSettings.Portage && Portage.CanHaul(out _) ? ", Ctrl+G goes ashore hauling the ships." : "."));
                }
                _landHint = can;
            }
            else if (MobileParty.MainParty.Ships.Count > 0)
            {
                _landHint = false;
                bool can = CanLaunchHere(out _, out _);
                if (can && !_shoreHint)
                    Say(PortageBehavior.Hauling ? "Deep water: Ctrl+B launches the hauled ships, Ctrl+G leaves them anchored here."
                        : Parked != null && (Parked.GlobalFrame.origin.AsVec2 - Mission.MainAgent.Position.AsVec2).Length < WaitRadius ? "Your ship: Ctrl+B goes aboard" + (BattleSettings.Portage ? ", Ctrl+G hauls it overland." : ".")
                        : "Deep water: Ctrl+B calls your ships to this shore.");
                _shoreHint = can;
            }
        }

        /// <summary>The fleet anchored at a shore (not a port) is in the world while the player is near it.</summary>
        private void KeepParked()
        {
            Agent me = Mission.MainAgent;
            if (me == null) return;
            var ships = Mission.GetMissionBehavior<NavalShipsLogic>();
            AnchorPoint anchor = MobileParty.MainParty.Anchor;
            MissionShip parked = Parked;
            if (parked != null)
            {
                bool gone = !anchor.IsValid || MobileParty.MainParty.IsCurrentlyAtSea || (parked.GlobalFrame.origin.AsVec2 - me.Position.AsVec2).Length > ParkedShowRadius;
                if (gone && parked != Boarded)
                {
                    try { ships.RemoveShip(parked); } catch (Exception e) { Log.Info("shore launch: removing the parked ship failed: " + e.Message); }
                    _parked = null;
                }
                return;
            }
            if (!BattleSettings.EmbarkAnywhere || !anchor.IsValid || anchor.IsAnchoredAtSettlement || anchor.IsMovingToPoint || MobileParty.MainParty.IsCurrentlyAtSea || PortageBehavior.Hauling) return;
            Vec2 at = LivingWorld.MapToScene(anchor.Position.ToVec2());
            if ((at - me.Position.AsVec2).Length > ParkedShowRadius * 0.9f) return;
            Ship flag = PartyBase.MainParty.FlagShip ?? MobileParty.MainParty.Ships.FirstOrDefault();
            if (flag == null) return;
            Scene scene = Mission.Scene;
            if (WorldWater.SeaLevelAt(scene, at) - scene.GetTerrainHeight(at, true) < 1.5f) return;
            Vec2 land = LivingWorld.MapToScene(anchor.GetInteractionPosition(MobileParty.MainParty).IsValid() ? anchor.GetInteractionPosition(MobileParty.MainParty).ToVec2() : anchor.Position.ToVec2());
            Vec2 seaward = (at - land).Normalized();
            var spot = new NavalShore.Spot { Water = at, Seaward = seaward.IsNonZero() ? seaward : new Vec2(1f, 0f), Map = anchor.Position };
            _parked = NavalWorldLogic.Spawn(ships, flag, NavalShore.FrameAt(scene, spot), Mission.PlayerTeam, true, out long ms);
            Log.Info($"shore launch: the fleet anchored at ({at.x:F0},{at.y:F0}) shown ({ms} ms)");
        }

        protected override void OnEndMission()
        {
            _parked = null;
            Boarded = null;
            _waitUntil = CampaignTime.Never;
        }

        private static string Capital(string s) => string.IsNullOrEmpty(s) ? "Not here" : char.ToUpper(s[0]) + s.Substring(1);

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
    }
}
