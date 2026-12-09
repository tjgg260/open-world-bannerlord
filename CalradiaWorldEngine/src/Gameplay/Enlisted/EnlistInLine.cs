using System;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Enlisted
{
    /// <summary>
    /// R-112 slice A part 3, the soldier in the line (tools/design/ENLISTED.md 3.2). While the player serves, <see cref="Party.PartyOrders"/> hands
    /// the tick here instead of making him general of his team: PartyOrders puts the player in command of every formation of his side, which for
    /// a man in a lord's army would be the lord's whole army (decision D3: no orders as a recruit). A soldier is given no role and no formation
    /// of his own; he is made a member of the formation of his kind among the army's men and the AI keeps commanding all of them.
    /// </summary>
    internal static class EnlistInLine
    {
        private static Agent _agent;
        private static bool _inFight;
        private static int _lastJoin;
        /// <summary>What the last join did, for the test words.</summary>
        public static string LastJoin = "";
        public static int Joins;
        /// <summary>The main-thread cost of <see cref="Holds"/> while serving (the PartyOrders hook and the mission-tick fight check), in Stopwatch ticks.</summary>
        public static long CostTicks, CostWorst;
        public static int CostCalls;

        /// <summary>"N calls, mean X ms, worst Y ms" of the hook; the mean per call is the per-frame cost (one call a mission tick).</summary>
        public static string Cost(out double meanMs)
        {
            double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            meanMs = CostCalls == 0 ? 0.0 : CostTicks * f / CostCalls;
            return $"{CostCalls} calls, mean {meanMs:F4} ms, worst {CostWorst * f:F3} ms";
        }

        /// <summary>PartyOrders, each tick with the player's team and agent: true while he serves (his party's orders are then not his to give).</summary>
        public static bool Holds(Team team, Agent me)
        {
            // compat_serveassoldier: SaS serves him, not our Enlist; he is in the lord's fight all the same, and nobody else starts his encounter.
            if (Compat.ServeAsSoldierCompat.StandsDown && !EnlistBehavior.Serving) EnlistBehavior.Instance?.FightTick(true);
            if (!EnlistBehavior.Serving && !Compat.SasRole.CommonSoldier) { _agent = null; _inFight = false; return false; }   // (Serve as Soldier's common soldier is held in the line too: battle_mod_sas_role)
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();   // (what this costs a frame while enlisted: the test word reports it)
            // (Out of a fight the player's team holds only him: no formation has men. Run 20261116_185325 joined at the oath, "formation none (0 men)".
            // So the join is made again when a fight begins, and every second while he is in one without a formation.)
            EnlistBehavior.Instance?.FightTick(true);   // (the army's fight: the mission tick is the one surely called in the world)
            bool fight = OpenWorldCampaignContext.InPlayerFight;
            if (_agent != me || (fight && !_inFight) || (fight && me.Formation == null && Environment.TickCount - _lastJoin > 1000))
            {
                _agent = me;
                _inFight = fight;
                _lastJoin = Environment.TickCount;
                Join(team, me);
            }
            else if (!fight) _inFight = false;
            long d = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            CostTicks += d;
            CostCalls++;
            if (d > CostWorst) CostWorst = d;
            return true;
        }

        private static void Join(Team team, Agent me)
        {
            try
            {
                team.SetPlayerRole(false, false);
                foreach (Formation f in team.FormationsIncludingEmpty) if (f.PlayerOwner == me) f.PlayerOwner = null;
                Formation mine = Pick(team, Hero.MainHero?.CharacterObject);
                if (mine != null && me.Formation != mine) me.Formation = mine;
                Joins++;
                LastJoin = $"{team.Side}s, no role, formation {(mine != null ? mine.FormationIndex.ToString() : "none")} ({(mine != null ? mine.CountOfUnits : 0)} men)";
                Log.Info("enlist: in the line -- " + LastJoin);
            }
            catch (Exception e)
            {
                Log.Info($"enlist: joining the line failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The formation of the soldier's kind that has men in it (his own kind first, then infantry, archers, cavalry, the rest).</summary>
        private static Formation Pick(Team team, CharacterObject me)
        {
            FormationClass own = me == null ? FormationClass.Infantry : me.IsMounted ? (me.IsRanged ? FormationClass.HorseArcher : FormationClass.Cavalry) : me.IsRanged ? FormationClass.Ranged : FormationClass.Infantry;
            FormationClass[] order = { own, FormationClass.Infantry, FormationClass.Ranged, FormationClass.Cavalry, FormationClass.HorseArcher, FormationClass.Skirmisher };
            foreach (FormationClass c in order)
            {
                Formation f = team.GetFormation(c);
                if (f != null && f.CountOfUnits > 0) return f;
            }
            return null;
        }
    }
}
