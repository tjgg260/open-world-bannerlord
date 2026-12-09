# Terrain layers: why 16, why coarse, and what can change at runtime

Offline read, 2026-10-26 (S2), for the user's "why can't we have unlimited ground textures?". Sources: the shipped
shader sources (Shaders/Sources: definitions.rsh, definitions_constant_buffers.rsh, definitions_shader_structs.rsh,
terrain_header_data.rsh), TaleWorlds.Native.dll (stamp 0x6ac88eb2) and our world's own shader cache
(SceneObj/cwe_naval_full/ShaderCache/D3D11/terrain_shaders_header_data.bin).

## How the terrain draws its layers

- **Layer list, scene-wide.** One constant buffer, `terrain_layer_data`, holds
  `DynamicTerrainLayerDesc dynamic_terrain_layer_descs[rgl_max_terrain_layers]`, with `#define rgl_max_terrain_layers 16`
  (definitions.rsh line 51). Each descriptor has its texture transform and, for diffuse, normal, specular, area,
  splatting and displacement, a location: (texture list, slice).
- **Texture lists.** The layer textures and the weight maps live in shared Texture2DArrays, one per size and format:
  `texturelist0_5_5_R8` up to `texturelist8_1025_1025_R8` for weights, and DXT1, BC4, BC5 and BC7 lists from 64 to
  4096 px for layer textures. The engine generates these declarations per scene: function 0x455010 formats
  "texturelist%d_%d_%d_%s_%d" (0xB12120). A swapped texture must match a list that exists in the scene's shader.
- **Weights, per node.** Each node uses some of the 16 layers. Each used layer has an R8 weight map in the list for its
  size: 2^level + 1, so level 9 is 513 x 513 and level 10 is 1025 x 1025. The 2,048-slice D3D11 limit applies per list,
  not to the whole terrain.
- **The per-node tables are compiled in.** The engine writes `static const float pl_layer_usages[16]`,
  `pl_layer_flags_static[16][16]` and `pl_layer_materialmap_size[%d][16]` into a generated shader header (strings at
  0xB11000 and 0xB121D0). The header is cached per scene as terrain_shaders_header_data.bin. Ours holds 16 layers and
  256 nodes; each node has a 4-int usage mask (e.g. 1 = layer 0, 2049 = layers 0 and 11) and 16 weight levels, all 9.
  The level comes from the scene's `weightmap_levels` (read at 0x40A54F, function 0x409880).
- **The editor has a dynamic path.** `cbuffer editor_terrain_per_node { int4 layer_usages[4];
  int4 weightmap_layer_texture_locations[16]; }` carries the same data as constants, so painting in the editor needs no
  recompile. The game's terrain uses the compiled tables.

## The three questions

**(1) Rebinding a layer slot's textures by region.**
- Not by region: the 16 descriptors are one scene-wide buffer, so a slot shows the same texture on every node.
- Swapping a slot's texture for the whole scene at runtime is feasible in principle. Either copy a new texture into
  the slot's slice of its texture list (same size and format), or point the descriptor at another slice already loaded.
- Cost: one texture upload (a 2048 px BC7 with mips is about 5.6 MB, a few ms) and the descriptor update.
- The catch: everything in view using that slot changes at once, near and far. It suits a regional palette change made
  while crossing a culture border (Vlandian grass in grass_flat once the player is deep in Vlandia), with a visible pop
  on distant ground.
- Still unread: where rglTerrain keeps the layer-to-slice mapping (the `rglTerrain_layer_instance` class; layer setup
  logs "rglTerrain::add_terrain_layer", 0xB0EC10). About 1-2 days of RE before any build.

**(2) Finer weights and more layers per node near the player (the ring).**
- At runtime: not with the game's terrain shader. A node's layer set and weight level are compiled into the scene's
  terrain shader through the generated tables. Changing them means regenerating and recompiling that shader, a
  scene-load operation of seconds, or switching the game to the editor's dynamic per-node path.
- Either is deep engine work: an estimated 3-5 days of RE, high risk (shader variants, the per-node buffer's upload,
  slice allocation in the lists at runtime), and no guarantee the editor path is compiled into the shipped shader cache.
- At build time it is cheap and safe: the builder can give nodes more layers and finer levels within the per-list slice
  and video-memory budgets.
  - Level 9, 513 x 513 R8 at 256 KB a slice: 256 nodes x 6 layers = 1,536 slices, about 384 MB (we use 3 layers,
    about 192 MB).
  - Level 10, 1025 x 1025 at 1 MB a slice: affordable only for a pilot region, e.g. 3 x 3 nodes x 8 layers = 72 slices,
    72 MB, because the level is per node and each level has its own list.
  - So a Sargot pilot at level 10 with 8 layers is a builder option (S1), not a runtime one.

**(3) The 16-layer limit.**
- It is hard. 16 is a compile-time define in the shipped shader source, the size of both constant buffers' arrays and
  of the 4 x int4 usage mask, a literal in the engine's generated headers ("[16]"), and the first field of the cached
  header data.
- Raising it would mean changing the engine's C++ arrays and buffer uploads, not only the shader text, so it is not safe
  to try.

## What to do instead

- **Texture identity near the player:** S5's native ground plates (BATTLE_STAMP_PILOT section 5). No layer limit,
  native composites over the battle tiles, 4-8 px/m.
- **Detail and blending near the player:** a build-time pilot with finer weights and more layers per node round Sargot
  (level 10, 6-8 layers on 3 x 3 nodes), priced in video memory before it goes map-wide.
- **Regional palettes:** the scene-wide slot swap of (1), after its RE, if the plates are not enough. It pops, so it fits
  culture borders, not small regions.
