using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// Rank rotation (switch combat_rank_rotation; needs combat_stamina): in a ranked infantry formation (a line or a
    /// shield wall of 12 men or more), a front-rank man out of wind (under 30 %) changes places with the freshest man
    /// behind him in his file (over 70 %), with native's Formation.SwitchUnitLocations, which walks both to their new
    /// slots. A tired line relieves itself, so fewer of its men are at the front at once and every man still fights.
    /// At most 3 changes a formation every 2 s, none for a man within 20 s of his last change, none mid-swing.
    /// </summary>
    public sealed partial class CombatMechanics
    {
        public static bool RotationOn => BattleSettings.CombatRankRotation && StaminaOn;
        public int Rotations;
        private float _rotateAt;
        private readonly Dictionary<Agent, float> _rotatedAt = new Dictionary<Agent, float>();
        private readonly Dictionary<int, (Agent Front, float FrontWind, Agent Fresh, float FreshWind)> _files = new Dictionary<int, (Agent, float, Agent, float)>();

        /// <summary>A man's wind as a share of his top (1 when not tracked).</summary>
        internal float WindShare(Agent a) => a != null && _states.TryGetValue(a, out State s) && s.Max > 0f ? s.Stamina / s.Max : 1f;

        private void TickRotation()
        {
            if (!RotationOn || _t < _rotateAt) return;
            _rotateAt = _t + 2f;
            foreach (Team team in Mission.Teams)
            {
                foreach (Formation f in team.FormationsIncludingEmpty)
                {
                    if (f.CountOfUnits < 12) continue;
                    ArrangementOrder.ArrangementOrderEnum arr = f.ArrangementOrder.OrderEnum;
                    if (arr != ArrangementOrder.ArrangementOrderEnum.Line && arr != ArrangementOrder.ArrangementOrderEnum.ShieldWall) continue;
                    if (f.QuerySystem.IsCavalryFormation || f.QuerySystem.IsRangedCavalryFormation) continue;
                    RotateFormation(f);
                }
            }
            if (_rotatedAt.Count > 2000) _rotatedAt.Clear();
        }

        private void RotateFormation(Formation f)
        {
            // Per file: its front-rank man (rank 0) and the freshest man behind him.
            _files.Clear();
            f.ApplyActionOnEachUnit(a =>
            {
                if (a == null || !a.IsActive() || !a.IsAIControlled || a.HasMount) return;
                var unit = (IFormationUnit)a;
                int file = unit.FormationFileIndex, rank = unit.FormationRankIndex;
                if (file < 0 || rank < 0) return;
                float wind = WindShare(a);
                _files.TryGetValue(file, out var e);
                if (rank == 0) { e.Front = a; e.FrontWind = wind; }
                else if (e.Fresh == null || wind > e.FreshWind) { e.Fresh = a; e.FreshWind = wind; }
                _files[file] = e;
            });
            int done = 0;
            foreach (var e in _files.Values)
            {
                if (done >= 3) break;
                if (e.Front == null || e.Fresh == null || e.FrontWind >= 0.3f || e.FreshWind <= 0.7f) continue;
                if (Recently(e.Front) || Recently(e.Fresh)) continue;
                Agent.ActionStage stage = e.Front.GetCurrentActionStage(1);
                if (stage == Agent.ActionStage.AttackRelease || stage == Agent.ActionStage.AttackReady || stage == Agent.ActionStage.AttackQuickReady) continue;
                try
                {
                    f.SwitchUnitLocations(e.Front, e.Fresh);
                    _rotatedAt[e.Front] = _t;
                    _rotatedAt[e.Fresh] = _t;
                    Rotations++;
                    done++;
                }
                catch (Exception ex)
                {
                    if (_failures++ < 5) Log.Info($"combat: rank rotation failed: {ex.GetType().Name}: {ex.Message}");
                    return;
                }
            }
        }

        private bool Recently(Agent a) => _rotatedAt.TryGetValue(a, out float at) && _t - at < 20f;
    }
}
