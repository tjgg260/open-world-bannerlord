using System.Collections.Generic;
using System.Diagnostics;
using CalradiaWorldEngine.Gameplay.Aftermath;
using CalradiaWorldEngine.Gameplay.Camp;
using CalradiaWorldEngine.Gameplay.WarMarks;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:aftermath_pb (R-143; not play:aftermath, the old fights' aftermath word, tools/design/AFTERMATH.md; needs the PB companion staged: tools/assets/pb/stage_pb.ps1):
        /// <list type="number">
        /// <item>pb_assets and the five R-143 switches on for the run;</item>
        /// <item>play:warmarks as it is (its raid and battle are forced, as before), with R-143's checks: carcasses in the
        /// ruins, sacks by the heaps, the pieces the ground refused, memory a piece;</item>
        /// <item>an unforced census: four minutes of the world going on round the player at home, then the medic
        /// tents pitched, the wounded laid, the wagons made and shown (at most four) -- recorded, not forced: camps come in
        /// the evening and wagons with lords who took prisoners, so a zero is a finding to read, not a fail.</item>
        /// </list>
        /// </summary>
        private IEnumerable<float> AftermathTest()
        {
            const float CensusSeconds = 240f;
            foreach (string k in new[] { "pb_assets", "aftermath_loot_sacks", "aftermath_livestock", "aftermath_clear_ground", "camp_medic_tent", "party_prison_wagon" })
                BattleSettings.Override(k, "1");
            Check(_world.GetMissionBehavior<PrisonWagons>() != null, "R-143: the prison wagons' logic is in the world");
            long mem0 = Process.GetCurrentProcess().PrivateMemorySize64;
            foreach (float w in WarMarksTest()) yield return w;
            Record($"  R-143 after the war marks: {VillageScars.CarcassesLaid} carcasses, {BattleSites.SacksLaid} sacks laid, {BattleSites.PiecesRefused} site pieces refused, {AftermathGround.Refused} ground refusals");
            foreach (float w in Settle()) yield return w;
            GoHome();
            int tents0 = AiCamps.MedicTents, laid0 = AiCamps.WoundedLaid, wagons0 = PrisonWagons.Spawned;
            int most = 0;
            for (float t = 0f; t < CensusSeconds; t += 5f)
            {
                yield return 5f;
                PrisonWagons pw = PrisonWagons.Instance;
                if (pw != null && pw.Shown > most) most = pw.Shown;
            }
            Check(most <= AftermathRules.MaxWagons, $"R-143 census over {CensusSeconds:F0} s: at most {most} wagons shown at once (cap {AftermathRules.MaxWagons})");
            Record($"  R-143 census: {AiCamps.MedicTents - tents0} medic tents pitched, {AiCamps.WoundedLaid - laid0} wounded laid, {PrisonWagons.Spawned - wagons0} wagons made; " +
                   $"private memory {mem0 / 1048576} -> {Process.GetCurrentProcess().PrivateMemorySize64 / 1048576} MB over the word");
        }
    }
}
