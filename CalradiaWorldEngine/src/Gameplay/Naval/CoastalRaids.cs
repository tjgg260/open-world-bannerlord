using System;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Raids from the sea (battle_settings naval_coastal_raids). Aboard your own ship at sea within <see cref="Reach"/> m
    /// of a coastal village of a realm you are at war with (not already raided or being raided): "[F] Land a raiding party
    /// at {VILLAGE}". The ship runs in to the shore nearest the village (the water within <see cref="ShoreWater"/> m of dry
    /// ground on the way there) and the party goes ashore as from any shore (ShoreLaunch.GoAshore: the ship anchored there
    /// as the parked fleet, the men on the beach); from there the raid is the village's own -- walk in and raid it (the
    /// world's raids, VC2), then back to the boats.
    /// </summary>
    public class CoastalRaids : MissionLogic
    {
        public const float Reach = 700f, ShoreWater = 35f;
        private float _next;
        private string _shown;
        private Action _act;

        public static int Landings { get; private set; }
        public static string Last { get; private set; } = "";
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.NavalCoastalRaids || Campaign.Current == null) return;
            try
            {
                if (_act != null && Mission.InputManager != null && Mission.InputManager.IsGameKeyPressed(13) && Interaction.InteractionHub.Instance?.Focused == null &&
                    ShipBoardPrompt.Instance?.Current == null && NavalFlags.ClaimUseKey())
                {
                    Action a = _act;
                    _act = null;
                    _shown = null;
                    ShipBoardPrompt.Instance?.KeepHelm();
                    a();
                    return;
                }
                if (Mission.CurrentTime < _next) return;
                _next = Mission.CurrentTime + 1f;
                string text = Find(out Action act);
                _act = act;
                if (text != null && text != _shown) InformationManager.DisplayMessage(new InformationMessage($"[F] {text}", Colors.Yellow));
                _shown = text;
            }
            catch (Exception e)
            {
                Log.Info($"coastal raids: {e.GetType().Name}: {e.Message}");
                _next = Mission.CurrentTime + 10f;
            }
        }

        private string Find(out Action act)
        {
            act = null;
            Agent me = Mission.MainAgent;
            MobileParty mp = MobileParty.MainParty;
            if (me == null || !me.IsActive() || mp == null || !mp.IsCurrentlyAtSea || mp.IsInFerryState || NavalFight.Instance?.Active == true) return null;
            MissionShip ship = Mission.GetMissionBehavior<NavalShipsLogic>()?.AllShips.FirstOrDefault(s => !s.IsSinking && s.Team == Mission.PlayerTeam && s.GetIsAgentOnShip(me));
            if (ship == null) return null;
            Vec2 at = ship.GlobalFrame.origin.AsVec2;
            IFaction mine = mp.MapFaction;
            Settlement village = Settlement.All
                .Where(s => s.IsVillage && !s.IsUnderRaid && !s.IsRaided && s.MapFaction != null && mine != null && s.MapFaction.IsAtWarWith(mine))
                .Select(s => (s, d: (LivingWorld.MapToScene(s.Position.ToVec2()) - at).Length))
                .Where(x => x.d < Reach).OrderBy(x => x.d).Select(x => x.s).FirstOrDefault();
            if (village == null) return null;
            act = () => Land(ship, village);
            return $"Land a raiding party at {village.Name}";
        }

        private void Land(MissionShip ship, Settlement village)
        {
            Scene scene = Mission.Scene;
            Vec2 from = ship.GlobalFrame.origin.AsVec2;
            Vec2 to = LivingWorld.MapToScene(village.Position.ToVec2());
            Vec2 dir = (to - from).Normalized();
            // The last water on the way to the village, close to dry ground: where the ship runs in.
            Vec2 shore = Vec2.Invalid;
            float len = (to - from).Length;
            for (float r = 0f; r < len; r += 8f)
            {
                Vec2 p = from + dir * r;
                if (WorldWater.DepthAt(scene, p) > 2f) { shore = p; continue; }
                break;
            }
            if (!shore.IsValid) { Say($"No water to run in on toward {village.Name}."); return; }
            if (!NavalShore.FindLand(scene, shore, ShoreWater + 40f, out Vec3 land, out _)) { Say($"The shore toward {village.Name} is all rock and cliff; no beach to land on."); return; }
            MatrixFrame f = ship.GlobalFrame;
            Vec2 back = (shore - land.AsVec2).Normalized();
            Vec2 spot = land.AsVec2 + back * Math.Min(ShoreWater, Math.Max(15f, (shore - land.AsVec2).Length));
            f.origin = new Vec3(spot.x, spot.y, f.origin.z);
            // The ship in to the beach; the crew moves with her (the DLC's records), the player at the helm with us.
            Agent me = Mission.MainAgent;
            MatrixFrame before = ship.GlobalFrame;
            Vec3 local = me != null ? before.TransformToLocal(me.Position) : Vec3.Zero;
            NavalWorldLogic.Teleport(Mission.GetMissionBehavior<NavalShipsLogic>(), ship, f, false);
            if (me != null && me.IsActive()) me.TeleportToPosition(ship.GlobalFrame.TransformToParent(local) + new Vec3(0f, 0f, 0.2f));
            string why = "no ShoreLaunch";
            bool ok = ShoreLaunch.Instance != null && ShoreLaunch.Instance.GoAshore(false, out why);
            Landings += ok ? 1 : 0;
            Last = $"{(ok ? "landed" : "not landed")} for {village.Name}: {why}";
            Log.Info("coastal raids: " + Last);
            Say(ok ? $"Your men splash ashore below {village.Name}. Walk in and take what you can; the boats wait on the beach." : $"No landing: {why}.");
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
    }
}
