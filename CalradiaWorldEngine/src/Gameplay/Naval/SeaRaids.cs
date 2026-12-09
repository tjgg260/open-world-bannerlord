using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using NavalDLC.Missions.ShipInput;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// AI raids from the sea near the player (battle_settings naval_sea_raids). War Sails lets a party raid a village from
    /// the sea (NavalDLCRaidModel: the raid MapEvent with the raider still IsCurrentlyAtSea; its Mariner perks); the
    /// village side is VC2's (RaidPresence: looters house to house, fires by the hit points). Here, the sea side:
    /// <list type="bullet">
    /// <item>The raider's flagship anchored off the village's shore (NavalShore.FindWater from the village, the deep water
    /// nearest it), bow to the beach -- the mirror lets go of the party while its raid runs (NavalFlags.Claimed).</item>
    /// <item>When the raid ends the looters walk back down to the beach (RaidPresence reads NavalFlags.RaidBeaches), and the
    /// ship weighs anchor and sails off seaward; it goes once out of sight, and the mirror takes the party back.</item>
    /// </list>
    /// At most <see cref="MaxRaids"/> raids shown; one ship a second (a spawn frame each).
    /// </summary>
    public class SeaRaids : MissionLogic
    {
        public const float ShowRadius = 1500f, HideRadius = 2100f;
        public const int MaxRaids = 2;

        private sealed class Raid
        {
            public MapEvent Event;
            public MobileParty Party;
            public Settlement Village;
            public MissionShip Ship;
            public Vec2 Water, Seaward;
            public Vec3 Beach;
            public float EndedAt = -1f;
        }

        private static readonly Dictionary<MapEvent, Raid> Raids = new Dictionary<MapEvent, Raid>();
        private float _t, _next;
        private NavalShipsLogic _ships;

        public static int Shown { get; private set; }
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!BattleSettings.NavalSeaRaids || Campaign.Current == null || _t < _next) return;
            _next = _t + 1f;
            Agent me = Mission.MainAgent;
            if (me == null) return;
            _ships = _ships ?? Mission.GetMissionBehavior<NavalShipsLogic>();
            if (_ships == null) return;
            Vec2 here = me.Position.AsVec2;
            var live = new HashSet<MapEvent>(Campaign.Current.MapEventManager.MapEvents);
            foreach (Raid r in Raids.Values.ToList()) Follow(r, live, here);
            if (Raids.Count < MaxRaids) Find(live, here);
        }

        private void Find(HashSet<MapEvent> live, Vec2 here)
        {
            foreach (MapEvent ev in live)
            {
                if (Raids.ContainsKey(ev) || ev.IsFinalized || !ev.IsRaid || ev.IsPlayerMapEvent || ev.MapEventSettlement?.IsVillage != true) continue;
                MobileParty raider = ev.AttackerSide.LeaderParty?.MobileParty;
                if (raider == null || !raider.IsCurrentlyAtSea || raider.Ships.Count == 0) continue;
                Settlement v = ev.MapEventSettlement;
                Vec2 at = LivingWorld.MapToScene(v.Position.ToVec2());
                if ((at - here).Length > ShowRadius) continue;
                Show(ev, raider, v, at);
                return;   // one a second
            }
        }

        private void Show(MapEvent ev, MobileParty raider, Settlement v, Vec2 village)
        {
            var r = new Raid { Event = ev, Party = raider, Village = v };
            Raids[ev] = r;   // (also when no ship can be shown: not tried again)
            Scene scene = Mission.Scene;
            Vec2 from = raider.IsCurrentlyAtSea ? LivingWorld.MapToScene(raider.Position.ToVec2()) : village;
            if (!NavalShore.FindWater(scene, village, 900f, out NavalShore.Spot spot, out string why) &&
                !NavalShore.FindWater(scene, from, 900f, out spot, out why))
            {
                Log.Info($"sea raids: {raider.Name} raiding {v.Name} from the sea -- no water to anchor in ({why})");
                return;
            }
            r.Water = spot.Water;
            r.Seaward = spot.Seaward.IsNonZero() ? spot.Seaward : (spot.Water - village).Normalized();
            r.Beach = NavalShore.FindLand(scene, spot.Water, 150f, out Vec3 land, out _) ? land : Vec3.Invalid;
            if (r.Beach.IsValid) NavalFlags.RaidBeaches[ev] = r.Beach;   // RaidPresence: where the looters walk back to
            Ship flag = raider.Party.FlagShip ?? raider.Ships.FirstOrDefault();
            if (flag == null) return;
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = new Vec3(spot.Water.x, spot.Water.y, WorldWater.SurfaceAt(scene, spot.Water));
            Vec2 bow = -r.Seaward;
            f.rotation.f = new Vec3(bow.x, bow.y, 0f);
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            try
            {
                Team team = Mission.GetMissionBehavior<OpenWorldBattles>()?.NeutralTeam ?? Mission.PlayerTeam;
                NavalFlags.Claimed[raider] = "sea raid";
                r.Ship = NavalWorldLogic.Spawn(_ships, flag, f, team, true, out long ms);
                Shown++;
                Log.Info($"sea raids: {raider.Name} raiding {v.Name} from the sea -- {flag.Name} anchored off the beach ({ms} ms)");
            }
            catch (Exception e)
            {
                NavalFlags.Claimed.Remove(raider);
                Log.Info($"sea raids: {raider.Name}'s ship not shown: {e.GetType().Name}: {e.Message}");
            }
        }

        private void Follow(Raid r, HashSet<MapEvent> live, Vec2 here)
        {
            bool over = !live.Contains(r.Event) || r.Event.IsFinalized;
            if (r.Ship == null)
            {
                if (over) { Raids.Remove(r.Event); NavalFlags.RaidBeaches.Remove(r.Event); }
                return;
            }
            Vec2 at = r.Ship.GlobalFrame.origin.AsVec2;
            if (!over && (at - here).Length < HideRadius) return;   // anchored while the raid runs
            if (r.EndedAt < 0f)
            {
                r.EndedAt = _t;
                try
                {
                    // The raid over: anchor up, sails full, out to sea (ahead of where the party heads, if it is at sea).
                    r.Ship.SetAnchor(false, false);
                    r.Ship.SetCustomSailSetting(true, SailInput.Full);
                    Vec2 aim = r.Water + r.Seaward * 900f;
                    if (r.Party.IsActive && r.Party.IsCurrentlyAtSea) aim = LivingWorld.MapToScene(r.Party.TargetPosition.ToVec2());
                    if (r.Ship.IsAIControlled) r.Ship.AIController.SetTargetPosition(in aim);
                }
                catch (Exception e) { Log.Info($"sea raids: {r.Party.Name}'s ship could not sail off: {e.GetType().Name}: {e.Message}"); }
                Log.Info($"sea raids: {r.Party.Name}'s raid on {r.Village.Name} over; the ship sails off");
            }
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            bool gone = (at - here).Length > HideRadius || (pp != null && pp.Hidden(r.Ship.GlobalFrame.origin) && _t - r.EndedAt > 20f) || _t - r.EndedAt > 150f;
            if (!gone) return;
            try { _ships.RemoveShip(r.Ship); } catch (Exception e) { Log.Info("sea raids: remove failed: " + e.Message); }
            NavalFlags.Claimed.Remove(r.Party);
            NavalFlags.RaidBeaches.Remove(r.Event);
            Raids.Remove(r.Event);
        }

        protected override void OnEndMission()
        {
            foreach (Raid r in Raids.Values) NavalFlags.Claimed.Remove(r.Party);
            Raids.Clear();
            NavalFlags.RaidBeaches.Clear();
        }
    }
}
