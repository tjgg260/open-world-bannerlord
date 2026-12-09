using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.TournamentGames;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:things_contest" (alive_contests on, no wagers): a festival archery contest entered and shot, nothing
        /// forced. The stage: a tournament at the nearest town (native's calendar, as the old "contests" test makes one when there is
        /// none), noon. The ride in from 1.4 km at a canter until the herald is on the field; down, walked to him; "Put me down for
        /// the archery" in a real talk; ten real arrows flown at the butts (native flight and collision), every hit scored only by the
        /// target's own OnHitTakenWithImpact; the board read when the contest ends by itself. Asserts: the herald came by himself,
        /// the contest started from the talk, hits scored by impacts, the board and result, the player's weapons back; with
        /// alive_contests=0 the herald is gone.</summary>
        private IEnumerable<float> ThingsContest()
        {
            BattleSettings.Override("alive_contests", "1");
            BattleSettings.Override("alive_contests_bets", "0");
            Contests c = Contests.Instance;
            if (c == null) { Fail("Contests MISSING"); yield break; }
            GoHome();
            yield return 4f;
            Agent horse = _world.MainAgent?.MountAgent;
            Settlement town = StartTown();
            if (!town.Town.HasTournament)
            {
                TournamentGame game = Campaign.Current.Models.TournamentModel.CreateTournament(town.Town);
                Campaign.Current.TournamentManager.AddTournament(game);
            }
            Record($"  {town.Name} holds a tournament: {town.Town.HasTournament}");
            CampaignTicker.ForcedHour = 12f;

            // The ride in.
            Vec2 gate = LivingWorld.MapToScene(town.GatePosition.ToVec2()), centre = LivingWorld.MapToScene(town.Position.ToVec2());
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(gate + outward * 1400f));
            yield return 4f;
            foreach (float s in Glide(new List<Vec2> { gate + outward * 120f }, Canter, () => c.Herald != null, 200f)) yield return s;
            for (int i = 0; i < 10 && c.Herald == null; i++) yield return 1f;
            Check(c.Herald != null && c.Town == town, $"the herald on the field at {c.Town?.Name}, came by himself as the rider neared");
            if (c.Herald == null) yield break;
            foreach (float s in Glide(new List<Vec2> { c.FieldAt + outward * 8f }, Canter, () => false, 40f)) yield return s;
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            Vec2 by = c.Herald.Position.AsVec2 + (_world.MainAgent.Position.AsVec2 - c.Herald.Position.AsVec2).Normalized() * 1.5f;
            foreach (float s in Glide(new List<Vec2> { by }, 2f, () => false, 30f)) yield return s;
            yield return 1f;

            // Entered in a talk.
            var gear = new MissionEquipment();
            gear.FillFrom(_world.MainAgent.Equipment);
            var heard = new List<string>();
            foreach (float s in RealTalk(c.Herald, o => o.Id == "cwe_contest_archery", heard)) yield return s;
            for (int i = 0; i < 10 && c.Running != "archery"; i++) yield return 0.5f;
            Check(c.Running == "archery", $"the archery started from the talk ({string.Join(" / ", heard)})");
            if (c.Running != "archery") yield break;
            yield return 1.5f;

            // Ten arrows at the butts.
            IReadOnlyList<Vec3> butts = c.TargetCentres;
            ItemObject arrows = MBObjectManager.Instance.GetObject<ItemObject>("blunt_arrows") ?? MBObjectManager.Instance.GetObject<ItemObject>("default_arrows");
            if (butts.Count == 0 || arrows == null) { Fail($"nothing to shoot at ({butts.Count} butts, arrows {arrows?.StringId})"); yield break; }
            var rnd = new Random(7);
            int hits0 = c.ArcheryHits;
            // (Run 20261112_234423: arrows flown at the boards' feet, no hold-over, and the boards take no hit: 0 hits. Now at the
            // target's own centre, held over for the drop; alive_contests_pots gives targets that take a hit.)
            Record($"  alive_contests_pots {(BattleSettings.AliveContestsPots ? 1 : 0)} as launched: {(BattleSettings.AliveContestsPots ? "native's pots" : "the boards")}");
            Record($"  the butts: {c.TargetReport()}");
            Record($"  rays from the archer's eye (alive_contests_pot_centre {(BattleSettings.AliveContestsPotCentre ? 1 : 0)}): {c.AimReport(_world.MainAgent.GetEyeGlobalPosition())}");
            for (int shot = 0; shot < 10 && c.Running == "archery"; shot++)
            {
                Agent me = _world.MainAgent;
                if (me == null) break;
                Vec3 butt = butts[shot % butts.Count];
                Mission.Missile flying = ContestArrow(me, butt, rnd);
                foreach (float s in FollowArrow(flying, butt, $"arrow {shot + 1} at {(butt.AsVec2 - me.Position.AsVec2).Length:F0} m")) yield return s;
                yield return 1f;
            }
            Record($"  the butts after: {c.TargetReport()}");
            Record($"  hits {c.ArcheryHits - hits0} ({c.NativeHits} met by the arrow itself: alive_contests_pot_stationary {(BattleSettings.AliveContestsPotStationary ? 1 : 0)}; {c.PotsBroken} pots broken by the poll, {c.PathHits} by the arrows' own path: alive_contests_path_hits {(BattleSettings.AliveContestsPathHits ? 1 : 0)}), score {c.ArcheryScore}");
            for (int i = 0; i < 130 && c.Running == "archery"; i++) yield return 1f;
            Check(c.ArcheryHits > hits0, $"arrows struck the butts and were scored by their impacts: {c.ArcheryHits - hits0} hits, score {c.ArcheryScore}");
            Check(c.Running == null && c.ArcheryBoard.Count > 1 && c.LastResult.Length > 0, $"the contest ended by itself: {string.Join(", ", c.ArcheryBoard.Select(x => $"{x.Name} {x.Score}"))}; {c.LastResult}");
            Check(c.PlayerWeaponsRestored(gear), "the player's own weapons back");

            // The switch off: the herald goes.
            BattleSettings.Override("alive_contests", "0");
            for (int i = 0; i < 10 && c.Herald != null; i++) yield return 1f;
            Check(c.Herald == null, "with alive_contests=0 the herald is gone");
            BattleSettings.Override("alive_contests", "1");
            if (horse != null) foreach (float s in Remount(horse)) yield return s;
        }
    }
}
