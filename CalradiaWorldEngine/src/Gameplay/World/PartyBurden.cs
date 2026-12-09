using System;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The party's burden on the player's own stride (party_burden; audit R77, E27). On the map the native speed model
    /// (DefaultPartySpeedCalculatingModel) slows a party for what it carries and who: wounded men past a quarter, prisoners,
    /// cargo (a little within capacity, much beyond: -0.4 x the excess share), the herd, men over the party's size limit,
    /// low morale and disorganization -- and its size. The player's agent moved at his own pace whatever the party was. Here
    /// his stride (the mount if mounted, else the man: World/MountLimit, reason "burden", multiplying with mud, the road's cap
    /// and a blown horse) follows that model: the party's base speed (CalculateBaseSpeed: no terrain, night or weather, which
    /// the world has of its own) against <see cref="RealTimePacing.ReferenceSpeed"/>, a healthy 100-man foot party, never above
    /// it -- a small or cavalry-led party is not made faster -- and never below <see cref="BattleSettings.PartyBurdenFloor"/>.
    /// A little of the shortfall (<see cref="Allowance"/>) is forgiven, so a party a few men past a hundred, or with a few
    /// wounded, is untouched; a laden train, a host of wounded and a column of prisoners walks at the pace it would on the
    /// map. Only the player's own speed: nothing here touches the AI parties' (another lane makes them able to catch him).
    /// Not in a settlement, a pocket, a fight, at sea, hauling a boat or marching in someone's army. Checked every half second.
    /// </summary>
    public class PartyBurden : MissionLogic
    {
        /// <summary>The share of the shortfall that is forgiven: a ratio of 0.97 or more is no burden.</summary>
        public const float Allowance = 0.03f;

        private float _timer;
        private Agent _held;
        private float _factor = 1f;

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
                bool on = BattleSettings.PartyBurden && Campaign.Current != null && main != null && me != null && me.IsActive()
                          && !Interiors.Interiors.IsInside && !main.IsCurrentlyAtSea
                          && main.CurrentSettlement == null                           // (a visit's streets: no burden)
                          && main.AttachedTo == null                                  // (an army's member keeps the army's pace: the campaign moves the party)
                          && !Context.OpenWorldCampaignContext.InPlayerFight          // (a fight: the burden would slow the player alone)
                          && !(Naval.Portage.Instance?.Hauling ?? false);             // (Portage holds the stride itself)
                Agent target = on ? (me.MountAgent != null && me.MountAgent.IsActive() ? me.MountAgent : me) : null;
                if (_held != null && _held != target) { Hold(_held, null); _held = null; }
                if (target == null) return;
                float factor = FactorOf(main);
                if (factor >= 1f)
                {
                    if (_held != null) { Hold(_held, null); _held = null; }
                    LastState = "unburdened";
                    return;
                }
                if (_held == target && Math.Abs(factor - _factor) < 0.01f) return;
                if (_held != target) Holds++;
                Hold(target, factor);
                _held = target;
                _factor = factor;
                LastState = $"burden -{1f - factor:P0}";
            }
            catch (Exception e)
            {
                Log.Info($"burden: the stride hold failed: {e.GetType().Name}: {e.Message}");
                _timer = 10f;
            }
        }

        /// <summary>The share of his own speed the party leaves the player: 1 = none taken.</summary>
        public static float FactorOf(MobileParty party)
        {
            float speed = Campaign.Current.Models.PartySpeedCalculatingModel.CalculateBaseSpeed(party).ResultNumber;
            float ratio = speed / RealTimePacing.ReferenceSpeed;
            float factor = Math.Max(BattleSettings.PartyBurdenFloor, Math.Min(1f, ratio + Allowance));
            if (Party.MarchPaces.On) factor = Math.Max(BattleSettings.PartyBurdenFloor, Party.MarchPaces.PlayerBurden(party, factor));   // (R-89: lifted at quick march, gone all-out)
            return (float)Math.Round(factor, 2);
        }

        private static void Hold(Agent a, float? factor)
        {
            if (factor.HasValue) World.MountLimit.Set(a, "burden", factor.Value, true);
            else World.MountLimit.Clear(a, "burden");
        }

        protected override void OnEndMission()
        {
            if (_held != null) World.MountLimit.Clear(_held, "burden");
            _held = null;
            base.OnEndMission();
        }
    }
}
