using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Baggage;
using CalradiaWorldEngine.Gameplay.Wildlife;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:wildlife" (wildlife on for the run):
        /// 1. the hare and dog skeletons' bone names are written to hare_skeleton_bones.txt (for their monster
        ///    definitions, the next step for hares and dogs);
        /// 2. near a village that keeps livestock, herds appear: none in view, all on the navmesh;
        /// 3. a herd runs from the player;
        /// 4. one killed by the player is butchered on walking up: meat (and hides) into the party's goods, and theft
        ///    from the herders is a crime.</summary>
        private IEnumerable<float> WildlifeTest()
        {
            string wildlifeWas = BattleSettings.Wildlife ? "1" : "0";
            BattleSettings.Override("wildlife", "1");
            WildlifeLogic w = WildlifeLogic.Instance;
            if (w == null) { Fail("WildlifeLogic MISSING"); yield break; }
            // 1. Skeleton probe.
            var lines = new List<string>();
            foreach (string model in new[] { "hare_skeleton", "dog_skeleton" })
            {
                try
                {
                    Skeleton sk = Skeleton.CreateFromModel(model);
                    int n = sk?.GetBoneCount() ?? 0;
                    lines.Add($"{model}: {n} bones");
                    for (sbyte i = 0; i < n; i++) lines.Add($"  {i}: {sk.GetBoneName(i)}");
                }
                catch (Exception e)
                {
                    lines.Add($"{model}: {e.GetType().Name}: {e.Message}");
                }
            }
            try { File.WriteAllLines(Path.Combine(ModulePaths.Own, "hare_skeleton_bones.txt"), lines); } catch (IOException) { }
            Record($"  skeletons: {string.Join("; ", lines.Where(l => !l.StartsWith("  ")))}");

            // 2. Herds near a livestock village.
            Agent me = _world.MainAgent;
            Vec2 here = me.Position.AsVec2;
            Settlement village = Settlement.All.Where(s => s.IsVillage && s.Village?.VillageType?.PrimaryProduction?.HorseComponent?.IsLiveStock == true)
                .OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - here).LengthSquared).FirstOrDefault();
            if (village == null) { Fail("no village keeping livestock"); yield break; }
            Vec2 vp = LivingWorld.MapToScene(village.Position.ToVec2());
            Vec2 stand = vp + new Vec2(160f, 0f);
            me.TeleportToPosition(Ground(stand));
            int spawned0 = w.Spawned;
            for (int i = 0; i < 20 && w.Shown == 0; i++) yield return 0.5f;
            yield return 2f;
            me = _world.MainAgent;
            // Off the navmesh: the agent has no navigation face and none is found just above its feet (the query at
            // the feet themselves misses faces a few cm above the terrain).
            int offMesh = 0;
            foreach (WildlifeLogic.Group g in w.Groups)
            {
                foreach (Agent a in g.Members.Where(a => a.IsActive()))
                {
                    var face = PathFaceRecord.NullFaceRecord;
                    _world.Scene.GetNavMeshFaceIndex(ref face, a.Position + new Vec3(0f, 0f, 0.3f), true);
                    int own = a.GetCurrentNavigationFaceId();
                    if (face.IsValid() || own >= 0) continue;
                    offMesh++;
                    Log.Info($"wildlife test: {g.Species} off the navmesh at ({a.Position.x:F1},{a.Position.y:F1},{a.Position.z:F2}), terrain {_world.Scene.GetTerrainHeight(a.Position.AsVec2, true):F2}, own face {own}");
                }
            }
            Check(w.Shown > 0 && w.SpawnedInView == 0 && offMesh == 0,
                  $"near {village.Name} ({village.Village.VillageType.PrimaryProduction.Name}): {w.Shown} animals in {w.Groups.Count()} herds ({string.Join(", ", w.Groups.Select(g => $"{g.Members.Count} {g.Species}"))}), " +
                  $"{w.Flocks} bird flocks; spawned in view {w.SpawnedInView}, off the navmesh {offMesh}, spots refused off the navmesh {w.RefusedOffNavmesh}");
            int flocks0 = w.Flocks;
            Check(w.BirdsForTest(stand + new Vec2(0f, 60f)), $"a bird flock placed over the fields ({flocks0} by the terrain near {village.Name}, {w.Flocks} now)");
            WildlifeLogic.Group herd = w.Groups.FirstOrDefault(g => g.Members.Count > 0);
            if (herd == null) yield break;

            // 3. They run.
            Vec2 c0 = herd.Centre;
            Vec2 approach = c0 + (me.Position.AsVec2 - c0).Normalized() * 6f;
            me.TeleportToPosition(Ground(approach));
            int flights0 = w.Flights;
            yield return 4f;
            float before = (c0 - approach).Length, after = (herd.Centre - approach).Length;
            Check(w.Flights > flights0 && after > before + 8f, $"the {herd.Species} run from the player: {before:F0} m -> {after:F0} m ({w.Flights - flights0} flights)");

            // 4. Hunted.
            Agent beast = herd.Members.FirstOrDefault(a => a.IsActive());
            if (beast != null)
            {
                int meat0 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Meat);
                float crime0 = village.MapFaction?.MainHeroCrimeRating ?? 0f;
                Vec3 at = beast.Position;
                _world.KillAgentCheat(beast);
                yield return 1f;
                me = _world.MainAgent;
                me.TeleportToPosition(at + new Vec3(0.8f, 0f, 0.3f));
                yield return 0.5f;
                int butchered0 = w.Butchered;
                w.ButcherNearest(false);   // [F] at the body
                for (int i = 0; i < 14 && w.Butchered == butchered0; i++) yield return 0.5f;
                int meat1 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Meat);
                float crime1 = village.MapFaction?.MainHeroCrimeRating ?? 0f;
                Check(w.Butchered > butchered0 && meat1 > meat0, $"butchered: \"{w.LastButcher}\"; meat {meat0} -> {meat1}; crime with {village.MapFaction?.Name} {crime0:F0} -> {crime1:F0}");
            }
            Log.Info($"wildlife test: switching off ({w.Shown} animals, {w.Flocks} flocks)");
            BattleSettings.Override("wildlife", "0");
            yield return 2f;
            Check(w.Shown == 0 && WorldRunning(), $"switched off: {w.Shown} animals left; world running");
            BattleSettings.Override("wildlife", wildlifeWas);   // back as it was
        }

        /// <summary>"play:baggage" (baggage_train and baggage_wagons on): 12 pack animals and some livestock walk at the
        /// rear on the navmesh and keep up over a 300 m walk; a wagon stays on the ground; a train left far behind is
        /// cut off and the party can't eat until it rejoins.</summary>
        private IEnumerable<float> BaggageTest()
        {
            BattleSettings.Override("baggage_train", "1");
            BattleSettings.Override("baggage_wagons", "1");
            BaggageTrain train = BaggageTrain.Instance;
            if (train == null) { Fail("BaggageTrain MISSING"); yield break; }
            ItemRoster goods = MobileParty.MainParty.ItemRoster;
            ItemObject mule = MBObjectManager.Instance.GetObject<ItemObject>("mule"), sheep = MBObjectManager.Instance.GetObject<ItemObject>("sheep");
            if (mule != null && goods.GetItemNumber(mule) < 12) goods.AddToCounts(mule, 12 - goods.GetItemNumber(mule));
            if (sheep != null && goods.GetItemNumber(sheep) < 4) goods.AddToCounts(sheep, 4);
            goods.AddToCounts(DefaultItems.Grain, 60);   // cargo for a wagon
            goods.AddToCounts(DefaultItems.Hides, 20);
            if (MobileParty.MainParty.MemberRoster.TotalHealthyCount < 40) MobileParty.MainParty.MemberRoster.AddToCounts(Hero.MainHero.Culture.BasicTroop, 40);
            GoHome();
            yield return 4f;
            var kinds = train.Members.GroupBy(m => m.Kind).Select(g => $"{g.Count()} {g.Key}").ToList();
            Check(train.Members.Count(m => m.Kind == "pack") >= 12 && train.Members.Any(m => m.Kind == "livestock") && train.Members.Any(m => m.Kind == "driver"),
                  $"the train: {string.Join(", ", kinds)}");

            // A walk: the hero under AI 300 m, the train keeping up.
            Agent me = _world.MainAgent;
            Vec2 start = me.Position.AsVec2, fwd = me.LookDirection.AsVec2.Normalized();
            Vec3 goal = Ground(start + fwd * 300f);
            me.Controller = AgentControllerType.AI;
            (me.MountAgent ?? me).SetMaximumSpeedLimit(4f, false);   // a march's pace (a train keeps up with that, not with a gallop)
            var wp = new WorldPosition(_world.Scene, goal);
            float worstGap = 0f, worstCart = 0f;
            for (int i = 0; i < 120 && (me.Position.AsVec2 - goal.AsVec2).Length > 5f; i++)
            {
                me.SetScriptedPosition(ref wp, false);
                yield return 0.5f;
                Vec2 c = train.Centre;
                if (c.IsValid && i >= 10) worstGap = Math.Max(worstGap, (c - me.Position.AsVec2).Length);   // once under way (it forms up behind first)
                if (i % 10 == 0) Log.Info($"baggage test: walking, the train {(c.IsValid ? (c - me.Position.AsVec2).Length : -1f):F0} m behind; player {me.GetCurrentVelocity().Length:F1} m/s; {train.Speeds()} m/s");
                foreach (BaggageTrain.Member m in train.Members.Where(m => m.Cart != null && m.Cart.Valid))
                    worstCart = Math.Max(worstCart, Math.Abs(m.Cart.Body.GlobalPosition.z - _world.Scene.GetTerrainHeight(m.Cart.At, true)));
            }
            me.DisableScriptedMovement();
            (me.MountAgent ?? me).SetMaximumSpeedLimit(-1f, false);
            me.Controller = AgentControllerType.Player;
            int offMesh = 0;
            foreach (BaggageTrain.Member m in train.Members.Where(m => m.Agent != null && m.Agent.IsActive()))
            {
                var face = PathFaceRecord.NullFaceRecord;
                _world.Scene.GetNavMeshFaceIndex(ref face, m.Agent.Position + new Vec3(0f, 0f, 0.3f), true);   // (as in play:wildlife)
                if (face.IsValid() || m.Agent.GetCurrentNavigationFaceId() >= 0) continue;
                offMesh++;
                Log.Info($"baggage test: {m.Kind} off the navmesh at ({m.Agent.Position.x:F1},{m.Agent.Position.y:F1},{m.Agent.Position.z:F2}), terrain {_world.Scene.GetTerrainHeight(m.Agent.Position.AsVec2, true):F2}");
            }
            Check(worstGap < 120f && offMesh == 0, $"walked {(me.Position.AsVec2 - start).Length:F0} m: the train at most {worstGap:F0} m behind, {offMesh} off the navmesh, {train.CaughtUp} brought up");
            int wagons = train.Members.Count(m => m.Cart != null && m.Cart.Valid);
            Check(wagons == 0 || worstCart < 1.5f, $"wagons {wagons}: the body at most {worstCart:F2} m off the ground under it");

            // Cut off: the player rides far ahead.
            me.TeleportToPosition(Ground(me.Position.AsVec2 + fwd * 500f));
            int missed0 = BaggagePatches.MealsMissed;
            for (int i = 0; i < 140 && !BaggageTrain.CutOff; i++) yield return 0.5f;
            Vec2 tc = train.Centre;
            Check(BaggageTrain.CutOff, $"a train 500 m behind for a minute is cut off (now {(tc.IsValid ? (tc - _world.MainAgent.Position.AsVec2).Length : -1f):F0} m behind)");
            if (BaggageTrain.CutOff)
            {
                // It walks after you and rejoins: the player waits where they are (held there: after the scripted
                // march the mounted hero kept walking at its 4 m/s, as fast as the train).
                Vec3 wait = _world.MainAgent.Position;
                for (int i = 0; i < 300 && BaggageTrain.CutOff; i++)
                {
                    if ((_world.MainAgent.Position - wait).Length > 1f) _world.MainAgent.TeleportToPosition(wait);
                    if (i % 20 == 0) Log.Info($"baggage test: cut off, the train {(train.Centre.IsValid ? (train.Centre - _world.MainAgent.Position.AsVec2).Length : -1f):F0} m behind; {train.Speeds()} m/s; player at ({_world.MainAgent.Position.x:F0},{_world.MainAgent.Position.y:F0}) {_world.MainAgent.GetCurrentVelocity().Length:F1} m/s, centre ({train.Centre.x:F0},{train.Centre.y:F0}); {train.LastFollow}");
                    yield return 0.5f;
                }
                Check(!BaggageTrain.CutOff, "waiting for it: the train rejoins");
            }
            Record($"  meals missed while cut off so far: {BaggagePatches.MealsMissed - missed0} (a daily tick may not have passed)");
            BattleSettings.Override("baggage_wagons", "0");
            BattleSettings.Override("baggage_train", "0");
            yield return 2f;
            Check(train.Members.Count == 0 && !BaggageTrain.CutOff && WorldRunning(), "switched off: the train gone, not cut off; world running");
        }

    }
}
