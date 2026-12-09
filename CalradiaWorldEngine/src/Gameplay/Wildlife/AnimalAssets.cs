using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// The animals' assets: our own deer, boar and wolf (skinned meshes on the native horse, hog and dog skeletons, made
    /// by tools/assets/animals and brought in by the one-time editor import, tools/assets/EDITOR_IMPORT_GUIDE.md) when
    /// the import has been done, else native stand-ins (ModuleData/cwe_animals.xml): a slim brown horse for the deer,
    /// the native hog for the boar, the native dog in a grey coat for the wolf. Which one a species uses is decided once
    /// per mission by whether our mesh exists (<see cref="ItemFor"/>), so nothing changes in the code after the import.
    /// Also the probe for the asset work: "meshdump skeletons" writes the native skeletons' bones (names, parents, rest
    /// frames) and reference vertices to animal_skeletons.json, which tools/assets/animals/build_animals.py builds the
    /// armatures from (only the horse skeleton ships as an FBX).
    /// </summary>
    public static class AnimalAssets
    {
        private static readonly Dictionary<string, ItemObject> Resolved = new Dictionary<string, ItemObject>();
        private static readonly Dictionary<string, bool> MeshKnown = new Dictionary<string, bool>();

        /// <summary>Our own species and their two items: the real one (our imported mesh) and the stand-in.</summary>
        public static readonly (string Species, string Real, string RealMesh, string StandIn)[] Own =
        {
            ("deer", "cwe_deer", "cwe_deer", "cwe_deer_standin"),
            ("boar", "cwe_boar", "cwe_boar", "cwe_boar_standin"),
            ("wolf", "cwe_wolf", "cwe_wolf", "cwe_wolf_standin"),
        };

        /// <summary>The actions an animal agent needs from its action set the moment it is made and moves (the movement
        /// system's reference pose, standing, walking, running, falling). Native's "hare" set, commented out in 1.5.5, would
        /// fail this too: its nine clips (hare_idle_1, hare_walk, hare_run ...) are in no package of the game, and it lacks
        /// act_horse_stand_for_movement_data altogether. (The 2026-10-24 crash came earlier: no set at all, <see cref="NotSpawnable"/>.)</summary>
        private static readonly string[] NeededActions = { "act_horse_stand_for_movement_data", "act_horse_stand_1", "act_horse_forward_walk", "act_horse_forward_trot", "act_horse_forward_canter", "act_horse_fall_right" };
        private static readonly Dictionary<string, string> AnimatedCheck = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> SpawnableCheck = new Dictionary<string, string>();

        /// <summary>Whether native can make an agent of an animal item at all (null: yes; else why not). Mission.SpawnMonster
        /// takes the monster's action set from MonsterMissionData.ActionSet, which hands back MBActionSet.InvalidActionSet
        /// (index -1) without a word when the set isn't in the game, and passes it into native's CreateAgent; the monster's
        /// bone indices were resolved against that set at load (Monster.DeserializeBoneIndex -> MBActionSet.GetBoneIndexWithId),
        /// so they are all -1 too. That agent dies natively the frame after it is built: the 2026-10-24 23:17:45 playtest,
        /// cwe_hare on action_set="hare", which 1.5.5 ships commented out (Native's action_sets.xml; Norman Armory's copy
        /// too). A reference to a monster no XML defines (native's commented-out hare item names Monster.hare) is a presumed
        /// object, IsReady false, with no action set: the same death. Asked for every animal item, native ones too: every
        /// native animal monster names a pelvis bone (cow, sheep, hog, camel, horse, mule, goose, chicken).</summary>
        public static string NotSpawnable(ItemObject item)
        {
            Monster monster = item?.HorseComponent?.Monster;
            if (monster == null) return "no monster";
            string key = item.StringId;
            if (SpawnableCheck.TryGetValue(key, out string known)) return known;
            string why = null;
            try
            {
                string code = monster.ActionSetCode;
                if (!monster.IsReady) why = $"its monster {monster.StringId} is defined by no XML";
                else if (string.IsNullOrEmpty(code)) why = $"its monster {monster.StringId} has no action set";
                else if (!ActionSetOf(monster).IsValid) why = $"its monster {monster.StringId}'s action set {code} is not in the game";
                else if (monster.PelvisBoneIndex < 0) why = $"its monster {monster.StringId}'s pelvis bone is not on {code}'s skeleton";
            }
            catch (Exception e)
            {
                why = $"{e.GetType().Name}: {e.Message}";
            }
            SpawnableCheck[key] = why;
            if (why != null) Log.Info($"wildlife: {key} is refused: {why}");
            return why;
        }

        /// <summary>The action set native gets for a monster's agent (MonsterMissionData's, never MBGlobals.GetActionSet,
        /// which asserts and throws on a missing set).</summary>
        private static MBActionSet ActionSetOf(Monster monster)
        {
            if (monster.MonsterMissionData is MonsterMissionData data) return data.ActionSet;
            return MBActionSet.GetActionSet(monster.ActionSetCode);
        }

        /// <summary>Whether an animal item's monster has every clip <see cref="NeededActions"/> asks for (null: yes; else
        /// what is missing), after <see cref="NotSpawnable"/>. Asked before any of our own animal items (cwe_*) spawns
        /// (WildlifeLogic, Dogs): a missing clip is a native crash that nothing in managed code can catch. Our items stand
        /// on the horse, hog and dog sets, which all name these actions.</summary>
        public static string Unanimated(ItemObject item)
        {
            string why = NotSpawnable(item);
            if (why != null) return why;
            string key = item.StringId;
            if (AnimatedCheck.TryGetValue(key, out string known)) return known;
            try
            {
                Monster monster = item.HorseComponent.Monster;
                MBActionSet set = ActionSetOf(monster);
                foreach (string a in NeededActions)
                {
                    ActionIndexCache act = ActionIndexCache.Create(a);
                    if (!MBActionSet.CheckActionAnimationClipExists(set, in act)) { why = $"{monster.ActionSetCode} has no clip for {a}"; break; }
                }
            }
            catch (Exception e)
            {
                why = $"{e.GetType().Name}: {e.Message}";
            }
            AnimatedCheck[key] = why;
            Log.Info($"wildlife: {key} {(why == null ? "has every clip it needs" : "is refused: " + why)}");
            return why;
        }

        public static bool HasMesh(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (MeshKnown.TryGetValue(name, out bool known)) return known;
            bool has;
            try { has = MetaMesh.GetCopy(name, false, true) != null; }
            catch (Exception) { has = false; }
            MeshKnown[name] = has;
            return has;
        }

        /// <summary>The item a species spawns as: ours when its mesh is in the game, else its stand-in; a native species is
        /// its own item. Null when none can be shown: no item, one native can't make an agent of (<see cref="NotSpawnable"/>),
        /// or one of ours whose action set lacks a clip (<see cref="Unanimated"/>; the stand-in is tried before giving up).
        /// Hares are our cwe_hare only, under wildlife_hares: native ships no hare clips, no hare action set and no hare
        /// item (all three commented out in 1.5.5), so cwe_hare comes with clips of our own (tools/assets/animals/hare).</summary>
        public static ItemObject ItemFor(string species)
        {
            if (Resolved.TryGetValue(species, out ItemObject done)) return done;
            if (species == "hare") return Resolved[species] = Hare();
            ItemObject artem = Artem(species);
            if (artem != null) return Resolved[species] = artem;
            ItemObject item = null;
            string how = "native";
            foreach (var o in Own)
            {
                if (o.Species != species) continue;
                ItemObject real = MBObjectManager.Instance.GetObject<ItemObject>(o.Real);
                if (real != null && HasMesh(o.RealMesh)) { item = real; how = "our own mesh"; }
                else if (o.StandIn != null) { item = MBObjectManager.Instance.GetObject<ItemObject>(o.StandIn); how = $"stand-in (no {o.RealMesh} mesh yet)"; }
                else how = $"none (no {o.RealMesh} mesh)";
                break;
            }
            if (how == "native") item = MBObjectManager.Instance.GetObject<ItemObject>(species);
            if (item != null && how == "native" && NotSpawnable(item) != null) { item = null; how += ", refused (no agent native can make)"; }
            if (item != null && item.StringId.StartsWith("cwe_") && Unanimated(item) != null)   // (native beasts are native's own: the camel's set even names its actions act_camel_*)
            {
                // Our mesh's item failing (an import that bound to the wrong rig): the stand-in, if it has its clips.
                var own = Own.FirstOrDefault(o => o.Species == species);
                ItemObject stand = own.StandIn != null && item.StringId != own.StandIn ? MBObjectManager.Instance.GetObject<ItemObject>(own.StandIn) : null;
                item = stand != null && Unanimated(stand) == null ? stand : null;
                how += ", refused for missing clips" + (item != null ? ": the stand-in instead" : "");
            }
            Resolved[species] = item;
            Log.Info($"wildlife: {species} -> {item?.StringId ?? "nothing"} ({how})");
            return item;
        }

        /// <summary>The hare: our cwe_hare (the native hare mesh on hare_skeleton, our own cwe_hare action set and clips)
        /// when wildlife_hares is on and the item is in the game with every clip it needs; else nothing. Never native's
        /// "hare" set or item: both are commented out in 1.5.5, and the 2026-10-24 playtest's cwe_hare, on action_set="hare",
        /// is what crashed (<see cref="NotSpawnable"/>).</summary>
        private static ItemObject Hare()
        {
            if (!BattleSettings.WildlifeHares) { Log.Info("wildlife: hare -> nothing (wildlife_hares=0)"); return null; }
            ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>("cwe_hare");
            if (item == null) { Log.Info("wildlife: hare -> nothing (no cwe_hare item: its clips aren't in the game yet, tools/assets/animals/hare)"); return null; }
            string why = Unanimated(item);
            Log.Info($"wildlife: hare -> {(why == null ? "cwe_hare" : "nothing (" + why + ")")}");
            return why == null ? item : null;
        }

        private static bool _artemWarned;

        /// <summary>R-127, under wildlife_artem_animals: Artem's deer, boar and wolf (ArtemsHunts v1.2.0, used with permission).
        /// Our companion module CalradiaWorldEngineAnimals carries his pack and his animals under cwe_artem_* ids; failing
        /// that, ArtemsHunts itself loaded brings his own ids (deer, boar, wolf). Neither: null, and today's choice stands.
        /// Both loaded: his pack's resources load twice, so a warning on screen (once) and in the log; ours is used.
        /// Each item must still have the clips the wildlife needs (<see cref="Unanimated"/>).</summary>
        private static ItemObject Artem(string species)
        {
            if (!BattleSettings.WildlifeArtemAnimals || (species != "deer" && species != "boar" && species != "wolf")) return null;
            string[] modules = TaleWorlds.Engine.Utilities.GetModulesNames();
            bool companion = Array.IndexOf(modules, "CalradiaWorldEngineAnimals") >= 0, his = Array.IndexOf(modules, "ArtemsHunts") >= 0;
            if (companion && his && !_artemWarned)
            {
                _artemWarned = true;
                const string both = "Calradia World Engine: Animals and ArtemsHunts are both ticked; they carry the same animals. Untick one of them.";
                Log.Info("wildlife: " + both);
                try { InformationManager.DisplayMessage(new InformationMessage(both)); } catch (Exception) { }
            }
            ItemObject item = companion ? MBObjectManager.Instance.GetObject<ItemObject>("cwe_artem_" + species) : null;
            string how = "our companion module (Artem's animals)";
            if (item == null && his) { item = MBObjectManager.Instance.GetObject<ItemObject>(species); how = "ArtemsHunts (Artem's own)"; }
            if (item == null) { Log.Info($"wildlife: {species}: wildlife_artem_animals=1 but neither CalradiaWorldEngineAnimals nor ArtemsHunts is loaded"); return null; }
            string why = Unanimated(item);
            Log.Info($"wildlife: {species} -> {item.StringId} ({how}){(why != null ? ", refused: " + why : "")}");
            return why == null ? item : null;
        }

        /// <summary>Whether a species shows as a stand-in now (tests and the log).</summary>
        public static bool IsStandIn(string species) => ItemFor(species)?.StringId.EndsWith("_standin") == true;

        public static void Reset()
        {
            Resolved.Clear();
            MeshKnown.Clear();
            AnimatedCheck.Clear();
            SpawnableCheck.Clear();
        }

        // ------------------------------------------------------------------ the probe

        private static readonly string[] Skeletons = { "horse_skeleton", "hog_skeleton", "dog_skeleton", "hare_skeleton" };
        private static readonly string[] Meshes = { "horse_brown", "horse_mane", "hog_mesh", "dog", "hare", "cat_a4", "boar_head", "wolf_shoulder", "cwe_deer", "cwe_boar", "cwe_wolf" };
        private static readonly string[] Materials = { "dog_a", "dog_b", "dog_c", "hog_mat", "hare", "horse_brown_mat", "horse_black_mat", "horse_grey_mat", "boar_head", "wolf_shoulder", "wolf_shoulder_2", "cat_a" };

        /// <summary>"meshdump skeletons" (at the main menu): every bone of the native animal skeletons with its parent, its
        /// local and model-space rest frames, plus which reference meshes exist and their vertices
        /// (support_meshes/&lt;mesh&gt;.tsv), into animal_skeletons.json in the module folder.</summary>
        public static string DumpSkeletons()
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder("{\n  \"skeletons\": {\n");
            var report = new StringBuilder();
            bool firstSkel = true;
            foreach (string model in Skeletons)
            {
                try
                {
                    Skeleton sk = Skeleton.CreateFromModel(model);
                    int n = sk?.GetBoneCount() ?? 0;
                    if (n == 0) { report.AppendLine($"{model}: no bones"); continue; }
                    if (!firstSkel) sb.Append(",\n");
                    firstSkel = false;
                    sb.Append($"    \"{model}\": [\n");
                    for (sbyte i = 0; i < n; i++)
                    {
                        MatrixFrame local = sk.GetBoneLocalRestFrame(i, false);
                        MatrixFrame model_ = sk.GetBoneEntitialRestFrame(i, false);
                        sb.Append($"      {{\"i\": {i}, \"name\": \"{sk.GetBoneName(i)}\", \"parent\": {sk.GetParentBoneIndex(i)}, \"local\": {Frame(local, inv)}, \"model\": {Frame(model_, inv)}}}");
                        sb.Append(i < n - 1 ? ",\n" : "\n");
                    }
                    sb.Append("    ]");
                    report.AppendLine($"{model}: {n} bones");
                }
                catch (Exception e)
                {
                    report.AppendLine($"{model}: {e.GetType().Name}: {e.Message}");
                }
            }
            sb.Append("\n  },\n  \"meshes\": {\n");
            for (int k = 0; k < Meshes.Length; k++)
            {
                string m = Meshes[k];
                string info = "null";
                try
                {
                    MetaMesh mm = MetaMesh.GetCopy(m, false, true);
                    if (mm != null)
                    {
                        BoundingBox bb = mm.GetBoundingBox();
                        var parts = new List<string>();
                        for (int i = 0; i < mm.MeshCount; i++)
                        {
                            Mesh me = mm.GetMeshAtIndex(i);
                            Material mat = me?.GetMaterial();
                            parts.Add($"{{\"mesh\": \"{me?.Name}\", \"lods\": {mm.GetLodMaskForMeshAtIndex(i)}, \"faces\": {me?.GetFaceCount() ?? 0}, \"material\": \"{mat?.Name}\", \"shader\": \"{mat?.GetShader()?.Name}\", \"diffuse\": \"{mat?.GetTexture(Material.MBTextureType.DiffuseMap)?.Name}\"}}");
                        }
                        info = $"{{\"min\": [{bb.min.x.ToString("F3", inv)}, {bb.min.y.ToString("F3", inv)}, {bb.min.z.ToString("F3", inv)}], \"max\": [{bb.max.x.ToString("F3", inv)}, {bb.max.y.ToString("F3", inv)}, {bb.max.z.ToString("F3", inv)}], \"parts\": [{string.Join(", ", parts)}]}}";
                    }
                }
                catch (Exception e)
                {
                    info = $"\"{e.GetType().Name}\"";
                }
                sb.Append($"    \"{m}\": {info}{(k < Meshes.Length - 1 ? "," : "")}\n");
                report.AppendLine($"mesh {m}: {(info == "null" ? "MISSING" : "present")}");
            }
            sb.Append("  },\n  \"materials\": {\n");
            for (int k = 0; k < Materials.Length; k++)
            {
                string m = Materials[k];
                string info = "null";
                try
                {
                    Material mat = Material.GetFromResource(m);
                    if (mat != null) info = $"{{\"shader\": \"{mat.GetShader()?.Name}\", \"diffuse\": \"{mat.GetTexture(Material.MBTextureType.DiffuseMap)?.Name}\"}}";
                }
                catch (Exception e)
                {
                    info = $"\"{e.GetType().Name}\"";
                }
                sb.Append($"    \"{m}\": {info}{(k < Materials.Length - 1 ? "," : "")}\n");
                report.AppendLine($"material {m}: {(info == "null" ? "MISSING" : info)}");
            }
            sb.Append("  }\n}\n");
            File.WriteAllText(Path.Combine(ModulePaths.Own, "animal_skeletons.json"), sb.ToString());
            report.Append(MeshExport.Run(new[] { "horse_brown", "hog_mesh", "dog", "hare" }));
            return report + "-> animal_skeletons.json" + Environment.NewLine;
        }

        private static string Frame(MatrixFrame f, CultureInfo inv)
        {
            string V(Vec3 v) => $"[{v.x.ToString("F5", inv)}, {v.y.ToString("F5", inv)}, {v.z.ToString("F5", inv)}]";
            return $"{{\"s\": {V(f.rotation.s)}, \"f\": {V(f.rotation.f)}, \"u\": {V(f.rotation.u)}, \"o\": {V(f.origin)}}}";
        }
    }
}
