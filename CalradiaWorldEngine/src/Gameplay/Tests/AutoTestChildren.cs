using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// "play:children" (D159, the user's playtest 12-02: "children are still being shown as adults"; start in Sargot:
        /// "livingnew town_V1 ..."). Nobody is told to be a child: the player stands in the town's middle and the town's own life
        /// (DistrictCrowd, TownLife's child play, WorkLife's village children) spawns them. Asks:
        ///  1. Do children come by themselves, and is every one a child's body (age under 14), none grown?
        ///  2. Does every child near the player stand shorter than the grown people near him (eye height)?
        ///  3. A picture: a townsman and two children side by side on the square, from 6 and 4 m at eye height
        ///     (children_square_*.png), for the look check beside native's town.
        /// </summary>
        private IEnumerable<float> ChildrenWord()
        {
            Agent me = _world.MainAgent;
            int spawned0 = AlivePeople.ChildrenSpawned, grown0 = AlivePeople.ChildrenGrown;
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            Check(centre.IsValid, $"{town.Name}'s centre is known");
            if (!centre.IsValid || me == null) yield break;
            foreach (float w in Glide(new List<Vec2> { me.Position.AsVec2, centre }, 6f, () => false, 120f, 1)) yield return w;
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;

            // 1. Children by themselves.
            for (int i = 0; i < 90 && AlivePeople.ChildrenSpawned - spawned0 < 3; i++) yield return 1f;
            int spawned = AlivePeople.ChildrenSpawned - spawned0, grown = AlivePeople.ChildrenGrown - grown0;
            Record($"  children spawned {spawned}, grown {grown}; ages {AlivePeople.YoungestChild:F0}-{AlivePeople.OldestChild:F0}");
            Check(spawned >= 1, $"children come by themselves ({spawned})");
            Check(grown == 0, $"no child comes out grown ({grown} of {spawned})");

            // 2. Every child here, by its skeleton, against the grown people here.
            var near = new MBList<Agent>();
            _world.GetNearbyAgents(_world.MainAgent.Position.AsVec2, 80f, near);
            // Native's culture teenagers (Townsman/Townswoman/VillagerMale/VillagerFemaleTeenager) also use the _child monster at a grown
            // age: they are native's, not ours (vc16 run 20261202_143732's 2 "grown"), so they are not counted as children.
            var kids = near.Where(a => a.IsActive() && a.IsHuman && a.Monster != null && a.Monster.StringId.EndsWith("_child") && !NativeTeenager(a)).ToList();
            var grownUps = near.Where(a => a.IsActive() && a.IsHuman && !a.IsPlayerControlled && a.Monster != null && !a.Monster.StringId.EndsWith("_child") && !a.HasMount).ToList();
            float adultEye = grownUps.Count > 0 ? grownUps.Average(a => EyeUp(a)) : 1.6f;
            var tall = kids.Where(a => a.Age >= ChildAges.GrownAt || EyeUp(a) > adultEye * 0.9f).ToList();
            Record($"  near: {kids.Count} children (ages {string.Join(", ", kids.Take(12).Select(a => a.Age.ToString("F0")))}; eyes {string.Join(", ", kids.Take(12).Select(a => EyeUp(a).ToString("F2")))} m), {grownUps.Count} grown (eye {adultEye:F2} m)");
            Check(tall.Count == 0, $"every child here is a child's size ({tall.Count} of {kids.Count} grown: {string.Join(", ", tall.Take(4).Select(a => $"{a.Name} {a.Age:F0}"))})");

            // 3. The picture: a townsman between two children.
            foreach (float s in ChildrenShots(town, centre)) yield return s;
            Check(WorldRunning(), "world running");
        }

        private static float EyeUp(Agent a) => a.GetEyeGlobalPosition().z - a.Position.z;

        private static bool NativeTeenager(Agent a)
        {
            var c = a.Character as TaleWorlds.CampaignSystem.CharacterObject;
            var k = c?.Culture;
            return k != null && (c == k.TownsmanTeenager || c == k.TownswomanTeenager || c == k.VillagerMaleTeenager || c == k.VillagerFemaleTeenager);
        }

        private IEnumerable<float> ChildrenShots(Settlement town, Vec2 centre)
        {
            string dir = System.IO.Path.Combine(WorldData.Root, "screens");
            Mission mission = Mission.Current;
            Scene scene = mission.Scene;
            Vec2? spot = OpenSquare(scene, centre, out Vec2 toCam);
            if (spot == null) { Record("  children: no open spot near the town's middle for the picture"); yield break; }
            Vec2 p = spot.Value, side = new Vec2(-toCam.y, toCam.x);
            float pz = NavZ(scene, p);
            Agent me = _world.MainAgent;
            if (me == null) yield break;
            Vec2 behind = p + toCam * 9f;
            float bz = NavZ(scene, behind);
            me.TeleportToPosition(new Vec3(behind.x, behind.y, (float.IsNaN(bz) ? scene.GetTerrainHeight(behind, true) : bz) + 0.1f));
            yield return 5f;
            var people = new List<(Agent Agent, Vec3 At)>();
            var kinds = new[] { AlivePeople.Kind.Child, AlivePeople.Kind.Adult, AlivePeople.Kind.Child };
            float[] offsets = { -1.3f, 0f, 1.3f };
            for (int k = 0; k < 3; k++)
            {
                Vec2 q = p + side * offsets[k];
                float qz = NavZ(scene, q);
                Vec3 at = new Vec3(q.x, q.y, float.IsNaN(qz) ? pz : qz);
                Agent a = AlivePeople.Spawn(mission, town, kinds[k], at, toCam, k == 1);
                if (a != null) people.Add((a, at));
            }
            Check(people.Count == 3, $"a townsman and two children for the picture ({people.Count} of 3)");
            for (int i = 0; i < 16; i++) { foreach ((Agent a, Vec3 at) in people) Hold(scene, a, at, toCam); yield return 0.25f; }
            Camera cam = null;
            foreach (float dist in new[] { 6f, 4f })
            {
                Vec2 e = p + toCam * dist;
                float ez = NavZ(scene, e);
                Vec3 eye = new Vec3(e.x, e.y, (float.IsNaN(ez) ? pz : ez) + 1.6f);
                cam = Aim(mission, cam, eye, new Vec3(p.x, p.y, pz + 1.0f));
                if (cam == null) { Record("  children: no MissionScreen"); yield break; }
                for (int i = 0; i < 4; i++) { foreach ((Agent a, Vec3 at) in people) Hold(scene, a, at, toCam); yield return 0.25f; }
                string name = $"children_square_{dist:F0}m";
                Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, name + ".png"));
                Record($"  children: {name}.png in {town.Name}: " + string.Join("; ", people.Where(x => x.Agent.IsActive()).Select(x =>
                    $"{x.Agent.Name} age {x.Agent.Age:F0}, {x.Agent.Monster.StringId}, eye {EyeUp(x.Agent):F2} m")));
                yield return 1f;
            }
            if (people.Count == 3)
            {
                float man = EyeUp(people[1].Agent);
                Check(EyeUp(people[0].Agent) < man * 0.85f && EyeUp(people[2].Agent) < man * 0.85f,
                      $"the children stand well below the townsman ({EyeUp(people[0].Agent):F2}, {EyeUp(people[2].Agent):F2} vs {man:F2} m)");
            }
            foreach ((Agent a, Vec3 at) in people) if (a.IsActive()) a.FadeOut(true, true);
            AutoTestPair.ReleasePairCamera(mission, cam);
        }
    }
}
