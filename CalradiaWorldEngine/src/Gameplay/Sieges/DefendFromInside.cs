using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using CampaignSettlement = TaleWorlds.CampaignSystem.Settlements.Settlement;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Defending a besieged town from inside (siege_defend_from_inside; VISION "Later: defending from inside"). On the map
    /// the player waiting in a besieged town meets the enemy's assault through the settlement's encounter: native's menus
    /// offer to join the defence, and the defence opens the siege mission with isPlayerAttacker false -- which
    /// <see cref="CampaignAssault"/> already fights in place, the player placed with the defenders. In the open world
    /// nothing brought the player to that encounter (JoinBattle leaves siege assaults out; only SiegeCampaignTest's
    /// "defend" called it). Here, twice a second: a settlement whose walls an enemy storms (its party's MapEvent a siege
    /// assault the player is not in), the player inside its walls or within <see cref="Near"/> of its centre, and the
    /// player not at war with the defenders. Its siege layer loads ahead (<see cref="Wanted"/>, read by CampaignAssault's
    /// preload), and the player is asked once per assault whether to join; yes opens native's settlement encounter
    /// (EncounterManager.StartSettlementEncounter), whose menus lead to the in-place defence.
    /// </summary>
    public sealed class DefendFromInside : MissionLogic
    {
        private const float Near = 450f;
        private float _timer;
        private readonly HashSet<MapEvent> _asked = new HashSet<MapEvent>();

        /// <summary>The settlement whose defence the player may join now, for the layer's preload (null: none).</summary>
        public static CampaignSettlement Wanted { get; private set; }

        public override void OnMissionTick(float dt)
        {
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            Wanted = null;
            if (!BattleSettings.SiegeDefendFromInside || Campaign.Current == null) return;
            try { Scan(); }
            catch (Exception e)
            {
                Log.Info($"siege defence: {e.GetType().Name}: {e.Message}");
                _timer = 10f;
            }
        }

        private void Scan()
        {
            Agent me = Mission.MainAgent;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (me == null || !me.IsActive() || loader == null) return;
            CampaignSettlement best = null;
            float bestD = float.MaxValue;
            foreach (CampaignSettlement s in CampaignSettlement.All)
            {
                if (s == null || !s.IsUnderSiege || !s.IsFortification || !Friendly(s)) continue;
                Vec2 c = loader.Centre(s.StringId);
                if (!c.IsValid) continue;
                float d = (c - me.Position.AsVec2).Length;
                bool inside = MobileParty.MainParty.CurrentSettlement == s;
                if ((inside || d < Near) && d < bestD)
                {
                    best = s;
                    bestD = d;
                }
            }
            if (best == null) return;
            Wanted = best;
            MapEvent ev = best.Party?.MapEvent;
            if (ev == null || !ev.IsSiegeAssault || ev.IsFinalized || ev.IsPlayerMapEvent || _asked.Contains(ev)) return;
            if (PlayerEncounter.Current != null || MobileParty.MainParty.MapEvent != null || Context.OpenWorldCampaignContext.InPlayerFight || SiegeModule.FightRunning) return;
            _asked.Add(ev);
            string besieger = ev.AttackerSide?.LeaderParty?.Name?.ToString() ?? "The enemy";
            Log.Info($"siege defence: {besieger} storms {best.Name} ({best.StringId}) with {ev.AttackerSide?.TroopCount} men; the player {bestD:F0} m from its centre -- asked to join the defence");
            InformationManager.ShowInquiry(new InquiryData(
                new TextObject("{=!}The walls are stormed").ToString(),
                new TextObject("{=!}{BESIEGER} is storming the walls of {TOWN}. Will you join the defence?")
                    .SetTextVariable("BESIEGER", besieger).SetTextVariable("TOWN", best.Name).ToString(),
                true, true,
                new TextObject("{=!}To the walls").ToString(), new TextObject("{=!}Stay out of it").ToString(),
                () => Join(best, ev), () => Log.Info($"siege defence: the player stays out of {best.StringId}'s defence")));
        }

        /// <summary>Not at war with the settlement's side, and the settlement not one the player besieges.</summary>
        private static bool Friendly(CampaignSettlement s)
        {
            IFaction mine = MobileParty.MainParty?.MapFaction;
            if (mine == null || s.MapFaction == null || mine.IsAtWarWith(s.MapFaction)) return false;
            return s.SiegeEvent?.BesiegerCamp?.LeaderParty != MobileParty.MainParty;
        }

        private static void Join(CampaignSettlement s, MapEvent ev)
        {
            try
            {
                if (ev.IsFinalized || s.Party?.MapEvent != ev || PlayerEncounter.Current != null || MobileParty.MainParty.MapEvent != null)
                {
                    Log.Info($"siege defence: {s.StringId}'s assault is over or the player is busy -- nothing to join");
                    return;
                }
                if (Interiors.Interiors.IsInside) Interiors.Interiors.Exit();
                EncounterManager.StartSettlementEncounter(MobileParty.MainParty, s);
                Log.Info($"siege defence: the player joins {s.Name}'s defence -- native's encounter menu ({Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            }
            catch (Exception e)
            {
                Log.Info($"siege defence: joining {s?.StringId}'s defence failed: {e.GetType().Name}: {e.Message}");
            }
        }

        protected override void OnEndMission()
        {
            Wanted = null;
            _asked.Clear();
        }
    }
}
