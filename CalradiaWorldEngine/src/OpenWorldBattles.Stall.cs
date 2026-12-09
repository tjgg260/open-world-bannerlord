using System.Runtime.CompilerServices;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    public partial class OpenWorldBattles
    {
        /// <summary>battle_stall_watch (1; log only): a fight that has stood still says so, loud, with where each side is and what it is after.</summary>
        private sealed class StallClocks
        {
            public readonly Gameplay.Logic.StallClock Fight = new Gameplay.Logic.StallClock();
            public readonly Gameplay.Logic.StallClock Attackers = new Gameplay.Logic.StallClock();
            public readonly Gameplay.Logic.StallClock Defenders = new Gameplay.Logic.StallClock();
        }

        private readonly ConditionalWeakTable<Battle, StallClocks> _stalls = new ConditionalWeakTable<Battle, StallClocks>();

        /// <summary>Twice a second in the player's fight (UpdatePlayerFight): nobody fallen or fled for 30 s while both sides have men, or a side's reserve
        /// not moving for 30 s while it has room to stand a man. vc8 run 20261126_205141: a raid on hideout_forest_15 ran 300 s, 42 against 26, nobody fell, and
        /// the log had no line on it until the test gave up -- the brief took it for a stalled reserve, but every one of the 26 stood; what each side was doing,
        /// no line said. Ints only on the tick; the report (Engagement) is built only when a line is due.</summary>
        private void StallWatch(Battle b)
        {
            if (b.Opening > 0) return;
            StallClocks s = _stalls.GetValue(b, _ => new StallClocks());
            int attackers = Standing(b, BattleSideEnum.Attacker) + b.Reserve[BattleSideEnum.Attacker].Count;
            int defenders = Standing(b, BattleSideEnum.Defender) + b.Reserve[BattleSideEnum.Defender].Count;
            if (s.Fight.Tick(_t, b.Killed + b.Wounded + b.Fled, attackers > 0 && defenders > 0))
            {
                Log.Info($"battles: STALL -- {(b.PlayerFight ? "your fight" : "a fight")} {Names(b, BattleSideEnum.Attacker)} vs {Names(b, BattleSideEnum.Defender)}: nobody has fallen or fled for {s.Fight.For(_t):F0} s " +
                         $"(killed {b.Killed}, wounded {b.Wounded}, fled {b.Fled}); standing {Standing(b, BattleSideEnum.Attacker)} / {Standing(b, BattleSideEnum.Defender)}, " +
                         $"reserve {b.Reserve[BattleSideEnum.Attacker].Count} / {b.Reserve[BattleSideEnum.Defender].Count}, fight time {b.FightTime:F0} s; {Engagement(b)}");
            }
            ReserveStall(b, BattleSideEnum.Attacker, s.Attackers);
            ReserveStall(b, BattleSideEnum.Defender, s.Defenders);
        }

        /// <summary>Tests: the player's side in his fight, but him (the column's men once the battle has taken them from PartyPresence).</summary>
        public System.Collections.Generic.List<Agent> PlayerFightFriends()
        {
            var list = new System.Collections.Generic.List<Agent>();
            Agent me = Mission.MainAgent;
            foreach (Battle b in _battles.Values)
            {
                if (!b.PlayerFight) continue;
                foreach (Fighter f in b.Fighters)
                    if (f.Side == b.Event.PlayerSide && f.Agent != null && f.Agent != me && f.Agent.IsActive()) list.Add(f.Agent);
            }
            return list;
        }

        private void ReserveStall(Battle b, BattleSideEnum side, Gameplay.Logic.StallClock clock)
        {
            int waiting = b.Reserve[side].Count;
            if (!clock.Tick(_t, waiting, waiting > 0 && Standing(b, side) < PlayerFightMaxPerSide)) return;
            Log.Info($"battles: STALL -- the {side} reserve has not moved for {clock.For(_t):F0} s: {waiting} waiting, {Standing(b, side)} standing of {PlayerFightMaxPerSide}; " +
                     $"no ground until {b.NoGroundUntil[side]:F0} s (fight time {b.FightTime:F0} s), misses {b.Misses[side]}, turns {b.Turn[side]}, circles {b.Circles[side]}; " +
                     $"{Mission.AllAgents.Count} agents of {AgentCap} ({CapReserve} kept free); a panel {(b.PanelHow ?? "none")}");
        }
    }
}
