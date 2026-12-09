using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Weather
{
    /// <summary>
    /// Mud in the world (WISHLIST_WORLD 3, "mud in the world: agent speed"; battle_settings mud_world, needs weather_effects). The
    /// campaign's mud (<see cref="WeatherEffects.Mud"/>: light after light rain or snow, deep after heavy rain, a storm or a
    /// blizzard, lingering after, less on a road and in forest and steppe) slows the party on the map; here it slows the player's
    /// own stride by the same share: the mount if mounted, else the man (World/MountLimit, reason "mud": it multiplies with the
    /// road's cap and a blown horse's canter). Checked every half second.
    /// </summary>
    public class MudWorld : MissionLogic
    {
        private float _timer;
        private Agent _held;

        public static int Holds { get; private set; }
        public static string LastState { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            try
            {
                MobileParty main = MobileParty.MainParty;
                Agent me = Mission.MainAgent;
                bool on = BattleSettings.MudWorld && WeatherEffects.Enabled && Campaign.Current != null && main != null && me != null && me.IsActive()
                          && !Interiors.Interiors.IsInside && !main.IsCurrentlyAtSea
                          && main.CurrentSettlement == null                           // (a visit's streets: no mud)
                          && !Context.OpenWorldCampaignContext.InPlayerFight          // (a fight: the mud would slow the player alone)
                          && !(Naval.Portage.Instance?.Hauling ?? false);             // (Portage holds the stride itself)
                Agent target = on ? (me.MountAgent != null && me.MountAgent.IsActive() ? me.MountAgent : me) : null;
                if (_held != null && _held != target) { World.MountLimit.Clear(_held, "mud"); _held = null; }
                if (target == null) return;
                float penalty = Math.Max(WeatherEffects.MudPenalty(main), WeatherEffects.PassPenalty(main.Position.ToVec2()));   // (a snowed-in pass holds the stride like deep mud)
                if (penalty < 0.005f)
                {
                    if (_held != null) { World.MountLimit.Clear(_held, "mud"); _held = null; }
                    LastState = "dry";
                    return;
                }
                if (_held != target) Holds++;
                World.MountLimit.Set(target, "mud", 1f - penalty, true);
                _held = target;
                LastState = $"mud -{penalty:P0}";
            }
            catch (Exception e)
            {
                Log.Info($"weather: the mud hold failed: {e.GetType().Name}: {e.Message}");
                _timer = 10f;
            }
        }

        protected override void OnEndMission()
        {
            if (_held != null) World.MountLimit.Clear(_held, "mud");
            _held = null;
            base.OnEndMission();
        }
    }
}
