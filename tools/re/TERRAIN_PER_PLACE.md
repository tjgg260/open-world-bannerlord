# Per-place ground textures: a separate 16-texture palette per terrain node

Static research, 2026-10-31. No game runs, no builds. Engine: TaleWorlds.Native.dll, stamp 0x6ac88eb2. All addresses are RVAs.

Tags: **[V]** read in the disassembly or in compiled shader bytecode. **[M]** measured offline from the game's files.
**[I]** inferred, not read directly. Scripts were scratch only; the numbers can be re-derived from the steps given.

## 1. Bottom line

**Each terrain node can have its own 16 textures, with no pop and no runtime swap.** The shipped engine already compiles
a separate pixel shader per node and already reads that node's shader text and layer table through per-node pointers.
A node's texture choice is compiled into its shader. So the plan is to give each node a different shader text, compiled
and cached once at load.

| Ground area showing the native scene's own texture | Diffuse | Diffuse + normal + tiling scale |
|---|---|---|
| Today's palette (11 textured slots) | 39.9 % | not measured |
| Best possible single 16-slot palette, scene-wide | 74.4 % | not measured |
| Per-node palettes, 16 textured slots, 3256 m nodes (today's grid; section 11 has what this needs) | **99.6 %** (worst 10 % of nodes: 98.8 %) | **98.5 %** (94.4 %) |
| Per-node palettes, 11 textured slots (5 flora slots kept) | 98.1 % (93.7 %) | 95.8 % (87.6 %) |
| Per-node palettes, 16 textured slots, 1628 m nodes (32x32) | 99.9 % (99.9 %) | not measured |

Basis [M]: all 91 battle scenes on the map's 5,895 tiles, weighted by each native layer's real area. It excludes overlays
(roads, beach, slope rock, forests) and settlement ground; section 7 covers what is still not vanilla.

Cost: at most **1.46 GB of video memory** for every texture the map's scenes use (today 150 MB), and about 75 s more shader
compile on the first load. Frame cost should not change.

The cbuffer lookup candidate, the scene-wide slot swap and the editor path are all worse or unusable (sections 3 to 6).

## 2. Corrections to TERRAIN_LAYERS.md

- **The game's terrain shader does not read `terrain_layer_data`.** The earlier read assumed it did. [V] 0 of 115 compiled
  terrain pixel shaders reference b8. Textures, slices, tiling and flags are literals in the bytecode, for example
  `mov r9.z, l(5.0)` then `sample_d ... t96`, and `mul r9.xy, v3.xy, l(0.1, 0.1)`.
- **"Copy a new texture into the slice" does not work as written.** The layer arrays are created IMMUTABLE (Q1).
- The usage mask has 4 ints because there is **one mask per season**, not because of 16 layers. Each int's 16 low bits are
  the layer usage (node+0x878 + season*4). [V] 0x418438, 0x442167.
- "rglTerrain::add_terrain_layer" is at RVA **0xB10410**. 0xB0EC10 is its file offset.

## 3. How the terrain draws (all [V] unless tagged)

**Generator**, `rglTerrain_shader_generator` at terrain+0x1c68. `0x450ec0` runs at load and on a season change:

| Offset | Content |
|---|---|
| +0x00 | map (format, w, h, sublist) -> vector of 16-byte texture entries, one vector per list |
| **+0x30** | **map (layer, texture type) -> (list, slice): the layer-to-slice mapping** (written at 0x454867). Red-black tree: root at +0x10 of the map, children at node+0/+8, key at node+0x20, value at node+0x28 |
| +0x60 | map (layer, node x, node y) -> (list, slice) for weight maps |
| +0x90 | map texture* -> (list, slice), which dedupes textures |
| +0xf0 / +0x100 / +0x110 | vectors: list keys, array textures, list names |
| +0x130 | per-node (list, slice) weight table, copied to node+0x490 |
| **+0x188** | **pointer to the generated header text** (terrain+0x1df0) |
| +0x190 | terrain* |

**Texture slots** (`0x217810`): 0 diffuse, 1 areamap, 2 normal, 3 specular, 4 splatting, 6 displacement. The loop order is
the table at 0xa7bbe0: 0, 2, 3, 1, 4, 6.

**Sequence:**
1. `0x454630(gen, layer, typeIndex)` registers each layer's textures. It has no bound on `layer`.
2. `0x450800` splits lists of 1024 px or larger into power-of-two slice counts. That is what the `_1`, `_2` suffixes are.
3. `0x455010` declares the lists as `Texture2DArray %s : register(t%d)`, with register = 0x60 + list index (0x455266).
4. `0x452350` writes `get_terrain_diffuse_texture` and the others: `switch(array_index) { case N: value =
   texturelistX.SampleGrad(sampler, float3(tex_coord, SLICE), dx, dy); ... }`. This is the compiled-in mapping.
5. `0x451760` and `0x455f60` write the rest. `0x4538c0` builds the arrays.

**Per-node fields** (subobject = node+0x80). Every shader path reads these, not the terrain:

| Field | Set by | Read by |
|---|---|---|
| **node+0x1e8**: pointer to header text | `0x4188b7`, copied from terrain+0x1df0 | `0x4421ed`, `0x444005`, `0x32380b`, `0x448873` |
| **node+0x1f0**: pointer to 16 x 0x1a0 layer descriptors | `0x42f450`, = terrain+0x1f0 | `0x4421ff`, `0x444017`, `0x32381b`: fed to `0x440090`, which writes the `pl_*` literals |
| node+0x200: 16 usage ints | `0x442100` | `0x440133` (`pl_layer_usages`) |
| **node+0x6c0: 32-bit shader key** = usage bits 0-15, season << 17 | `0x441aa0` | `0x4428d7`, `0x323699`, `0x323933` |
| node+0x340: `terrain_meshf` constant buffer (b1, 0x210 bytes) | `0x418840` | every draw |

**Key and cache.** The variant key (`0x4453e0`) includes all 32 bits of the shader key, so a new high bit means a new shader.
A compiled shader is cached per node at node+0x640 (map at subobject+0x5c0), and the key is read only on a miss. The text
is compiled by d3dcompiler_47 through `#ifdef HEADER_DATA` in terrain_header_data.rsh (shader model ps_5_0). No shader
source changes are needed. Compiled shaders are in ProgramData\...\TerrainShaders\<module>\<scene>\D3D11 as plain DXBC
`.sacx` files plus shader_mapping.bin. [M] 116 pixel shaders, 342 mapping records, compiled in 33 s.

## 4. The five questions

### Q1. Where the mapping lives and what a safe runtime swap takes

- **Mapping:** generator+0x30, baked into each pixel shader as literals (section 3).
- **`terrain_layer_data` (b8):** terrain+0x1f0, 16 x 0x1a0 bytes, filled per layer by `0x2178a0` (from the loop at
  0x42f130). `0x448350` copies it into the frame's render record at +0x1e0, and `0xcf2e9` uploads it with Map(WRITE_DISCARD)
  (`0x2c9da0`) and binds it to slot 8. Runs once per render pass that has the flag. Only mesh-to-terrain blending reads it:
  [M] 19 of 822 core shaders reference it. Changing it does not change the ground.
- **A slot swap needs all of this:**
  - The array must not be immutable. [V] `0x45412d` passes engine usage 1, and `0x974b0` translates 1 to
    D3D11_USAGE_IMMUTABLE. Patch `83 f0 01` at 0x45412f to `33 c0 90` for USAGE_DEFAULT, then use CopySubresourceRegion per
    mip. Whether the rest of `0x97390` tolerates DEFAULT is unread.
  - Same format, size and sublist as the slice, with at least the array's mip count (the minimum over its sources, 0x453b88).
  - **Same tiling, flags and parallax as the old texture.** These are literals, so changing them means recompiling.
  - Threading: main tick [I], as TerrainLod already does in game on the same immediate context. Between frames, as a tick
    does. No fence is needed for a copy on the immediate context [I].
  - Size: 2.7 MB (2K DXT1) to 5.3 MB (2K BC5) per texture, plus LZ4 decode off-thread.
- **Verdict:** feasible but scene-wide, and it pops (Q3). Not recommended.

### Q2. Per-node mapping: yes, but not by the candidate lookup

**The candidate fails on cost and is unnecessary.** A lookup table by node and slot would work like this:
- 16 layers x 6 types x 8 bytes = 768 bytes per node, or 196 KB for 256 nodes, above the 64 KB constant buffer limit. A
  structured buffer or texture would fit, and the b8 buffer is a fixed 0x1a00 bytes anyway (0x243a0e, 0x448446).
- List selection cannot be dynamic in D3D11 without a `switch` on every sample, as weights already do (`[forcecase]
  switch`, cb1[26].z). That is up to 96 switched samples per pixel shader. The dynamic path also turns `[unroll]` into `[loop]`.

**The real answer: per-node text.** [V] All three text consumers read through the node. Giving node N its own header text,
its own descriptor block and a palette id in the key's high bits makes the engine compile a separate shader for it, with
no change to the render path:
- Key bits: 0-15 usage, 17-18 season (four seasons), so bits 19-31 are free for up to 8,191 palettes.
- Node count: fine at 16x16. Each palette and usage-mask pair is at most one shader per node.
- Shader model and size: unchanged. Each stays ps_5_0 with at most 16 layers, as native.
- **Blending across node borders** still works, but only by data. Each node samples its own weights and textures, so a border
  is seamless only if both sides show the same textures with the same coverage along it. The builder must enforce that:
  use only textures in both palettes within a band of the border, and write weights with `ground_layers.to_weights` so slot
  order does not matter. It already paints from a shared coverage field, and a tile straddling a border counts towards both
  nodes, which the table in section 1 assumes.

**Fallback if per-node text fails:** `terrain_meshf` has 160 bytes the compiled terrain shaders mark unused
(`g_vista_streaming_*`, node+0x3f0). These could hold per-node slices if each slot keeps a fixed list, at the cost of a
modified shader source.

### Q3. Scene-wide swaps only: which nodes change, and can it be hidden

- **Which nodes:** every node with the slot's usage bit. [M] Nodes per slot, of 256: 256, 161, 42, 70, 98, 146, 162, 101, 106,
  131, 165, 154, 162, 109, 38, 121. A grass slot is in 146-165 nodes, so it changes on most of what is in view.
- **Weights can stay fixed** while the texture changes, within the list, tiling and flag limits of Q1.
- **Reserving near-only and far slots fails.** A node's usage and weights are baked. Any node painted with a "near" slot shows
  whatever is loaded there when seen from far away, and turning it off needs a new shader or new weights per node.
- **Conclusion:** it suits only a change hidden by a fade or a rest, like SeasonSwitch.

### Q4. Memory and load cost

[M] From every native scene's `<layers>` (summer block; displacement counted only if the layer uses parallax or displacement)
and the .tpac headers, sizes with mips:

| Set | Scenes | Textures | Video memory | Lists after split |
|---|---|---|---|---|
| Today's world | 1 | 51 | 150 MB | 10 layer lists + 7 weight lists |
| Map's battle scenes | 91 | 285 | 0.96 GB | 22 |
| **Map's battle + settlement scenes** | 290 | 406 | **1.46 GB** | 26 |
| All native scenes | 486 | 431 | 1.52 GB | 29 |

Largest classes in the 1.46 GB set: BC5 2K 85 textures 453 MB; DXT1 2K 168, 448 MB; BC5 4K 9, 192 MB; DXT1 4K 16, 171 MB;
BC4 2K 43, 115 MB.

- **2048 slices per list is not the limit.** The largest class has 168 slices. Mask slices are a separate cost, already at
  2,022 in total [M], and only change if layers per node grow.
- **The real limit is 32 lists.** Registers start at t96 and D3D11 stops at t127. 26 layer lists + 7 weight lists = 33, one too
  many. The engine's own check only fires above 64 (0x451365). Fixes: NOP the split call at 0x451056 (14 + 3 lists) or
  prune the set. The split's purpose is unknown; it may only suit other platforms [I].
- **Streaming: no.** Arrays are created whole with initial data and are immutable. It is also not needed at this size.
- **Lower-cost options:** only the textures palettes actually pick; the engine's low-quality path clamps 2K lists to 1K
  (0x454727, terrain+0x1e58), about a quarter of the 2K cost [I].
- **Load:** about 5-15 s more to read and decode [I]. First load compiles at most 256 pixel shaders, about 75 s by scaling
  [M] 116 in 33 s; at 32x32, up to about 5 min. Cached afterwards.

### Q5. The editor's dynamic path

- **Not in the caches.** [M] `editor_terrain_per_node` and `layer_usages` appear in 0 of 115 terrain shaders and 0 of 822 core
  shaders. The 19 core shaders with `terrain_layer_data` are mesh blending, which does use the dynamic fetch functions.
- **Not usable as shipped.** [V] The b10 buffer ("terrain_editor_per_node_data", 0x140 bytes) is created at 0x243318 and stored
  at +0x1cb0. An immediate scan finds only its creation and release, no upload [V, direct displacement accesses only].
- It could be compiled, since shaders compile from source, but we would have to write the per-node upload and accept
  the switched-sample cost of Q2. Not worth it.

## 5. Recommended design

**One palette per node, chosen at build time, always loaded, no runtime swaps.**

### Engine side: `TerrainPalettes.cs`, off unless `terrain_palettes.bin` exists

Stamp-checked, every site byte-checked, all or nothing, caves in our own VirtualAlloc block within 2 GB:

| Site | Original bytes | Change |
|---|---|---|
| 0x451039 (`call 0x4548b0`) | `e8 72 38 00 00` | Cave: callback **AddExtras(generator)**, then jump to 0x4548b0. Registers extra textures before the split and the arrays |
| 0x45134e (`call 0x451d40`) | `e8 ed 09 00 00` (derived; check at runtime) | Cave: callback **BuildPalettes(generator)**, then jump to 0x451d40. Text is complete and (list, slice) final |
| 0x41889d (`mov rax,[r8+0x1df0]`) | `49 8b 80 f0 1d 00 00` | `call` cave + 2 NOPs: rax = per-node text if set, else original. Survives `0x418840` (TerrainLod, season) |
| 0x441bd4 (`shl edx,0x11; or edx,eax; mov [rcx+0x640],edx`) | `c1 e2 11 0b d0 89 91 40 06 00 00` | `jmp` cave: as before, plus `palette[node index] << 19`. Index at [rcx+0x574]. Callers are nodes only: 0x418dfb, 0x4270f2 |
| 0x451056 (`call 0x450800`), if needed | `e8 a5 f7 ff ff` | 5 NOPs: skip the split when over 32 lists |

**AddExtras:**
- Set a fake terrain stub: stub+0x68 = scene, stub+0x1e58 = the real byte, stub+0x80+i*8 = fake layer object i (texture pointers
  at +8+slot*8; bigdetail mode at +0x110).
- Point generator+0x190 at it, call `0x454630(gen, 16+i, typeIndex)` per extra layer and type, and put it back.
- Later code looks layers up by key, so extra keys are ignored by the scene-wide passes [I]; the first run must confirm it.

**BuildPalettes:**
- For each palette, rewrite the base header's `case N:` blocks with (list name, sampler, slice) from generator+0x30, using
  BC5 or DXT5 normal lines to match the format.
- Fill a palette descriptor block (16 x 0x1a0), either with `0x2178a0` on an engine material or from the manifest by hand.
- Write node+0x1e8, node+0x1f0, and the palette table. Writing both covers either task order [I].

**Rules:**
- Text lives in our memory and is never freed. A string object is 0x20 bytes: copy the base object, then set +8 char*, +0x10
  length, +0x18 capacity. `0x7122a0` reads +8, +0x10, +0x1c.
- Callbacks run on a load worker: no game API calls, direct memory and RVAs only, catch everything.
- Arm only around the world's Scene.Read, since interiors and scratch scenes go through the same generator.
- Add `terrain_palettes.bin` to TerrainShaderCache's KeyFiles. **Otherwise a palette change reuses stale shaders with the same
  keys**, the known red-ground trap: the header compare in `0x42d3b0` does not see palettes.
- Textures come from `Texture.GetFromResource(name).Pointer` before the load, and the pointers must stay referenced.

### Builder side: `native_ground.py`

1. **Solver per node:** demand = area-weighted native layers of tiles overlapping the node + its settlements (required first,
   native slot params) + overlay roles (road, rock, beach, sea floor). Pick up to 16 (11 while flora slots stay). A dropped
   layer folds to its nearest kept layer, the same decision on both sides of a border.
2. **Weights:** paint to the node's own slots with `to_weights`; apply the border-band rule from Q2.
3. **Output:** `terrain_palettes.bin` (palettes, node-to-palette table).
4. **Keep these scene-wide, not palette-relative:**
   - **PHYM** (per-vertex physics) indexes scene-wide layers' physics materials ([V] layer+0x130). Write them by material.
   - **Mesh blend** samples scene-wide layers. [M] Today's 16 summer slots have none flagged, so it is idle in summer.
5. **Gate:** extend `ground_stats.py` to the area share in section 1, per node, and fail a build under a threshold.

**Flora slots:** 5 of 16 slots are `is_flora_layer` [M], and `0x442100` keeps them from texturing on any node, so the budget starts
at 11. Freeing them means giving their flora to textured layers, or overriding the usage ints per node. Do this second.

## 6. Risks

| Risk | Consequence | Handling |
|---|---|---|
| List limit (32) | Compile error or wrong list | Count at build; 0x451056 NOP or prune |
| Stale shader cache | Wrong textures, or red ground | Stamp key above |
| 1.46 GB more video memory | Paging on low-VRAM cards, unknown on this machine | Measure in experiment 2, prune to picked textures |
| Source textures stay loaded beside arrays | Possible double cost [I] | Measure in experiment 2 |
| Node borders | Straight seam where palettes differ | Builder rule + gate |
| Worker-thread callback | Crash on load | Same pattern as FloraStream, NavmeshImportPatch; catch all |
| Season switch re-enters the generator | Palettes for other seasons need their blocks | Rebuild in the hook; summer first |
| Patch site reads unread | Extra keys in +0x30 upset a pass | Experiment 2 |
| Steam update | Stamp changes, feature off | Stamp check. Git log already shows a v1.5.6 beta update undone once |
| First-load compile | Up to 75 s (16x16), 5 min (32x32) | Once only, behind the load screen |

## 7. How close to "exactly vanilla"

- **Texture identity:** nearly exact (section 1). 99.6 % of battle-tile ground keeps its native diffuse on today's grid; the
  remainder folds to the nearest texture.
- **Layer parameters:** exact per slot, since tiling, flags, parallax and detail maps are compiled per palette.
- **Settlements:**
  - Town and castle layers of at least 3 % area fit every 3256 m node, at most 15 of 16 slots.
  - All settlement kinds at 3 % fit 68 of 111 nodes, before any countryside. Those nodes need the 32x32 grid: 317 of 318 fit.
- **Still not vanilla:** the textures alone do not close the gap:
  - **Weight resolution:** ours are level 9, about 6.4 m per texel, against about 1.6 m natively. This is probably the most
    visible remaining difference. Raise it near towns (TERRAIN_LAYERS.md) or use 32x32 (3.2 m).
  - Native tiles still end at noisy seams, and overlays are ours.
  - Mesh blending keeps scene-wide layers.
  - Native layers with no `<textures>` in the summer block are about a third of some scenes' area (vlandia_town_e). They
    probably inherit from their material [I], so they were counted by name only.

## 8. First in-game experiment

**Goal:** prove one node can draw different textures from its neighbours, through the engine's own compile and cache.
No world rebuild, no extra textures, no palette file. About 15 minutes of running, on today's world.

**Switch:** `terrain_palette_test.txt` in the module folder, `4 6 3`: node x, node y, source slot.
- Node (4,6) holds Sargot (town_V1 at 15778, 20705).
- Slot 3 is ng_sand. Slot order: base_soil, rock, town_blades, sand, earth_steppe, road, grass_flat, settlement, forest_floor,
  dry_grass, short_grass, meadow_grass, flora_boost, trees_conifer, trees_dry, trees_broadleaf.

**Patch** (stamp 0x6ac88eb2): 0x1ccb25, original `e8 46 07 26 00` (`call 0x42d270`), rcx = terrain. Replace with `call cave`:
```
51                push rcx
48 83 ec 20       sub rsp,0x20
ff 15 <rel32>     call [callback]       ; delegate kept alive in a static field
48 83 c4 20       add rsp,0x20
59                pop rcx
e9 <rel32>        jmp 0x42d270
```
This site runs after terrain creation and before the shader prewarm [V, 0x1ccb04 then 0x1ccb25].

**Callback(terrain)**, try/catch everything:
1. Skip unless terrain+0x14 and +0x18 are 16 and float terrain+0x1c is 3256.
2. str = *(terrain+0x1df0); text = *(str+8), length *(int*)(str+0x10). Write it to `terrain_header_dump.txt`.
3. Rewrite the text. In each `get_terrain_*_texture` and `get_terrain_detail_normal`, take the source slot's case body. Expected
   form, from the strings at 0xb11e88: `case K: ... value = LIST.SampleGrad(SAMPLER, float3(tex_coord, SLICE), dx, dy);`. Copy its
   LIST, SAMPLER and SLICE into every other case. Leave a function alone if the source has no case. Check the dump first; the
   exact whitespace is not known.
4. AllocHGlobal the new chars and a 0x20-byte copy of *str; set +8, +0x10 = length, +0x18 = length + 1.
5. node = `0x19e070(terrain, 4, 6)` (delegate). *(node+0x1e8) = new object. *(int*)(node+0x6c0) |= 1 << 19.
6. Log the node pointer, old and new key, and text lengths.

**Run:**
1. Check C: free space first (see the end of this document).
2. Delete `...\TerrainShaders\CalradiaWorldEngine\cwe_naval_full`, its `.cwe_stamp`, and `SceneObj\cwe_naval_full\ShaderCache`.
3. Start the world without the switch, then with it. Stand at the same spot near the node edge x = 16280 (node 4/5 border,
   y 19536-22792), at Sargot's side, and take a screenshot both ways. Record 30 s of frame time both ways.
4. Second run with the switch on: same load, no compile.

**Pass:**
- A straight edge exactly on x = 16280: sand-textured ground on the node 4 side, normal ground on the node 5 side.
- Log shows the callback ran once, with bit 19 set.
- shader_mapping.bin grew, with a record carrying the new key. A few new `.sacx` files, about 1 per pass that differs.
- No shader-error box, no red ground. No crash on a second world load.
- Frame time unchanged within noise at the same camera.
- Second run: no new `.sacx`, file times unchanged. Switch off: normal ground.

**If it fails:**
- Ground unchanged: the key or text landed too late or was overwritten. Log node+0x1e8 and +0x6c0 again 5 s after load.
- Crash in `0x7122a0`: string object layout. Black or wrong ground: the rewrite changed a normal's format code, so limit it to
  the diffuse function.
- Compile error: read the dump and the engine log, and diff against the original text.

**Experiment 2 (after that):** AddExtras with about 30 native textures not in today's palette, assigned to node (4,6). Checks: extra
keys are harmless; list count; video memory before and after (is it 1x or 2x the array size?); whether the fake layer object
works, and whether `ModuleData/terrain_materials.xml` loads from a module ([V] the path is module-relative at 0x144fce; only
Native ships one; iteration over modules is unread).

**Experiment 3 (pilot):** 3x3 nodes round Sargot from the builder, photo-compared with native, per [[polish-sargot]].

## 9. Rough estimate

| Step | Days |
|---|---|
| Experiment 1: code and run | 1 |
| Runtime: hooks, extras, palette text, descriptors, switches, stamp | 3-4 |
| Builder: solver, slot painting, border rule, PHYM, gate | 4-6 |
| Pilot round Sargot, photo compare, fixes | 2-3 |
| Whole map, video memory pruning | 2-3 |
| **Total** | **12-17 working days** |
| Optional: 32x32 grid and finer weights (largely built; memory and build time are the cost) | 3-5 more |

## 10. Not read or not settled

- The render code that binds the lists, node+0x1c8 (a vector copied from terrain+0x100 by `0x418894`). I assume all lists are
  bound at t96+i, which the bytecode's registers support.
- Task order of generator and `0x42f050` inside `0x426730`. The design writes in both places so it does not depend on it.
- Whether source textures are released after the arrays are built.
- Purpose of the power-of-two split.
- Coverage figures sample native weights at 65 px per node and treat tiles as equal-area squares. They exclude sea and overlays,
  and "scale" was compared as the XML's text.
- This machine's video memory.

**Disk warning:** C: had 124 MB free during this research, with the file system returning "No space left on device" (2026-10-31).
This research wrote only a few MB, so it did not cause that; I did not look for the cause. It must be cleared before any build or
experiment, because compiled shaders and crash dumps both write there.

## 11. Builder design and what the experiments changed (S1, 2026-10-31)

Tags as above. Measured offline with the section 1 method (it reproduces 99.6 % at 16 slots, worst 10 %: 98.7 %). Game figures are from
the perf lane's runs of `TerrainPaletteTest.cs` on build 56.

### Corrections

- **Section 1's 99.6 % needs three things the table doesn't price:** 16 textured slots (today 11), weight slices for them, and flora
  no longer tied to textures. Section 5's budget of 11 is not reachable as written either; see "Flora" below.
- The 32-list limit is not the only one. **Weight slices are already full:** 2,022 live, 1,900 of them in the level 9 list against 2,048
  a list; 176 node-roles already fold to stay under budget. [M] 472 are masks, 1,550 textured, 7.7 textured a land node.
- The experiment needs `terrain_ring=0`: the ring's commit `0x431240` -> `0x418840` -> `0x441aa0` resets text and key. The full design's
  hooks at 0x41889d and 0x441bd4 cover it.
- A second call site: `0x4c3515` in `0x4c32a0` (script native 0x35b) also calls `0x42d270`.
- Task order is settled: `0x1b7fe0` -> `0x426730` runs generator `0x450ec0` then `0x42f050`, and `0x1ccb25` runs after [V; the wait is
  [I]]. So one hook before `0x42d270` sees final text, and writing "in both places" is not needed for the first load.
- Cache path: `ProgramData\Mount and Blade II Bannerlord\Shaders\TerrainShaders\...`.
- Node+0x1f0 is not rewritten by `0x418840` [V]; a per-node descriptor block survives TerrainLod.
- Flora slots have empty `case` bodies. A palette must never take one as a source (black ground, seen in the first `all` run).

### Experiment 1 results

Passed through the engine's compile and cache: one node drew sand, with a dead-straight line at x = 16280 (top-down shots), key
0xDE3 -> 0x80DE3, **2 new pixel shaders a node**, nothing new on the next run, frames unchanged within noise (26-32 ms). Remaining brown on
that node is the slot's albedo factor, which lives in the descriptors, so it needs the per-node block (launch queued).

**Second world load: passed** (build 56, `all`, `play:saveload`, real pace, ring off). The world reopened with the player 0.3 m from the save and exited clean. Both loads log
256 nodes patched, 11 slots, 11 settings blocks; the second compiled nothing. Ground the same before and after, no black or red, in shots at the player only. The check at +180 s
wasn't reached. So builder code may assume the swap. (The earlier `play:saveload` crash in `CultureAtmospheres.End` had no switch on and is fixed, S2 817b8929.)

### First-load cost and caching

- [M] All-256 with 16 shared texts: 318 shaders, last one 102.7 s after the patch, load 2 min 37 s against 63 s from cache (+94 s, once).
  [M] Empty cache, all 256 keys per node: last shader 129.3 s after the patch, 312 files. The next load compiled nothing. 32x32 about 4x, unmeasured.
- Sea and repeated nodes share a palette, so the solver cuts compile by reusing palette ids.
- **The cache can be shipped, but cannot survive a world build in general.** [M] A restored cache with its stamp compiled nothing.
  `.sacx` files are DXBC, not driver code. [V] The header string "124170" is a constant in TaleWorlds.Native.dll (file offset 0xae2e2f),
  so it isn't machine-specific; a game update probably invalidates it [I]. A rebuild changes the weight table in the header text, and
  `0x42d3b0` then drops the cache [I].
- **Player:** the release ships the cache (`terrain_cache.pack`), restored on first load for default settings, so no compile. Needs a content
  id written by the builder in place of file times in `TerrainShaderCache` (an install changes the times). Low shader quality probably means
  separate variants, which compile once [I]; low-quality layer textures change the header (`terrain+0x1e58`, setting not traced), which wipes
  the cache and compiles once [I].
- **Us:** every world build pays once.

### Flora: the design's main change

[M] 60.3 % of native ground bears flora: 30.3 % from textured layers with meshes, 30.0 % from texture-less flora layers. Today's
`convert()` paints both as our textured flora roles, so the role's texture covers the native one, which is much of today's 39.9 % [I].

Keeping those four roles textured, with one texture a node each, gives only:

| Flat slots + 4 flora-coupled slots, flora patches as today | Texture kept | Worst 10 % of nodes |
|---|---|---|
| 4 | 52.6 % | 28.6 % |
| 5 | 57.4 % | 34.9 % |
| 7 | 64.1 % | 43.9 % |

Only 54.1 % of flora ground sits on its class's top texture in a node. Palettes alone do not reach vanilla.

**Decision: do what native does. All flora goes on masks** (`is_flora_layer`, no part in the blend), and textured slots carry only texture.
`short_grass`, `dry_grass`, `forest_floor` and `meadow_grass` become masks with their meshes unchanged; the path exists (`convert(flora_masks=True)`,
town_blades). This also removes the flora-patch mottling of today's roles. Flora density is still gated by `ground_stats`.

| Stage | Slots | Texture kept, uniform per node | Worst 10 % |
|---|---|---|---|
| Today's scene-wide palette | 11 | 39.9 % | |
| **1:** flora on masks, 9 masks | 7 textured | **91.3 %** | 81.5 % |
| **2:** trees to entities (S5's cells), forest_floor folded | 11 textured | 97.5 % | 93.7 % |
| **3:** flora_boost and blades merged per node (if ever needed) | 12-14 | 98.2-99.1 % | 95.3-97.6 % |

Overlays (road, rock, settlement, sea floor) share these slots, so a node with all of them has 3-4 fewer for native textures; the figures above exclude
overlays, as section 1 does. At 4 textured slots the share is 78.4 %, at 5 84.1 %, so that loss is real on such nodes. The pilot measures it.

### Weight slices

[M] Mask slices rise from 472 to about 1,030 (the four roles use 556). That leaves about 1,020 for textures in one list: under 87 % kept, ignoring
overlays. Textured slices by area, map-wide: 1,000: 86.7 %; 1,400: 94.1 %; 1,576: 96.0 %; 2,000: 98.7 %; 2,400: 99.7 % (no per-node slot cap in these).

**So a second level 9 list is required.** [V] `0x4548b0` keys weight lists by (format, w, h, sublist) and writes sublist 0 at `0x4549e2`
(`c7 44 24 3c 00 00 00 00`). The split at `0x450800` already makes further sublists, but only from 1024 px up. [V] The shader reads each layer's list and slice from
`layer_weightmap_indices`, then switches on a case per list, so a node's weights can span lists. Patch: `CalradiaWorldEngine/src/TerrainWeightLists.cs`, switch `terrain_weight_lists.txt`
(slices a list), sublist = maps filed so far / slices a list, below 1024 px. Written, unproven until run: below 2048 the switch divides the live world's lists, so no new world is
needed to test it. It costs one register per 2,048 slices and about 256 KB of video memory a slice:
about 2,600 slices is about +150 MB over today. With the 0x451056 NOP (14 + 3 lists), the 32-list limit is no longer tight.

### Builder (`native_ground.py`, switch `--ground-palettes`; off = today's path untouched)

1. **Global texture ids.** id = (diffuse, normal, scale, parallax, albedo factor and mode, flags) from the native `<layer>`, so two scenes using one texture with
   other settings are two ids. Overlays and settlement ground get ids too.
2. **Split `convert()`.** Textures: per-scene layer coverage (no roles), cached per scene as `scene_roles` is. Flora: mask roles only, as `flora_masks`.
3. **Solver, per node** (replaces `allocate`). Demand from the existing 129 px rank pass, by id, with its node's overlays and settlements required first. Greedy by
   area over the whole map within the slice budget, per node within its textured slots. Dropped id: nearest kept by mean albedo and same physics material.
4. **Paint.** `Painter.paint` keeps R = 16; `pal.slot[...]` for overlays becomes a per-node lookup, and `scene_cov` remaps scene layers to slots by the node's table.
   `_write_node` is unchanged apart from `pal.textured`.
5. **Borders.** Coverage is one field in ids, so a texel's texture is the same either side. An id kept on one side only fades to its fold target over a 64 m band on the kept side,
   so both sides show the same id at the line. Tiling is world-space [I, today's shared slots show no border seam].
6. **PHYM** by physics material, indexing any of the 16 scene-wide slots (masks included) that holds that material. It no longer follows the texture slot.
7. **Scene-wide `<layers>`.** 7 textured slots hold the map's most-used ids; the masks' flora is unchanged. Mesh blend is idle in summer (section 5).
8. **Output.** `terrain_palettes.bin`: id table with texture names and settings; node -> palette; palette -> 16 ids. In `TerrainShaderCache.KeyFiles`.
9. **Gates**, failing the build: the section 1 share per node and overall; border mismatch 0 along every node edge; ground_stats flora density by region; slice and list counts
   computed the way the engine does (1 bits of each class's slice count, or the sublist rule); every palette source has a textured case.

**Runtime descriptors.** Node+0x1f0 gets a block of 16 x 0x1a0 per palette, copied from the source slot for textures already in the world, and from `0x2178a0` on a fake layer
for extras (experiment 2). The `settings` launch proves the copy.

### Order

1. Queued launches, on build 57: off shot, `settings`.
2. Weight-list launch with `terrain_weight_lists.txt` at 512: ground unchanged, extra lists in the header, no crash.
3. Experiment 2: extras, list count, video memory (section 12).
4. Builder, pilot on 3x3 nodes round Sargot with a photo compare.
5. Whole map, then the cache pack.

### Still open

- Rectangular weight patches: about 690 km of long straight non-road edges by a rough census, real field edges included. The off shot decides whether they need
  cleaning before palettes, which would make them more visible.
- Whether a mask role's flora matches a textured role's density and placement over the whole map; the gate will say.
- This machine's video memory, and the setting behind `terrain+0x1e58`.

## 12. Extras: real engine materials, no fake layers (S1, 2026-10-31)

All [V] from the disassembly unless tagged. This replaces section 5's AddExtras and BuildPalettes hooks. Code: `CalradiaWorldEngine/src/TerrainPalettes.cs`, `tools/world/terrain_materials.py`.

**The engine already reads terrain materials from every module.** `0x144df0` loops over the module list (`a global's +0x888`, 0x20 bytes a path), appends `ModuleData/terrain_materials.xml`, and for each `<terrain_material>`
allocates 0x3d8 bytes, runs `0x214080` and the same parser the scene's layers use (`0x214680`), and files it by name in a map (pointer at `0xd9e1a8`; tree root at +0x10, children at +0 and +8, name string at +0x20, material at +0x40). So
**a module can ship the extras as a plain data file**, and they are real materials with textures looked up by name. Whether our module is in the list is what experiment 2 checks first [I].

**Objects the terrain uses:**

| Object | Made at | Holds |
|---|---|---|
| Material, 0x3d8 bytes | `0x214080` + `0x214680` | Names of textures (0x48 a type), settings; parent at +0x3c8 (a season's parent is the layer's summer material, `0x218280`) |
| Layer holder, 0x48 bytes, `scene+0x99490[i]` | `0x40cc77` | Material per season at +8 + season*8. `scene+0x342c` is the current season |
| Terrain layer, 0x158 bytes, `terrain+0x80[i]` | `0x428606` | Vtable `0xae8238`, 7 texture pointers at +8 (`0x62b10` clears, method 1 at `0x62ca0` fills from a material). What `0x454630` reads |

**Extras at runtime, hook at `0x451039` (before the weight maps):** for each extra, a terrain layer object as `0x428606` makes one, on the season's material; the terrain pointer at gen+0x190 swapped to a stub holding the scene, the low-quality byte and those objects; `0x454630(gen, 16+i, 0..5)`; swapped back. The rest of the generator treats them as textures in the lists.

**Palettes, right after the generator's text is done (`0x45134e`):** (list, slice) from the map at gen+0x30, checked against the world slots' cases in the text first (nothing is done on a mismatch). Each palette's text comes from the engine's own text, with the slots' cases written in the forms `0x452350` writes. Normals have three forms, by format: BC5 `.rg`; DXT5 with texture flag +0x2e0 bit 0 `.ag`; else `.xyz`. 3 of 6,891 native layer blocks flag `use_dxt5_normal`. Descriptors from `0x2178a0` on the season's materials, all 16 slots, since `terrain+0x1f0` is only refilled after this point.

**Nodes:** `0x418840` runs for every node after the generator and on the ring's commit. A cave at `0x41889d` gives our terrain's node its palette's text and block, and a cave at `0x441bd4` adds the palette id to the key, by node x and y at node+0x18 and +0x1c (read from `0x42f29a`; the node constructor's callers weren't traced, so the calls of `0x42d270` check every node took it and log the fields if not). So a season change or a ring commit keeps the palettes.

**Interaction with the weight lists:** `TerrainWeightLists` applies first, and this cave jumps to whatever the call site held. So both patches can be on.

**Leaf callers keep registers across the call.** `0x441aa0` touches only rax, rdx and memory, and its caller at `0x4270f2` keeps its node loop in r8, r9 and r10 across it. The first key cave wrote r8 and r9, which crashed at `0x427103` on the first season switch with palettes armed (2026-11-01). A cave in a leaf keeps every register the original kept.

### Experiment 2 (no world build, on the live world)

`python -I tools/world/terrain_materials.py experiment2 <Modules> <out>` writes `terrain_palettes.txt` and `ModuleData/terrain_materials.xml`: 28 native textures that today's palette lacks; node 4,6 and node 5,6 draw 11 of them each on today's weights, the other 6 only sit in the lists. Passes if the ground changes at those nodes' borders (the textures will look wrong: today's weights are painted for other textures), logs show 28 registered and the 2 nodes patched, and a second load compiles nothing. Remove both files after; the cache stamp sees them go.

## 13. Live season switch: stale node shaders (S1, 2026-11-01)

**Symptom** (build 57, no palettes): after a live switch, saturated blue ground in spring and winter; summer and autumn look clean. Offline; the patch below has not run.

**Cause.** `0x322dd0` runs at every terrain draw and looks up two per-node maps, subobject+0x590 and +0x5c0, keyed (rsi, material r14, flags r15d). The shader key at subobject+0x640 is read only on a miss (`0x323699`, `0x323933`). Only the constructor (`0x441d0d`) and destructor (`0x44207e`) were found touching +0x5c0, and the flags are not the season. `0x450ec0` rebuilds text and arrays on the switch, so a node already drawn samples its old slices in the new arrays. Keys read at draw without a map (`0x4489f1`) are not affected.

**Evidence.**

- Specular maps are saturated blue (about 0,40,240) and share the DXT1 2048 list with the diffuses.
- `0x456190` rebuilds the set at gen+0x150 per season, and that set is filed first (`0x450f47`). In spring `ng_earth_steppe` joins it, so diffuses and speculars in t96 shift by one (shaders 12 and 135, key 0xffb). Base soil's summer diffuse is slice 12, which holds `ground_drygrass_a_s` in spring. Grass_flat's summer slice 1 holds `ground_grass_stone_b_d`, the spring foreground.
- The winter foreground is `snow_a_footprint_d`. No winter shader has ever been compiled, so winter's order is inferred.
- Blue pixels projected on the weight maps at valley_edge (spring): base soil 0.79, grass_flat 0.28 against 0.61 elsewhere, meadow 0.04 against 0.20. Blue is base soil left uncovered.
- Shader cache times: one switch into spring compiled 12 shaders, against about 100 at a load in spring. Winter switches compiled none.
- Autumn keeps summer's diffuse slices, so it only looks clean: its tiling is summer's (forest 0.1 for 0.2), and summer's BC5_1 sits on t112 where autumn's is on t113.
- Loads are right: text and arrays are built together before the first draw. Spring differs from summer only on `ng_earth_steppe` and `ng_road`, so a spring load is meant to look like summer.

**Patch, `TerrainSeasonShaders.cs`** (switch `terrain_season_shaders.txt`): a call at `0x323554` (`mov [rsp+0x58], rsi`) puts the season bits from the node's key into r15d at bits 21 and 23. The masks at `0x323445` and `0x32344a` always clear those bits, and from there r15d is only the map key. Each season gets its own entries. Nothing is freed during a draw, and going back to a season reuses its shaders.

**Cost, unmeasured.** The first draw of a node in a season compiles unless the terrain cache has it. Section 3's 116 shaders took 33 s, so a shipped cache pack should hold all four seasons.

**Palettes.** Per-node text is also read only on a miss, so a palette world has the same fault and takes the same patch. Palette ids stay in the key at bits 19 and up, and the season stays at 17 and 18.

## 14. What binds the terrain shader cache, and the pack (2026-11-01)

Static reading plus perf's Pairs cache from build 57, no game run. [M] measured on files, [V] read in the engine, [I] inferred.

**Our stamp binds the compiled shaders.** `.cwe_stamp` holds name, length and write time of scene.xscene, scene.xscene.baked, terrain.bin, terrain_palettes*.txt
and terrain_materials.xml. Any touch drops that module's `TerrainShaders\<module>\<scene>`, including a flora-only rebuild or an install.

**The engine's header check does not.** [V] `0x42d3b0` runs at load and at the end of the season rebuild (`0x42718f`). It regenerates a blob (`0x40ccc0`) and compares it with
`SceneObj\<scene>\ShaderCache\D3D11\terrain_shaders_header_data.bin`. On a mismatch it logs "Terrain shader cache is old.", clears .sacx, .txt, .sack and .bin in that scene folder only, and rewrites the header.
- [M] Blob: layer count, node count, per node 4 x usage word and 16 weight levels, then per layer and season 0x210 of constants with texture sizes: 8 + 256 x 80 + 16 x 4 x 528 = 54,280, the file's size.
- All four seasons are in it, so a switch doesn't trip it. Texture slices aren't, which is why a stale cache could draw red ground.
- ProgramData is cleared by `0x1d7330` instead, when `0x1d96a0` rejects shader_mapping.bin (first u32 = version 0x783, which is not a count) or a file-time test fires under a setting at +0x620, not traced.
- Records are 36 bytes after a 14-byte head; their number is (size - 14) / 36.

**Module:** [M] none of the 312 Pairs files holds a module, scene or path string; mapping pass hashes match between modules. So a cache should work under another module's folder [I].

**Shaders by region: [M] the header gives every node's key.** Key low 16 bits = the node's usage word & that season's textured-layer bits. Pairs: 56/56, 56/56, 48/48 and 56/56 masks equal the masked header words
(summer also has key 0). So the builder can list node to keys per season; palette ids add >> 19.

**Passes:** three pass types, two records each. [M] From one spot, a load compiles all three for every node's key. After a switch, two types compile for every key and `dd47` only for 13 of about 50 keys, probably the ones in view [I]. So first-sight compiles are real after a switch; in the load season they aren't shown.

**Native pack format.** [M] Vanilla scenes ship `SceneObj\<scene>\ShaderCache\D3D11\compressed_shader_cache.sack` beside the header, and ProgramData holds an empty mapping.
[V] `0x1efbd0` is `rglShader_manager::read_compressed_shader_cache_package`, reached from `0x1d8de0`, called at `0x42d2fe` right after the header check. Sack head: u32 38840, u32 1924, u32 1030, then 36-byte records.
Open: the format, what writes it (`0x1f0960`, via `0x1dd6f0`, is a candidate), and the version: `0x1d9380` compares 0x783, and 1924 = 0x784 sits in the sack I read, possibly the rolled-back DLL against 1.5.6 data, or the wrong field.

**Other engine pieces, not traced:** `CompileAllShaders` (option read at `0x1d75a8`). `MissingEffects/` (`0x1dbec0`, reached from six callers) writes an xml of shader_name, node_season_data_combined, system_flags, material_flags and vdecl, which looks like the engine's own list of missing variants.
Config names: `keep_shader_cache_on_module_change`, `shader_cache_always_valid`, `clear_shader_cache`, `invalidate_temp_shader_cache_of_scene`.

**Design, approved 2026-11-01:** a content id written by the builder replaces file times (per-node words and levels, layer blocks, palette file, materials, weight lists, DLL stamp), so flora, entity and height rebuilds and installs stop wiping. A pack, native `.sack` first and zip-and-restore as fallback, made by a game fill run at the end of a release build. A world that fails the id check compiles as now and logs why. Prewarm on the load screen with a count, the same code as the fill run. Settings get an offline read only.

## 15. Flora masks apart from texture weights, for 16 textured slots (2026-11-01)

The user's decision is 16 ground textures. Static reading; the caves and the builder switch are written and unrun in the game.

**Why more slots aren't enough by themselves.** [M] Fixed solver on 9 mini-world nodes (98-179 native variants and 34-54 diffuses a node), from the real rank data:

| Textured slots | Exact | By diffuse | Worst node, exact / diffuse | Mean colour off, of 255 |
|---|---|---|---|---|
| 7 | 44.0 % | 63.2 % | 12.3 / 41.1 | 8.1 |
| 11 | 53.2 % | 79.9 % | 25.0 / 71.4 | 5.1 |
| 16 | 61.4 % | 87.7 % | 38.9 / 80.7 | 3.2 |

These replace section 11's 91.3 % at 7 slots, which averaged over tiles, counted one diffuse as one texture and left out overlays and sharing. Seam figures and 1628 m nodes need the painter and are still to come.
[M] Native: across 406 scenes, a node's most layers is 15, most often 8-10. Pixel shader size grows about 2.2 KB a layer (23.6 KB at 8, 28.5 KB at 11).

**The engine.** [V] `0x3E6950` (flora placement: the load's workers via job `0x3F0AE0`, and the near tier) reads a layer's weights only through two images:
- Coarse, node+0x7a0 (`0x3E74D7`, and `0x3E87DD` on the virtual path): 8 x 8, each cell the largest texel in it (`0x419470`). None skips the node for that layer. Point sampled against a threshold.
- Fine, node+0x720 (`0x3E77BA`): bilinear, clamped, through `0x2CB370`; format 12 reads +0x54 format, +0x5C and +0x5E size, +0 bytes.
- The GPU upload reads node+0x720 itself (`0x4548B0` at load, `0x455650` at a season rebuild), so the texture's weights and the flora's mask can differ. No `+0x878` usage read inside placement.

**Runtime: `TerrainFloraMasks.cs`.** On if `terrain_flora_masks*.bin` is in the module. Calls at `0x3E74D3`, `0x3E87D9` and `0x3E77B6` give placement our image records for our terrain's nodes (node+0x10 against the terrain from `TerrainPalettes.OnGenerator`, then at = x * nodes-a-row + y from +0x18 and +0x1C). The caves read only their block and an unmanaged table.

**Builder: `--flora-side-masks`,** with `--ground-palettes`. All 16 scene layers are textured and keep their meshes, as native's textured flora layers do. The masks go to `terrain_flora_masks_<world>.bin` (`write_flora_side`). A node's weight maps and usage hold only what it draws. `ground_stats` reads the side file over the weight maps. Non-palette nodes also take flora from the file.

**Cost.** Up to 16 slices a node at 256 KB: at most about 1 GB of video memory against about 490 MB today. Over 2,048 slices needs `terrain_weight_lists.txt`, still unrun in the game. Masks in RAM match today's (kept for the near tier); texture images stay too, for season re-uploads.
**Video memory, 8,188 MiB card:** 6.6 GB four-season peak + at most 0.5 GB weights + at most 1.46 GB textures = about 8.6 GB worst case, over the card. Needs a measured number before the whole map; ways down are picked textures only, the 1K path (`terrain+0x1e58`, setting untraced), pruning normal and specular.

**Tests in order:** mini build with the switch off, byte-identical; mini build on; the same world's masks in terrain.bin against on the side, shot pairs at the same spots; pilot in CWEShadow.

**Results, 2026-11-01.** [M] Mini world, 9 palette nodes, 16 slots largest first: exact 77.7 %, by diffuse 88.6 %, worst node 59.6 %, colour off 3.1 of 255 (the table above predates the overlays joining their textures). 1628 m nodes would give 90.3 / 94.8, at 196 textures against 85. Flora: masks in terrain.bin against side masks, all 42 gated regions identical in every flora column, 10/42 pass on both. An earlier 0/42 was ground_stats counting side-mask layers as textured.

**Whole map, ranks only, no world written.** [M] 256 nodes, 130 of them wanting over 16 textures. Exact, whole map / busy nodes:

| 16 slots | Exact | Off by 20+ of 255 | Off by 40+ | Rock to non-rock, % of ground | Extras, MB |
|---|---|---|---|---|---|
| Largest first | 93.0 / 86.2 | 1.54 / 3.03 | 0.19 / 0.38 | 0.76 / 1.50 | 846 |
| Last 4 by look | 92.5 / 85.3 | 0.89 / 1.76 | 0.07 / 0.13 | 0.38 / 0.74 | 922 |
| Last 4 by look, budget 800 | 92.5 | 0.89 | 0.07 | 0.41 | 759 |
| Budget 600 | 92.4 / about 85 | 1.00 / 1.96 | 0.12 / 0.24 | 0.45 / 0.87 | 592 |
| Budget 500 | 91.5 | 1.17 / 2.26 | 0.13 / 0.25 | 0.57 / 1.09 | 495 |
| Budget 400 | 88.2 | 2.01 | 0.70 | 1.78 | 394 |

"By look" means the slot goes where area x how far the fold looks cuts most; a look distance uses mean colour plus a step for another texture, role or physics, so it can't see a pattern difference. The whole-map texture list is one season at a time, resident together, because arrays are created whole. 2,678 slices at budget 600 needs `terrain_weight_lists.txt`.

**Seams.** [M] Bands per source took borders from 6.12 % to 0.62 %, worst 3.84 %. [V] What's left is the painter's own blurs seeing one window: the forest core's reaches 45 m. Palette nodes now paint 64 m past their borders (`PALETTE_MARGIN`). Unconfirmed until the next mini build.

**Sawtooth.** [V] The ~50 m stair is the region key on the campaign's ~51 m cells under a 200 m jitter; `--region-fine-jitter` breaks it, leaving a jagged edge, and moves ground_stats about 0.1. Hill shots on the live world at (26030,23000) and (25700,22500) show neither chevrons nor stair.

**Array rebuild.** [V] `0x453A60` queues a new array per list and drops the old reference before `0x4538C0` waits, so a switch's 800-900 MB spike is something else holding the old arrays (frame-deferred destruction is the likely one, unproven). Skipping lists unchanged by the season is the option to try; freeing first and per-season arrays are not. Needs run A's numbers.

**Fallback for the picks.** `PALETTE_LOOK = [0]` in `native_ground.py` puts every slot back on largest area. The coordinator accepted last 4 by look subject to the picture pair. Before the whole map, the settled figure at the worst spot has to fit the OS budget (about 7.18 GB) unless the paging test shows going over is harmless, and the 6.5 GB start needs remeasuring with S5's 31fc4abb. Budget 500 is the first thing to take if over: 0.9 point of exact ground against 600.

**Bands can agree on the wrong ground.** [M] Mini world, 2026-11-01: nodes (2,1) and (2,2) shared only the road under last 4 by look, so the whole 3.2 km band folded to road, a straight strip 64 m wide, 38 of 255 off native along it, while the seam figure read 0.19 %. Every build now prints `band_report`: how far a border's band shifts the mean colour, from what lies along that border (the ranks' strips). Worst band, painted: largest first 34.1; look 4 meet 0, 76.7; look 4 meet 2, 18.8; look 4 meet 4, 13.9. `PALETTE_MEET = [2]` gives up to 2 of 16 slots to a neighbour's textures, only where a band shifts over `PALETTE_PULL_OK` (6 of 255). Whole map, node means standing in for strips (the saved ranks have none): bands over 20 from 53 of 480 to none, 69 still over 10, textures from 663 to 597. Flat renders at the three worst bands, top-down and low view, show no band at meet 2. A game shot is still to come.

**Rock folds to rock.** [M] Node (7,7), 400 m worst box: 33 % of the ground is rock, and 94 % of it folded to brown soil at meet 0 and 2, because by mean colour that's nearer than the rock the node keeps. `LOOK_ROCK = [0.12]` adds a step between rock and anything else. Whole map: rock to non-rock 0.46 % of ground to 0.07 %, nodes over 1 % from 37 to 5, off by 40+ from 0.07 % to 0.17 %. Painted, the field keeps its shape and reads as rock in the low view, but darker and with more even dimples than native: the same tile at a darker tint, which is why 64 m patches in that box read further off (8.0 against 5.1) though it looks closer. `LOOK_ROCK = [0]` turns it off.

**Red-brown is the next thing to go.** [M] Probe of the band (2,1) N window: `plowed_field_a_d` (rusty fields, 0.1-0.3 % of a node) folds to `ground_grass_stone_a_d`, and `ground_soil_b_d` (61 % of the ground at the ridge) to `grass_a_d`. Red lost over 8 of 255 in 0.8 % of the window's 16 m blocks. Largest first folds the fields too, so neither the look picks nor the rock step cause that; meet 2 moved the soil's fold target from `ground_forest_b_d` to `grass_a_d`. Offline only: weighing hue x2 in the look distance takes red lost from 1.56 % of the map to 0.64 % and hue off by 10+ from 3.47 % to 1.79 %, exact unchanged, but off by 20+ rises from 1.28 % to 2.58 % (lightness now gives way) and bands over 20 from 0 to 14. Not in the code; it needs a paint first.

Same tint family: 2,244 source layers come from 116 diffuses, so several slots can hold one diffuse at different tints; a fold of grey to dark rock is often that. A per-node blended tint would be a later try.

**1628 m nodes (2026-11-01).** [M] Mini world, same ground, red-green x2 (`LOOK_HUE = [2, 1]`), meet 2, no reservation: town ground exact 66.7 % against 38.8 % at 3256 m, land 92.7 % against 82.6 %, off by 20+ of 255 on land 1.2 % against 4.0 %, worst band 11.7 against 21.1, borders 0.49 % / 2.69 % against 0.43 % / 1.44 %. Flat renders at the rust disc, the bottom disc, the rock field and the fields read as native in hue; the rust disc's 400 m mean is (112,92,54) against (114,92,52). Tuning at 3256 m never got near that: settlement weight costs land too much and leaves a straight line through a disc, and reserved slots remove the line but left the rust disc olive. Still wrong at 1628 m: small plowed fields (`plowed_field_a_d`), dark olive or green instead of brown.
Build: `--nodes 10 --node-size 1628 --verts 129 --weight-level 8 --ground-palettes 2,2..7,7`; 3 min warm, no stage assumed 3256. Costs on 36 palette nodes: 33 palettes against 9, 380 MB extras against 231, 515 textured slices against 144, about the same weight bytes at quarter-size slices. Whole map: about 9,600 slices or about 5 weight lists, 1,024 nodes (the 32 x 32 cap), textures at most 1,325 MB. Frame cost, shader compile and several weight lists are unmeasured.

## 16. Terrain lists and registers (S1, 2026-11-01)

[R] read from the code, [M] measured, [I] inferred.

**Registers.** [M] Lists take t96 up: 32 fit, to t127. [R] The loop at `0x455266` declares `register(t96 + n)` with no limit check. [M] `d3dcompiler_47` standalone (`ps_5_0`) compiles t127 and rejects t128. [R] The compile error path (`0x93bf3`) has a modal Retry/Cancel box; not traced that the terrain's compile takes that path. Not tried in game. A season switch rebuilds the text too (section 13), so an over-limit season could come up mid-game.

**The split.** [R] `0x450800`, called at `0x451056`: a list of 1024 px or more with n textures keeps the largest power of two and moves the rest to a new list of the same key with the next part number, until the top is 2 or less or nothing is left. So 64 is one list, 60 is four (32, 16, 8, 4), 63 is five. Below 1024 px lists aren't split. It has no limit check, and its purpose is not established: [I] hardware that pads arrays to a power of two. The engine skips the call on `scene+0x5e0`, meaning unknown. It stays: skipping it was built and dropped unrun.

**What the lists hold.** [M] Whole map at 1628 m, 1,143 extras, season 0, build 58's world, from a running game. Format 12 R8, 15 DXT1, 20 BC4, 21 BC5, 23 BC7.

| Kind | Slices per part |
|---|---|
| R8 256 | 1620, 2048, 2048, 1936 |
| R8 512 | 428 |
| R8 1024 | 32, 16, 8, 4 |
| DXT1 64 / 512 | 4 / 11 |
| DXT1 1024 | 64, 32, 8 |
| DXT1 2048 | 16, 4, 2 |
| DXT1 4096 | 8, 1 |
| BC4 64 / 512 | 1 / 15 |
| BC4 1024 | 32, 4, 2 |
| BC4 2048 | 4 |
| BC5 1024 | 32, 16 |
| BC5 2048 | 8, 4 |
| BC5 4096 | 3 |
| BC7 1024 / 4096 | 3 / 1 |

The load now logs this: `terrain lists, season N:` (`TerrainPalettes.ListCensus`). Other seasons not yet read. List counts jump with popcount, and each season files its own textures, so the seasons are a gate.

**Weight maps filed.** [R] `0x4548b0` loops over layers from 1 and tests only that the node's map pointer is non-null (`node+0x720`), so a node files layers - 1 and a blank map would count. [M] `terrain.bin`: 8,640 / 460 / 64 maps stored at 257 / 513 / 1025 px; 7,652 / 428 / 60 filed, as the census shows.

**The stub bug and the low-quality byte.** [R] `stub + 0x80 + layer * 8` holds 992 extras in the 0x2000 bytes first given, so 1,143 extras wrote 1,208 bytes past the block at every whole-map load. Slot 955 (extra 939) lies on `+0x1e58`, so a pointer's low byte set it. [M] Every square 2048 px extra then filed at 1024, per the census against tpac sizes: BC4 2048 = 4 (layers), BC4 1024 = 38 (21 + 13 + 4). So whole-map readings before a1cedaf3 are at 1024, and the mini worlds, with fewer extras, are at 2048. [I] About 1 load in 16 could get a zero low byte and ask for 35 lists; all 4 loads seen got 32. Fixed in a1cedaf3: stub sized to the extras, `LayerNumber` skips the slot, byte set on purpose (on past 939 extras unless `terrain_palette_2k.txt`). [M] Heap corruption (0xC0000374) on perf's table fix alone (52736f13): 2 loads of 3; with a1cedaf3 added: 0 of 3, full runs, no shader recompiled, census as above. A small sample, so attributed, not proven. The earlier crash at Native+0x7161F4 was the 16x16 renderer table, not this. The live module has no palette file and never reaches this code.

**The byte and settings.** [R] `terrain+0x1e58` = `terrain_quality == 0` on PC. The two strings compared at `0x42560a` read the same here ("AssetPackages"), and the console block at `0x42564e` is skipped ([X+9] = 0). With it on, 2048 square goes to 1024 (`0x454730`). [R] `texture_quality` sets a mip skip on one load path (`0x262420`: 0 skips 2, 1 skips 1, 2 none), and `0x931f0` copies the size at `+0x32c` from the D3D texture's description; its callers not traced. [M] Merging lists never adds any: the split's count for a + b never exceeded a's plus b's, for all pairs up to 599. So lower settings can't raise the count, and the top settings, the user's, are the worst case. Other branches of `terrain_quality` 0 and 1 in the generator are unread, and this world has never loaded on them.

**Padding.** [R] Filing dedupes by texture pointer (tree at `gen+0x90`), so a repeated texture takes no slice: padding needs other real textures of that kind. Weights: `--weight-lists-exact` stops if a level of 1024 px or more isn't a power of two, and the builder names the low-layer nodes whose real maps round it up. The builder's old estimate is gone; see below.

**The seasons are over the limit.** [M] Perf's three season loads on build 58's world, the same DLL and palette file, with the per-list logs. The game's season number isn't the engine's: game 0 spring = engine 3, game 2 fall = engine 1, game 3 winter = engine 2.

| Engine season | Lists | Registers | DXT1 1024 | BC4 1024 | BC5 1024 | BC7 1024 | BC4 2048 | DXT1 2048 | DXT1 4096 |
|---|---|---|---|---|---|---|---|---|---|
| 0 summer | 32 | t127 | 104 | 38 | 48 | 3 | 4 | 22 | 9 |
| 1 fall | 36 | t131 | 108 | 41 | 52 | 5 | 5 | 22 | 9 |
| 2 winter | 35 | t130 | 114 | 41 | 52 | 4 | 4 | 23 | 7 |
| 3 spring | 33 | t128 | 102 | 37 | 48 | 3 | 4 | 23 | 9 |

Weights are the same in all four (R8 256 7,652; R8 512 428; R8 1024 60). Winter alone has a BC7 2048. [M] All three loads stopped: the runner's 1,800 s stall limit, the log ending about 12 s after the census, and the main thread in every sample returning to `0x941f8`, just after `MessageBoxA` at `0x941f2` with flags 0x41015 (Retry/Cancel, error icon, system modal, topmost). That box's text wasn't captured, so the compile error itself is [I], from t128 being rejected standalone. So today any season but summer stops a whole-map load at a box, and a live switch could do the same.

**What a season files, offline.** [M] `terrain_materials.season_census` against the four logs: BC4 and BC5 exact in every kind and season; DXT1 1024, 4096, 64, 512 and BC7 1024 within 1; DXT1 2048 2-4 high (unexplained). Filing: the world's layers first, then the extras, dedupe by texture; five texture types, and the area map only at a non-zero `bigdetailmap_mode` (`layer+0x110`, tested at `0x454678`); square 2048 px extras at 1024 with the byte on. [M] All 313 filed textures carry the tpac's `for_terrain` tag.

**Why padding once can make another season worse.** A material names other textures in other seasons: 16 DXT1 1024, 10 BC4 1024, 8 BC5 1024 and 3 BC7 1024 are filed in fewer than four. So a count fixed at build time that lands on a power of two in one season misses or overshoots in the next, and one over (129) is two lists.

**The fill.** `TerrainPalettes.PadLists` (`terrain_list_padding`, default 1), after the extras, before the weights: each kind with `fill` lines goes up to its next power of two on real textures no palette draws, read live from the generator's tree, so it depends on no model and a season's fill can't touch another's. A filler already in the list adds nothing (the filer's dedupe), one of another size or format is skipped, so it can't open a list, and diffuse only is filed. The builder picks terrain textures with a full mip chain, those free in every season first, the most any season asks plus 8 (`pick_fill`): 104 on this world, as materials `cwe_fill_<texture>`, and square 2048 px ones file at 1024 with the byte on. `tools/world/palette_fill.py` adds them to a built world. Touching those files drops the compiled shaders (section 14).

Expected, from the logs above, not yet run:

| Engine season | Now | Fill alone | With weights at 64 |
|---|---|---|---|
| 0 summer | 32 | 27 | 24 |
| 1 fall | 36 | 28 | 25 |
| 2 winter | 35 | 28 | 25 |
| 3 spring | 33 | 27 | 24 |

[I] About 41-57 MB of array slices a season (0.67 MB a DXT1 or BC4 slice at 1024 px with mips, 1.33 MB BC5 or BC7); whether a filler's own texture stays loaded besides isn't read.

**The builder's gate.** The build stops if the worst season after the fill passes 32 lists, and prints each season's before and after. Its estimate is one high in places before the fill, where a DXT1 1024 count is off by one; after the fill those kinds are one list whatever the count.

**If more is ever needed.** The floor with every list of 1024 px or more one list is 21: R8 256 stays 4 lists, since 7,652 maps need at least four of 2,048. Next: level 10 to 9 removes R8 1024 (one list after padding); folding the fifth BC4 2048 (fall), the winter BC7 2048 and the ninth DXT1 4096 saves one each; filling DXT1 2048 to 32 saves 2 for about 27 MB and BC5 2048 to 16 saves 1 for about 21 MB, which needs the stub's byte off for those fillers.

## 17. Audit: what still assumes 16 nodes across (S1, 2026-11-01)

Static read of TaleWorlds.Native.dll, stamp 0x6ac88eb2, on disk. Nothing here was run except where it says so. [R] read, [I] inferred.

**The missed limit.** [R] The LOD pass `0x426e20` and its neighbour balance `0x4279e0` index their per-node arrays y*16+x. Past 16 nodes across, (x, y) and (x+16, y-1) share a slot: 496 slots hold two nodes on a 32 x 32 grid. Both draw at the level written last. Eleven shifts: `0x426f64`, `0x427052`, `0x427a50`, `0x427a7a`, `0x427aa2`, `0x427ad5`, `0x427b3b`, `0x427ba1`, `0x427c2f`, `0x427c86`, `0x427ce6`. NodeCapPatch had enlarged the arrays' stack frame but kept the stride. Patched (`terrain_lod_stride`, default 1). **Every 32-wide frame figure before this fix had the bug.**

[M] Perf's pair on g2, stride 0 / 1, same DLL. The camera's node, drawn/own: road_country (14,13) 6/7 / 7/7, border_hill (11,15) 6/7 / 7/7, hill (15,14) 6/7 / 7/7. Slot sharers 6/7 in both. So near nodes were drawing a step coarse (25 m spacing against 12.7 m), and no far node was seen over-detailed at these three. Mean ms 23.0 / 23.6, 22.1 / 22.4, 25.9 / 25.6: one run each, so no steady change shown. road_country's crest went from a flat cut with a floating bush to a round hill.

**LOD, for reference.** [R] `0x426bb0`: distance is dx + dy to the node's rectangle, plus half the camera's height above `node+0x7c`, scaled by a scene value (`scene+0x2a078`), against thresholds of 50, 80, 120, 170 ... 280 m x a factor set at creation (`0x426ac0`, table at `terrain+0x1bf0`). The level is the node's own less a step, floored at `node+0x24`. Thresholds don't depend on node size, so a 1628 m node at level 7 and a 3256 m node at level 8 have the same spacing at the same step. The camera's own node reads distance 0. One real difference remains: a smaller node has less ground at distance 0, so detail steps down sooner around the camera. [I] Not measured.

**How the audit looked.** The whole `.text` disassembled (2.75 M instructions). The set: all of `0x418000-0x456000`, and any function touching `scene+0x994f0`, `+0x99360`, `+0x99364`, `+0x994b0`, `+0x2bf0` or calling the node lookup `0x19e070`: 422 functions. In them:
1. every `shl r, 4`, every `imul` by 16 x an element size (none), `cmp` with 15, 16, 255 or 256, `mov` of 0x100, 0x400, 0x800, 0x6c0, 0x6c00, 0x780, 0x7800, frames of 0x400 or more;
2. loop bounds and clamps at those values;
3. every read of a node's x and y (`+0x18`, `+0x1c` within 8 instructions) and the arithmetic after it, which catches a stride built with `lea`;
4. every indexed memory operand with a displacement of 0x30 or more, for inline arrays.

| Site | What it is | State |
|---|---|---|
| LOD pass and balance, the 11 shifts above | per-node arrays, y*16+x | **fixed here** |
| `0x426e20` frame | same arrays' storage, 256 entries | NodeCapPatch |
| `0x448f32`, `0x44942d`, `0x449581`; `0x1bd59d`, `0x449883`, `0x1bd607`, `0x449850`; the `+0x2070` field | renderer's vector table at `+0x70` | NodeCapPatch, perf's 52736f13 |
| `0x429a52`, `0x42c0f0`, `0x42c200`, strides, allocations, counts | settings table, x*16+y, 0x6c | NodeCapPatch |
| `0x409b61`, `0x409b79`, `0x42803c` | clamps of idx, idy, dimensions | NodeCapPatch |
| `0x42ab0d`, `0x42afad`, `0x42b451` | HGHT, WGHT, PHYM stack tables, 0x400 | NodeCapPatch (notes 8.4) |
| `0x42cfbc`, `0x42bc40-0x42bca2` | ZGR4/5 file's own 16 x 16 table, 0x800 | by design: our worlds are ZGR6 |
| `0x418c99` | index from the real dimension x 16 byte entries, bounds-checked | fine |
| `0x455d70` | 256 rows per node in a scene-wide byte image; nibble is a layer | fine to 64 x 64: 16,384 px is the D3D11 limit |
| `0x1b63d1`, `0x432124` | 4 season lists, at most 256 entries each | not nodes; see below: g2 files at most 77 |
| `0x41bec5` | per-node physics materials, byte index | not nodes |
| `0x42aa2e`, `0x417016`, `0x4179d1`, `0x4183aa`, `0x418815`, `0x44101b`-`0x441433` | loops of 16 | layers or adjacent per-layer tables, read in part |
| `0x19eaa9` (`+0x1220`, `+0x1a20`) | 256 slots with their own locks, set up in the scene constructor | not reached from node coordinates |
| `0x43e8`, `0x5f58` chunks by `>> 10`; `0x6078` by `>> 2`; `0x85cc` | paged pools and per-view blocks | not nodes |
| about 70 other `shl 4`, the `cmp eax, 0x10` runs | string buffers, hash tables, 16 or 48 byte entries | not nodes |

**Result on the terrain path.** [R] No other node-array stride of 16.

**Season lists.** [R] `flora+0x2180` holds 4 lists, one a season, 0x20 apart. Three places add to them, each checking the list's size against 256 before `push_back` (0x45270) on a growable vector: a soft check, not a fixed array, so a cap drops records silently and doesn't overrun (S5, `s5_flora_palettes_re.md` section 4): `0x1b6130` (from a terrain layer's flora records, the `flora_all_seasons` site; the check at `0x1b63d1`), `0x431c10` (from a pending list at `terrain+0x1e80`, otherwise written only by the edit API `0x50fc40`, then cleared; the check at `0x432124`) and the placed-flora pass `0x3e9d60` (the check at `0x3ea729`). Over the cap the first two have already allocated the entry and leak it, the third skips it; layer records and placed entries count against the same 256. [M] g2's scene file: 16 layers, flora `<mesh>` entries summer 76, fall 75, winter 67, spring 77; the 1,143 extras' materials have none. So at most 77 of 256. [R] The lists are shared across layers: `0x1b6130` loops over the scene's layer holders (`scene+0x99490`) into one flora object. (This section first named `0x1b5ea0`, an unrelated resource loop; S5 corrected it, 2026-11-02.) [I] One `<mesh>` is one record. No game read of the lists.

**The rest of the DLL (flora, occlusion, navmesh, sound).** Same depth, but over all of `.text`, since these don't have ranges of their own: every 32-bit `shl 4` followed by an add, or, in 64 bits, followed by an add and another scale; every `cmp` with 15 or 16 followed by a clamp; every read of a `+0x18` / `+0x1c` pair with a shift or `imul` after it (84 hits).

| Site | What it is | State |
|---|---|---|
| Flora tree groups `0x3eec70`, `0x3eeed0`, `0x3ef0b0` | [R] 256 cells of 0x20: cell = position / extent x 16.0, clamped to 0..15, x*16+y | **Map-wide, not nodes.** The extent is nx x node size (`0x431cc5`), so g2 and live have the same 3.3 km cells; a bigger map means bigger cells and slower tree thinning, no overrun |
| Flora cells and chunks | no 16-based index found | fine |
| `0x5f03a3`, `0x2b4873`, `0x53ac49`, `0x581536`, `0x634fa8`, `0x7fe5a6`, `0x8b26c3`, `0x900c54`-`0x907f2d`, and the like | a 16-entry loop off `+0x4c488`, a byte table, hex digits, string and SIMD code, others | not nodes; judged by the few lines round each |
| The 75 functions outside terrain code that touch the terrain (`scene+0x994f0` or the node lookup), including `0x4bec20`-`0x4ca4b0`, `0x3c6290`-`0x3c9fa0`, `0x37fca0`, `0x2dbb30` | no index arithmetic on node x or y | through the lookup or height queries |
| `rglSoftware_occlusion_rasterization_task`, `rglSound_manager`, navigation | no hit in any of these patterns found to take node x or y | none found |

**Limits.** Static, and pattern-based: a table of a size other than 16 or 256, a stride built by a route none of these match, or a pointer computed elsewhere would not show. Hits outside the terrain were judged from a few lines, and I didn't work out which functions belong to occlusion, navmesh or sound, so those three are "no pattern matched in the whole DLL", not "read and clean". Loops of 16 at `0x417016`-`0x418815` were judged from what they call, not traced to the end.

## 18. What a layer's colour is: the shipped shader source (S1, 2026-11-02)

[R] The game ships its shader sources: `Shaders/Sources/*.rsh` in the game folder. The terrain's are `terrain_pixel_functions.rsh`, `terrain_data_fetch_functions.rsh` and `definitions_shader_structs.rsh` (`DynamicTerrainLayerDesc`, the 0x1a0 descriptor `0x2178a0` writes).

**A layer's colour** (`get_terrain_material_col`): the diffuse, linearised; if `uses_bigdetailsmap`, the area texture, linearised, then a lerp to `colour * area` when `uses_bigdetailsmap_multiply`, else a lerp to `area`, by `g_bigdetails_amount`; then the albedo factor, **mode 1 added, mode 2 multiplied**, saturated. Mode 0 does nothing.
- [R] `0x2178a0` writes `uses_bigdetailsmap` = mode != 0 (`+0xc0`), `uses_bigdetailsmap_multiply` = mode == 2 (`+0xd4`), and `g_bigdetails_amount` (`dt_layer_vargroup1.x`, `+0x100`) from the material field after the mode (`+0x24c`), which is `bigdetailmap_weight` by the XML's field order [I].
- **Layers stack front to back:** `final += colour * weight * weight_accumulation`. With `use_transparency_of_ground_slope`, a layer's weight is first sharpened by its displacement texture (`get_ground_slope_scale`), which turns a mid weight into a tiled pattern.

**What we got wrong:** the palette solver's look distance (`_look`) multiplied every diffuse by `albedo_factor_color`, whatever the mode, and ignored the big-detail map. A mode 1 material with colour 0.007, which adds almost nothing, looked nearly black to it. Fixed behind `--look-shader` (default 1) in `layer_colour`.

[M] On gp_whole.pkl (build 57's inputs, 256 nodes at 3256 m; not g2's grid), old model against new: 935 of 2,244 layers' model colours move over 10 of 255, 624 over 30. 7.0 % of the palette ground changes its fold target. Borders whose band shifts the ground over 10 of 255: 92 to 71 of 480. Band moves to a target over 12 of 255 darker than the source: 23,383 to 13,088 of about 53,800; lighter: 8,966 to 7,258. So the model was most of the dark bands, but not all.

**The diamonds** at border_hill are node 11,15's `dry_grass` slot: mode 2 albedo (0.212, 0.223, 0.167), scale 5, `use_transparency_of_ground_slope` true, no big-detail map. At mid weights the slope alpha cuts its displacement texture into a tiled pattern [I].
