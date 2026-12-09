using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Save;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Patches;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:fell_tree" (R-137; tree_felling pinned on): a cell tree felled start to finish, unforced, and kept felled.
        /// TREE_FELLING_STUDY.md's six questions in one load:
        /// 1. Find: the cell trees in, the nearest to the start; how many stand within 30 m of the roads near the start (risk 1: the
        ///    painter trees by the lanes cannot be counted from C#, so this is the cell share's floor); a ray at the trunk (risk 6:
        ///    do cell trees collide?).
        /// 2. Chop: on foot facing it, "Fell the tree" through the hub's prompt, then hands off: the native axe loop on the player (risk
        ///    2), blows as the clip runs.
        /// 3. Fell: the record out of its cell, the copy falling, the frames (the fell's own ms and the worst fall tick). Shots with
        ///    "thingshots": fell_before (eye height, 8 m), fell_after (2 s after the landing).
        /// 4. Stump: stands, on the ground (risk 4: the worst frame of the fell).
        /// 5. Stream out and back: 1.5 km off until the cell is out, back until it is in: the tree still gone, the stump back (laid
        ///    out of sight: he comes back facing away).
        /// 6. Save and reload: the felled list comes back, the tree still gone.
        /// PASS: gone after the stream-back and the reload, no fell frame over 100 ms, the stump on the ground, no step forced.</summary>
        private IEnumerable<float> FellTree()
        {
            Pin("tree_felling", TurnOn("tree_felling"));   // (fell_tree_off holds it off: no prompt, every check after the find fails)
            Pin("alive_chop_hand_blows", TurnOn("alive_chop_hand_blows"));   // (blows from the hand's downswings: vc13 run 20261130_223601 landed 1 in 120 s)
            Pin("flora_bodies_trees", TurnOn("flora_bodies_trees"));   // (R4a: the managers' cell trees take trunk bodies; risk 6 below)
            Felling fe = Felling.Instance;
            InteractionHub hub = InteractionHub.Instance;
            NativeSettlementLoader loader = NativeSettlementLoader.CurrentLoader;
            if (fe == null || hub == null || loader == null) { Fail("a system is missing (Felling, the hub or the loader)"); yield break; }
            CampaignTicker.ForcedHour = 11f;
            GoHome();
            yield return 6f;
            Agent horse = _world.MainAgent?.MountAgent;
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;

            // 1. Find.
            Vec2 here = _world.MainAgent.Position.AsVec2;
            int total = loader.CellTreesIn, within = loader.CellTreesWithin(here, 100f, out CellTree tree);
            Record($"  cell trees in: {total}; within 100 m of the start: {within}; flora_cells_trees_native {BattleSettings.FloraCellsTreesNative}");
            List<Vec2> road = TownRoads(3000f);
            int laneCell = 0, samples = 0;
            for (int i = 0; i + 1 < road.Count; i++)
            {
                Vec2 a = road[i], b = road[i + 1];
                float len = (b - a).Length;
                for (float d = 0f; d < len; d += 60f) { samples++; laneCell += loader.CellTreesWithin(a + (b - a).Normalized() * d, 30f, out _); }
            }
            Record($"  risk 1: {laneCell} cell trees within 30 m of {samples} road points over {road.Count} road nodes near the start (painter trees there: not countable from C#)");
            if (tree.Cell == null) { Fail($"no cell tree in at all ({total}): this world has no --flora-trees-native trees here"); CampaignTicker.ForcedHour = -1f; yield break; }
            Vec3 baseAt = tree.Base;
            Record($"  the tree: a {tree.Kind} in {tree.Cell} at ({baseAt.x:F1},{baseAt.y:F1},{baseAt.z:F1}), {(baseAt.AsVec2 - here).Length:F0} m from the start");
            // Stage: on foot 8 m from it on open ground (the nearest free side), facing it.
            Vec2 side = (here - baseAt.AsVec2).Length > 0.5f ? (here - baseAt.AsVec2).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(baseAt.AsVec2 + side * 8f));
            yield return 3f;
            _world.MainAgent.LookDirection = new Vec3(-side.x, -side.y, 0f);
            yield return 1f;
            foreach (float s in ThingsShots.Take("fell_before", baseAt.AsVec2, Record)) yield return s;
            Vec3 eye = _world.MainAgent.Position + new Vec3(0f, 0f, 1.0f);
            Vec3 trunk = baseAt + new Vec3(0f, 0f, 1.0f);
            bool hit = _world.Scene.RayCastForClosestEntityOrTerrain(eye, trunk + (trunk - eye).NormalizedCopy() * 1.5f, out float hitAt, out WeakGameEntity hitE, 0.05f, BodyFlags.None);
            float toTrunk = (trunk - eye).Length;
            bool collides = hit && Math.Abs(hitAt - toTrunk) < 1.2f;
            string ray = $"a ray at the trunk from {toTrunk:F1} m: {(hit ? $"hit at {hitAt:F1} m ({(hitE.IsValid ? hitE.Name : "terrain")})" : "nothing")}";
            if (BattleSettings.FloraBodiesTrees) Check(collides, $"risk 6: the standing trunk has a body ({ray}; flora_bodies_trees on)");
            else Record($"  risk 6: {ray}; {(collides ? "the trunk collides" : "THE TRUNK HAS NO BODY (riders pass through it): flora_bodies_trees is off")}");

            // 2. Chop: walked up to it, facing it, the prompt.
            foreach (float s in Glide(new List<Vec2> { baseAt.AsVec2 + side * 1.6f }, 1.5f, () => false, 15f)) yield return s;
            _world.MainAgent.LookDirection = new Vec3(-side.x, -side.y, 0f);
            for (int i = 0; i < 6 && !fe.HasTarget; i++) yield return 0.5f;
            Check(fe.HasTarget && fe.Point != null, $"facing a cell tree on foot: the fell point is offered ({(fe.HasTarget ? fe.Target.Kind : "none")})");
            if (!fe.HasTarget) { CampaignTicker.ForcedHour = -1f; yield break; }
            string prompt = hub.Prompt(fe.Point);
            int felled0 = fe.Felled;
            Check(prompt != null && hub.TryInteract(fe.Point) && fe.Chopping, $"chopping through its prompt: {prompt} ({fe.Needed} blows to fell it)");
            float chopped = 0f;
            for (int i = 0; i < 1200 && fe.Felled == felled0 && fe.Chopping; i++) { yield return 0.1f; chopped += 0.1f; }
            Check(fe.LoopOnPlayer == true, "the native lumberjack loop plays on the player");
            Check(fe.Felled > felled0, $"felled after {fe.Blows} blows in {chopped:F0} s: {fe.LastFell} (stopped \"{fe.LastStop}\")");
            if (fe.Felled == felled0) { CampaignTicker.ForcedHour = -1f; yield break; }

            // 3. Fell: the record out, the fall's frames.
            yield return 0.5f;
            Check(!loader.Standing(tree.Cell, tree.Kind, baseAt.x, baseAt.y), $"the record is out of its cell ({loader.FellingReport()})");
            for (int i = 0; i < 80 && fe.Falling > 0; i++) yield return 0.1f;
            Check(fe.Falling == 0 && fe.Landed > 0, $"down: landed {fe.Landed}, the tip at ({fe.LastTip.x:F1},{fe.LastTip.y:F1},{fe.LastTip.z:F1})");
            for (int i = 0; i < 20 && fe.LyingBodies == 0; i++) yield return 0.1f;   // (the body comes once the bounce is over)
            {
                Vec3 mid = baseAt + (fe.LastTip - baseAt).NormalizedCopy() * 2f;   // (2 m along: a trunk body may cover the bole only)
                bool down = _world.Scene.RayCastForClosestEntityOrTerrain(mid + new Vec3(0f, 0f, 4f), mid - new Vec3(0f, 0f, 2f), out float downAt, out WeakGameEntity downE, 0.05f, BodyFlags.None);
                string what = down ? (downE.IsValid ? downE.Name : "terrain") : "nothing";
                Check(fe.LyingBodies > 0 && down && downE.IsValid && downE.Name == "cwe_felled_body",
                      $"the trunk as it lies has a body: {fe.LyingBodies} made; a ray down at its middle hit {what} at {downAt:F1} m");
            }
            Check(fe.LastFellMs < 100.0 && fe.WorstFallTickMs < 100.0, $"frames: the fell {fe.LastFellMs:F1} ms, the worst fall tick {fe.WorstFallTickMs:F2} ms (the flora rewrite: its own log line)");
            yield return 2f;
            foreach (float s in ThingsShots.Take("fell_after", baseAt.AsVec2, Record)) yield return s;

            // 4. The stump.
            GameEntity stump = fe.StumpEntityAt(baseAt);
            float ground = _world.Scene.GetTerrainHeight(baseAt.AsVec2, true);
            Check(stump != null && Math.Abs(stump.GlobalPosition.z - ground) < 0.15f, $"a stump at the base, on the ground (z {stump?.GlobalPosition.z:F2}, terrain {ground:F2})");

            // 5. Save and reload with the trunk still lying where it fell (vc16 run 20261202_135634 crashed on this exit: the
            //    lying trunk's body was removed at the mission's end). A player who fells a tree and quits does the same.
            Record($"  at the save: {fe.Lying} trunk(s) lying, {fe.LyingBodies} body(ies) made");
            Check(fe.Lying > 0, "the felled trunk still lies there as the world is left (the exit case)");
            int waited = 0;
            string name = "cwe_test_fell_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Check(SaveService.SaveAs(name), $"save as {name}");
            for (int i = 0; i < 60 && SaveService.IsSaving; i++) yield return 0.5f;
            GameplayPatches.AllowEndOpenWorld = true;
            MBGameManager.EndGame();
            for (int i = 0; i < 120 && !(Game.Current == null && GameStateManager.Current?.ActiveState is InitialState); i++) yield return 0.5f;
            GameplayPatches.AllowEndOpenWorld = false;
            var loaded = MBSaveLoad.LoadSaveGameData(name);
            Check(loaded != null && loaded.Successful, $"loaded {name}");
            if (loaded == null || !loaded.Successful) yield break;
            MBGameManager.StartNewGame(new SandBox.SandBoxGameManager(loaded));
            Mission old = _world;
            for (int i = 0; i < 400 && !(OpenWorldCampaignContext.Current != null && OpenWorldCampaignContext.Current.Mission != old && OpenWorldCampaignContext.Current.Mission.MainAgent != null); i++) yield return 0.5f;
            if (OpenWorldCampaignContext.Current != null) _world = OpenWorldCampaignContext.Current.Mission;
            for (int i = 0; i < 40; i++) yield return 0.5f;
            loader = NativeSettlementLoader.CurrentLoader;
            string key = FellingRules.Key(tree.Cell, tree.Kind, baseAt.x, baseAt.y);
            bool inLedger = FellingBehavior.Instance?.Rows.Any(r => FellingRules.Key(r) == key) == true;
            Check(inLedger && NativeSettlementLoader.Felled.Contains(tree.Cell, tree.Kind, baseAt.x, baseAt.y), $"the felled list came back with the save ({FellingBehavior.Instance?.Rows.Count} rows)");
            if (_world?.MainAgent != null) _world.MainAgent.TeleportToPosition(Ground(baseAt.AsVec2 + side * 40f));
            for (waited = 0; waited < 90 && loader != null && !loader.CellIn(tree.Cell); waited++) yield return 1f;
            Check(loader != null && loader.CellIn(tree.Cell) && !loader.Standing(tree.Cell, tree.Kind, baseAt.x, baseAt.y), "after the reload, its cell in and the tree still gone");
            fe = Felling.Instance;
            if (fe == null || loader == null || _world?.MainAgent == null) { Fail("after the reload: no Felling, loader or player"); yield break; }

            // 6. Out and back (after the reload: the stump comes from the saved list).
            Vec2 away = baseAt.AsVec2 + side * 1500f;
            _world.MainAgent.TeleportToPosition(Ground(away));
            waited = 0;
            for (; waited < 90 && loader.CellIn(tree.Cell); waited++) yield return 1f;
            Check(!loader.CellIn(tree.Cell), $"1.5 km off, its cell streamed out after {waited} s");
            for (int i = 0; i < 6 && fe.StumpAt(baseAt); i++) yield return 1f;   // (the stump step runs every 2 s and asks the camera)
            Check(!fe.StumpAt(baseAt), "and the stump with it (out of sight)");
            // Back to 40 m off, facing away (the stump is laid only out of sight), then turned to it.
            _world.MainAgent.TeleportToPosition(Ground(baseAt.AsVec2 + side * 40f));
            _world.MainAgent.LookDirection = new Vec3(side.x, side.y, 0f);
            for (waited = 0; waited < 90 && !loader.CellIn(tree.Cell); waited++) yield return 1f;
            for (int i = 0; i < 10 && !fe.StumpAt(baseAt); i++) yield return 1f;
            Check(loader.CellIn(tree.Cell) && !loader.Standing(tree.Cell, tree.Kind, baseAt.x, baseAt.y), $"back: its cell in again after {waited} s and the tree still gone ({loader.FellingReport()})");
            Check(fe.StumpAt(baseAt), "the stump back where it was");
            _world.MainAgent.LookDirection = new Vec3(-side.x, -side.y, 0f);
            yield return 2f;

            CampaignTicker.ForcedHour = -1f;
        }
    }
}
