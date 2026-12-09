using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Raids
{
    /// <summary>
    /// The forced volunteers walk out and fall in (battle_settings raid_volunteers; VANILLA_COMPLETENESS VC2 "not done"). Native's "Force notables to give
    /// you recruits" ends in the party screen with the villagers as recruits (VillageHostileActionCampaignBehavior.village_force_volunteers_ended_successfully:
    /// ceil(hearth / 30) of the culture's basic troop); the world only had that screen. Now, when the party screen is closed and the main party has more
    /// men than when the forcing began, as many villagers (at most 12) step out of the village's homes out of sight, walk to the player and fall in behind
    /// him -- fading as they reach him, to be the column's men -- with a word. The forcing is seen from the hostile-action menus: any menu whose id starts with
    /// "force_volunteers" arms it for six minutes (the resisted forcing goes through a fight first), and the roster before is taken then.
    /// </summary>
    public class VolunteersFallIn : MissionLogic
    {
        public static VolunteersFallIn Instance => Mission.Current?.GetMissionBehavior<VolunteersFallIn>();
        public static bool Enabled => BattleSettings.RaidVolunteers;
        /// <summary>Tests: a show for this many men, from the visited village now.</summary>
        public static int TestMen;

        private float _t, _timer, _armedUntil, _show;
        private int _before = -1;
        private Settlement _village;
        private readonly List<Agent> _men = new List<Agent>();
        private float _since;

        public int Shows { get; private set; }
        public int Joined { get; private set; }
        public string State => _men.Count > 0 ? "walking" : _armedUntil > _t ? "armed" : "none";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            try { Update(); }
            catch (Exception e) { Log.Info($"raids: volunteers {e.GetType().Name}: {e.Message}"); _timer = 10f; }
        }

        protected override void OnEndMission()
        {
            foreach (Agent a in _men) { try { if (a.IsActive()) a.FadeOut(true, true); } catch (Exception) { } }
            _men.Clear();
            base.OnEndMission();
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            if (!Enabled || me == null || Campaign.Current == null) return;
            if (_men.Count > 0) { Walk(me); return; }
            Settlement here = Settlement.CurrentSettlement ?? TownLife.Inside;
            if (TestMen > 0 && here != null)
            {
                Begin(here, TestMen, me);
                TestMen = 0;
                return;
            }
            string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "";
            if (menu.StartsWith("force_volunteers") && here != null && here.IsVillage)
            {
                if (_armedUntil <= _t || _village != here) { _before = MobileParty.MainParty.MemberRoster.TotalManCount; _village = here; }
                _armedUntil = _t + 360f;
                return;
            }
            if (_armedUntil <= _t) { _before = -1; return; }
            // The party screen over (or never opened): more men than before the forcing.
            if (Game.Current.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.GameState.PartyState || Mission.Mode == MissionMode.Conversation) return;
            int now = MobileParty.MainParty.MemberRoster.TotalManCount;
            if (_before >= 0 && now > _before && _village != null)
            {
                int n = now - _before;
                _armedUntil = 0f;
                _before = -1;
                Begin(_village, n, me);
            }
        }

        private void Begin(Settlement village, int men, Agent me)
        {
            List<Spot> spots = TownLife.SpotsOf(Mission, village);
            if (spots == null || spots.Count == 0) { Log.Info($"raids: no spots in {village.Name} for the volunteers' walk"); return; }
            int n = Math.Min(12, men);
            for (int i = 0; i < n; i++)
            {
                // Out of a home nobody sees, the nearest to the player but not on top of him.
                Spot home = spots.Where(x => AlivePeople.Hidden(x.At) && (x.At - me.Position).Length > 12f).OrderBy(x => (x.At - me.Position).LengthSquared).Skip(i % 8).FirstOrDefault()
                            ?? spots.Where(x => (x.At - me.Position).Length > 8f).OrderBy(x => (x.At - me.Position).LengthSquared).Skip(i % 8).FirstOrDefault();
                if (home == null) continue;
                Agent a = AlivePeople.Spawn(Mission, village, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, home.At), (me.Position - home.At).AsVec2, true);
                if (a == null) continue;
                _men.Add(a);
                TownLife.GoTo(Mission, a, me.Position, 1.8f);
            }
            if (_men.Count == 0) return;
            _since = _t;
            Shows++;
            Log.Info($"raids: {_men.Count} of {men} volunteers of {village.Name} walk out to the player");
            InformationManager.DisplayMessage(new InformationMessage($"{men} men of {village.Name} come out of the houses, sullen, and fall in behind you."));
        }

        private void Walk(Agent me)
        {
            _men.RemoveAll(a => a == null || !a.IsActive());
            foreach (Agent a in _men.ToList())
            {
                float d = (a.Position.AsVec2 - me.Position.AsVec2).Length;
                if (d < 3.2f || _t - _since > 40f)
                {
                    a.FadeOut(false, true);   // (the column's man now)
                    _men.Remove(a);
                    Joined++;
                    continue;
                }
                if (_t >= _show) TownLife.GoTo(Mission, a, me.Position - (me.LookDirection * 2.5f), d > 20f ? 2.4f : 1.8f);
            }
            if (_t >= _show) _show = _t + 2f;
        }
    }
}
