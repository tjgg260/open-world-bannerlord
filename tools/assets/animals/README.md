# Our animals on native skeletons

`build_animals.py` (Blender 4.4 headless) makes the deer, boar and wolf that `Gameplay/Wildlife` spawns once the
editor import has brought them in (`tools/assets/EDITOR_IMPORT_GUIDE.md`, "Animals"); until then the game uses
stand-ins (`ModuleData/cwe_animals.xml`, `AnimalAssets`).

```
"C:\Program Files\Blender Foundation\Blender 4.4\blender.exe" -b --factory-startup -P tools/assets/animals/build_animals.py -- CalradiaWorldEngine\AssetSources tools\assets\animals\previews deer boar wolf
```

| Animal | Skeleton (native) | Triangles | Bones weighted | Rigid parts |
|---|---|---|---|---|
| `cwe_deer` (red deer stag) | `horse_skeleton` (TaleWorlds' FBX as shipped) | 6560 | 30 | ears, antlers on `horse_head` |
| `cwe_boar` (wild boar) | `hog_skeleton` (rebuilt from the in-game rest frames) | 6128 | 37 | ears on the ear bones, tusks on `hog_nose_1_joint` |
| `cwe_wolf` (grey wolf) | `dog_skeleton` (rebuilt likewise) | 6048 | 40 | ears on the ear bones |

- **Rig:** see the script's docstring. The rebuilt rigs re-import at 0.0 cm and 0.000 on every bone axis against the
  engine's rest frames; the deer's is TaleWorlds' own file (0-9 cm from the compiled rig, so the deer is modelled on
  the file's bones, as the native horse meshes are).
- **Body:** metaballs on the joints (trunk, haunches, skull as ellipsoids; tapering ball chains for limbs, neck and
  tail), polygonised at 1.2 cm, decimated to ~6000 triangles; ears, antlers and tusks as rigid parts.
- **Weights:** by body region (no bleeding between a leg and the belly), nearest bone segments by inverse distance^4,
  smoothed twice, at most four bones a vertex, no unweighted vertex.
- **Coat:** 1024 diffuse and normal maps baked in Cycles from anatomical colour zones (sRGB) and fur noise;
  `cwe_<animal>_mat` names them.
- **Previews:** `previews/<name>.jpg` (rest) and `<name>_posed.jpg` (legs and neck bent: the weights under a pose),
  `previews/sheet.jpg`, `previews/animals.json`.
- **Not done:** sounds (no native howl, grunt or bell), LODs (one mesh each), the editor's own check of the bind.
