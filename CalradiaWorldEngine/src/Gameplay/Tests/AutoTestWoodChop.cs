using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Camp;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:things_woodchop" (R-137; alive_woodchop pinned on for the word): the chopping block start to finish, unforced.
        /// A ride at a canter at the nearest village this scene holds, from 380 m out: the block is laid unseen on the way in (it must
        /// already stand when he gets there). Down, walked to it at a walk, told of it; "Split firewood" through its prompt (the hub);
        /// a short first go ended by the use key; a second go, hands off: the native lumberjack loop must play on the player, and its blows come as the clip runs. Six
        /// bundles: four paid by the village, two carried for the camp, then the arms are spent and a second try is refused. The use
        /// key on a first short go stands him up (it ends the go). A camp made out in the fields burns the carried wood (morale, a heap by the
        /// fire); striking the camp takes the heap. A ride 1 km off takes the village's block away (unseen). Shots with "thingshots":
        /// woodchop_block (eye height, 6 m) and woodchop_chopping.
        /// Asserts: placed before reached, told, the loop on the player, blows with sound and chips, 4 bundles paid (2-5 denars each),
        /// 2 carried, spent, the refusal, got up by the key, camp morale and heap, the heap gone, the block gone far off, no step forced.</summary>
        private IEnumerable<float> ThingsWoodchop()
        {
            Pin("alive_woodchop", TurnOn("alive_woodchop"));   // (things_woodchop_off holds it off: no block, every check after fails)
            Pin("alive_chop_hand_blows", TurnOn("alive_chop_hand_blows"));   // (blows from the hand's downswings: vc13 counted one a pass of the ~80 s clip)
            WoodChop w = WoodChop.Instance;
            InteractionHub hub = InteractionHub.Instance;
            if (w == null || hub == null) { Fail("a system is missing (WoodChop or the interaction hub)"); yield break; }
            CampaignTicker.ForcedHour = 10f;
            SimInput sim = SimInput.Install();
            sim.Gamepad = false;
            sim.KeyboardMouse = true;
            InputKey use = Bound(Combat, 13, false);
            GoHome();
            yield return 4f;
            Agent horse = _world.MainAgent?.MountAgent;

            // The nearest village the scene holds (setting the stage: the ride in is the player's).
            Func<Vec2, bool> holds = SceneHolds();
            Vec2 here = _world.MainAgent.Position.AsVec2;
            Settlement village = Settlement.All.Where(s => s.IsVillage && holds(LivingWorld.MapToScene(s.Position.ToVec2())))
                .OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - here).LengthSquared).FirstOrDefault();
            if (village == null) { Fail("no village inside this scene"); yield break; }
            Vec2 centre = LivingWorld.MapToScene(village.Position.ToVec2());
            Record($"  the village: {village.Name} ({village.StringId}) at ({centre.x:F0},{centre.y:F0}), hearth {village.Village?.Hearth:F0}");
            Vec2 from = centre + new Vec2(1f, 0.3f).Normalized() * 380f;
            _world.MainAgent.TeleportToPosition(Ground(from));
            yield return 4f;
            int placed0 = w.Placed;
            Func<WoodChop.Block> mine = () => w.Blocks.FirstOrDefault(b => b.Key == village.StringId);
            float placedAt = -1f;
            foreach (float s in Glide(new List<Vec2> { centre + (from - centre).Normalized() * 60f }, Canter, () => { if (placedAt < 0f && mine() != null) placedAt = (_world.MainAgent.Position.AsVec2 - centre).Length; return false; }, 80f)) yield return s;
            WoodChop.Block block = mine();
            Check(block != null && w.Placed > placed0, $"the village's block laid on the ride in, unseen, {placedAt:F0} m from the centre ({w.Placed - placed0} placed)");
            if (block == null) { Record("  (no spot: see the log's \"woodchop: ... no clear, level spot\" line)"); CampaignTicker.ForcedHour = -1f; yield break; }

            // Down, and up to it at a walk. (The count is read before the walk: he is told on the way in, within 25 m; vc12 run
            // 20261130_071909 read it after the walk and missed the telling made during it.)
            int told0 = w.Told;
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            Vec2 front = block.At.AsVec2 - (block.Log != null ? (block.Log.GlobalPosition.AsVec2 - block.At.AsVec2).Normalized() : new Vec2(1f, 0f)) * 6f;
            foreach (float s in Glide(new List<Vec2> { front }, 2f, () => false, 40f)) yield return s;
            for (int i = 0; i < 6 && w.Told == told0; i++) yield return 0.5f;
            Check(w.Told > told0, $"told of the block on foot ({w.Told - told0}; the director may hold it back after another meeting: {MeetingDirector.Instance?.LastTold})");
            foreach (float s in ThingsShots.Take("woodchop_block", block.At.AsVec2, Record)) yield return s;
            Check(block.Log != null && block.Heap != null, $"the log and the heap stand by it (log {block.Log != null}, heap {block.Heap != null})");
            if (block.Log != null)
            {
                float ground = _world.Scene.GetTerrainHeight(block.Log.GlobalPosition.AsVec2, true);
                Check(Math.Abs(block.Log.GlobalPosition.z - ground) < 0.15f, $"the log sits on the ground (z {block.Log.GlobalPosition.z:F2}, terrain {ground:F2})");
            }
            foreach (float s in Glide(new List<Vec2> { block.At.AsVec2 + (front - block.At.AsVec2).Normalized() * 1.2f }, 1.5f, () => false, 10f)) yield return s;
            yield return 1f;

            // A first go, and the use key stands him up again (as getting up from native's points does).
            string prompt = hub.Prompt(block.Use);
            Check(prompt != null && hub.TryInteract(block.Use) && w.Active, $"chopping through its prompt: {prompt}");
            yield return 5f;
            sim.Press(use, 2);
            for (int i = 0; i < 10 && w.Active; i++) yield return 0.5f;
            Check(!w.Active && w.LastStop == "got up", $"the use key ends the go: \"{w.LastStop}\" ({w.TotalBlows} blows by then)");
            foreach (float s in Glide(new List<Vec2> { block.At.AsVec2 + (front - block.At.AsVec2).Normalized() * 1.2f }, 1.5f, () => false, 6f)) yield return s;
            yield return 1f;

            // The full go: through the prompt again, then hands off.
            int gold0 = Hero.MainHero.Gold, blows0 = w.TotalBlows, bundles0 = w.TotalBundles, sounds0 = w.Sounds, bursts0 = w.Bursts, carried0 = w.Carried;
            float ath0 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Athletics);
            Check(hub.TryInteract(block.Use) && w.Active, "a second go through the prompt");
            float chopped = 0f;
            bool shot = false;
            for (int i = 0; i < 4800 && w.Active; i++)   // (8 min at most: six bundles of ten blows)
            {
                yield return 0.1f;
                chopped += 0.1f;
                if (!shot && chopped > 6f) { shot = true; foreach (float s in ThingsShots.Take("woodchop_chopping", null, Record)) yield return s; }
            }
            Check(w.LoopOnPlayer == true, $"the native lumberjack loop plays on the player ({w.LoopReport})");
            int blows = w.TotalBlows - blows0, bundles = w.TotalBundles - bundles0, paid = Hero.MainHero.Gold - gold0;
            float perBlow = blows > 0 ? chopped / blows : 0f;
            Check(blows >= WoodChopRules.BlowsPerBundle && w.Sounds - sounds0 >= blows && w.Bursts - bursts0 >= blows,
                  $"blows as the clip runs: {blows} in {chopped:F0} s ({perBlow:F2} s a blow), {w.Sounds - sounds0} sounds, {w.Bursts - bursts0} chip bursts");
            // (< 9 s: native's lumberjack clip swings every ~6.5 s with its rests, hand-counted on vc15 run 20261202_090545: 60 in ~420 s)
            Check(perBlow > 0.6f && perBlow < 9f, $"a blow every {perBlow:F2} s (a swing, not a stutter or a stall; alive_woodchop_hit_at {BattleSettings.AliveWoodchopHitAt:F2})");
            int pay = WoodChopRules.Pay(village.Village?.Hearth ?? 0f);
            Check(bundles == WoodChopRules.SessionCap && w.LastStop == "spent", $"one go is six bundles, then the arms are spent: {bundles} bundles, stopped \"{w.LastStop}\"");
            Check(paid == WoodChopRules.VillagePaysPerDay * pay, $"the village paid four bundles at {pay} denars: gold {gold0} -> {Hero.MainHero.Gold} ({paid})");
            Check(w.Carried - carried0 == 2, $"the two past the village's fill carried for the camp: {w.Carried} carried (\"{w.LastBundle}\")");
            Check(Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Athletics) > ath0, $"Athletics xp {ath0:F0} -> {Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Athletics):F0}");
            yield return 2f;
            Check(!hub.TryInteract(block.Use) && !w.Active, "spent: a second go is refused (\"Your arms are spent\")");

            // A camp out in the fields burns the carried wood.
            Vec2? field = FindSpot(centre, 3000f, p => VillageFar(p, 600f) && holds(p));
            if (field == null) Fail("no open ground 600 m from a village for the camp");
            else
            {
                _world.MainAgent.TeleportToPosition(Ground(field.Value));
                yield return 6f;
                PlayerCamp camp = PlayerCamp.Instance;
                float morale0 = MobileParty.MainParty.RecentEventsMorale;
                int burnt0 = w.CampBurnt, carried = w.Carried;
                string refused = CampRest.TryRest();
                yield return 5f;
                Check(refused == null && camp != null && camp.Pitched, $"camp made: {refused ?? "rest started"} ({camp?.LastLayout})");
                Check(w.CampBurnt - burnt0 == carried && w.Carried == 0 && w.CampHeap, $"the carried wood ({carried}) burnt in the camp, its heap by the fire ({w.CampHeap})");
                Check(MobileParty.MainParty.RecentEventsMorale - morale0 >= WoodChopRules.CampMorale(carried) - 0.01f, $"camp morale {morale0:F1} -> {MobileParty.MainParty.RecentEventsMorale:F1} (+{WoodChopRules.CampMorale(carried)} for the wood)");
                CampRest.BreakCamp("You break camp (test).");
                yield return 4f;
                Check(!w.CampHeap, "camp struck: the wood heap goes with it");
            }

            // Far off, the village's block goes (unseen).
            int removed0 = w.Removed;
            _world.MainAgent.TeleportToPosition(Ground(centre + (from - centre).Normalized() * 1000f));
            for (int i = 0; i < 20 && mine() != null; i++) yield return 1f;
            Check(mine() == null && w.Removed > removed0, $"1 km off, the village's block taken away ({w.Removed - removed0} removed)");
            foreach (float s in Remount(horse)) yield return s;
            CampaignTicker.ForcedHour = -1f;
        }
    }
}
