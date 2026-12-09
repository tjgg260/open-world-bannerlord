using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// Cheaper distant soldiers by gameplay means (battle_ai_far; mega_battles.md: "AI tick at half rate", here with no
    /// engine change). Native's AI re-plans on four driven-property timers that AgentStatCalculateModel sets for every
    /// agent: AiCheckApplyMovementInterval (about 0.1 s), AiCheckCalculateMovementInterval (0.25-0.5 s),
    /// AiCheckDecideSimpleBehaviorInterval (about 3 s for an armed man) and AiCheckDoSimpleBehaviorInterval (about 2 s).
    /// In a mission with at least battle_ai_far_min_agents agents, an AI man farther than battle_ai_far_m metres from the
    /// camera gets them multiplied by battle_ai_far_factor (2: half-rate decisions), and loses it again inside
    /// battle_ai_near_m. Everyone still fights, at the same skill, swing speed and accuracy: a far man only re-plans his
    /// path and picks his simple behaviour half as often, where nobody sees the difference. Applied in the stats postfix
    /// (main thread); a crossing queues one stat refresh. Mounts keep native's (the rider's input drives them).
    /// </summary>
    public sealed partial class CombatMechanics
    {
        public static bool FarAIOn => BattleSettings.BattleAiFar;
        public int FarNow, FarSwitches;

        private Vec3 _farCam;
        private bool _farCamKnown, _farBig;
        private float _farLogAt;

        /// <summary>Once a tick: the camera and whether the mission is big enough.</summary>
        private void TickFarAI()
        {
            _farBig = FarAIOn && Mission.Agents.Count >= BattleSettings.BattleAiFarMinAgents;
            _farCamKnown = _farBig && BattleLod.CameraAt(out _farCam);
            if (_t >= _farLogAt && FarSwitches > 0)
            {
                _farLogAt = _t + 60f;
                Log.Info($"combat: far AI -- {FarNow} men re-plan at 1/{BattleSettings.BattleAiFarFactor:F1} rate ({Mission.Agents.Count} agents), {FarSwitches} switches so far");
            }
        }

        /// <summary>Per man, about once a second: far or near (with hysteresis); a change queues his stat refresh.</summary>
        private void StepFarAI(Agent a, State s)
        {
            if (_t < s.FarCheckAt) return;
            s.FarCheckAt = _t + 0.8f + (a.Index % 8) * 0.05f;   // (spread over the ticks)
            bool far = false;
            if (_farBig && _farCamKnown && a.IsAIControlled && a != Agent.Main && !a.IsPlayerControlled)
            {
                float d2 = a.Position.DistanceSquared(_farCam);
                float edge = s.Far ? BattleSettings.BattleAiNearM : BattleSettings.BattleAiFarM;
                far = d2 > edge * edge;
            }
            if (far == s.Far) return;
            s.Far = far;
            FarNow += far ? 1 : -1;
            FarSwitches++;
            Queue(a);
        }

        // combat_lasting_wounds_rare: formations whose captain is deaf (their men's stats read it).
        private readonly System.Collections.Generic.Dictionary<Formation, bool> _deafLed = new System.Collections.Generic.Dictionary<Formation, bool>();
        private float _deafCheckAt;

        /// <summary>Every 5 s: a formation whose captain turns out deaf (or no longer) has its men's stats refreshed.</summary>
        private void DeafCaptains()
        {
            if (!LastingWounds.RareOn || _t < _deafCheckAt) return;
            _deafCheckAt = _t + 5f;
            foreach (Team team in Mission.Teams)
            {
                foreach (Formation f in team.FormationsIncludingEmpty)
                {
                    if (f.CountOfUnits == 0) continue;
                    Agent cap = f.Captain;
                    Hero h = cap == null ? null : HeroOf(cap);
                    bool deaf = h != null && LastingWounds.Has(h, Wound.Deaf);
                    _deafLed.TryGetValue(f, out bool was);
                    if (deaf == was) continue;
                    _deafLed[f] = deaf;
                    f.ApplyActionOnEachUnit(x => { if (x != cap) Queue(x); });
                    if (deaf) Log.Info($"combat: {h.Name} leads {f.RepresentativeClass} deaf in one ear -- its men hear their orders late");
                }
            }
        }

        /// <summary>The stats postfix's part: a far man's AI timers stretched.</summary>
        private static void FarStats(State s, AgentDrivenProperties p)
        {
            if (!s.Far || !FarAIOn) return;
            float f = BattleSettings.BattleAiFarFactor;
            Scale(p, DrivenProperty.AiCheckApplyMovementInterval, f);
            Scale(p, DrivenProperty.AiCheckCalculateMovementInterval, f);
            Scale(p, DrivenProperty.AiCheckDecideSimpleBehaviorInterval, f);
            Scale(p, DrivenProperty.AiCheckDoSimpleBehaviorInterval, f);
        }
    }
}
