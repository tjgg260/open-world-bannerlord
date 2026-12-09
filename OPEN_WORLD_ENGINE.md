# Calradia World Engine: making Bannerlord a true open world

The goal is to walk or ride, with no loading screens, across a Skyrim/Kingdom Come-scale Calradia while the
campaign keeps running around you.

Everything below comes from the engine binaries: decompiled `TaleWorlds.Engine` / `TaleWorlds.MountAndBlade` /
`TaleWorlds.CampaignSystem` plus disassembly of `TaleWorlds.Native.dll`. **All of it is re-checked on v1.5.5**
(build 25822820). Anything marked **[verify]** still needs an in-game test.

---

## 1. The core idea

Bannerlord never streams a world. It loads one finished scene per mission. However, the native engine already
exposes, through its managed interface, every primitive a streaming world engine needs. We build that streaming
layer ourselves, in one persistent mission scene that never unloads. We add the few missing capabilities with
native patches.

```
 ┌───────────────────────── persistent "world" mission (never unloads) ─────────────────────────┐
 │  Cell streamer (managed C#)    ring of cells around the player, load/unload as you move      │
 │   ├─ terrain chunk  : runtime mesh + LOD   (Mesh / ManagedMeshEditOperations / MetaMesh)    │
 │   ├─ collision      : runtime tri-mesh body (GameEntity.ReplacePhysicsBodyWithQuadPhysicsBody)│
 │   ├─ AI navmesh     : generated NMG tile    (Scene.ImportNavigationMeshPrefabWithFrame +      │
 │   │                                          MergeFacesWithId / SwapFaceConnectionsWithId)   │
 │   ├─ props / flora  : prefab placements     (GameEntity.CreateFromPrefab…)                   │
 │   └─ settlements    : vanilla town/village .xscene entity lists re-placed in the world       │
 │  Living world (managed) campaign ticks inside the mission; parties → agents near the player  │
 │  Native extensions (C++ DLL, hooks)  agent cap, navmesh tile unload, perf limits              │
 └──────────────────────────────────────────────────────────────────────────────────────────────┘
          ▲ fed by
 Offline world builder (tools/) campaign map → scaled heightfield + splat + navmesh + placements, per cell
```

## 2. The engine capabilities we use (confirmed in the API)

| Need | Engine function(s) | Notes |
|---|---|---|
| Real Calradia terrain data | `Scene.GetTerrainData(out nodeDim, out nodeSize, …)`, `GetTerrainNodeData`, `GetTerrainHeightData(x,y)`, `GetTerrainPhysicsMaterialIndexData(x,y)` | Read the campaign map scene's heightmap and ground type node by node, from inside the game. |
| Map extent | `scn_world_map/scene.xscene`: `physics_world_min -423.6,-426.2` / `max 1274.1,1249.4` | About 1.70 × 1.68 km of map units. |
| Runtime terrain mesh | `Mesh.CreateMesh(editable)`, `ManagedMeshEditOperations.AddVertex/AddFace/AddTriangle2/ComputeTangents/FinalizeEditing`, `MetaMesh.SetNumLods/AddMesh(mesh, lod)` | Chunk meshes with real LOD chains. |
| Runtime collision | `GameEntity.ReplacePhysicsBodyWithQuadPhysicsBody(vertices, nVerts, material, bodyFlags, indices, nIdx)` | Arbitrary triangle-mesh physics from raw arrays. This is the terrain collider. |
| Runtime textures | `Texture.CreateFromByteArray(data, w, h)`, `CreateFromMemory` | Splat and colour maps per chunk. |
| AI navmesh streaming | `Scene.ImportNavigationMeshPrefabWithFrame(name, frame)`, `ImportNavigationMeshPrefab(name, groupShift)`, `MergeFacesWithId`, `SeparateFacesWithId`, `SwapFaceConnectionsWithId`, `SetAbilityOfFacesWithId`, `GetNavigationMeshForPosition` | Load pre-built navmesh tiles anywhere at runtime and stitch them together. |
| Navmesh authoring | NavMeshPrefabs `*.bin` format reverse-engineered (§4), plus `Scene.SaveNavMeshPrefabWithFrame` | We **generate** navmesh from the heightfield instead of hand-painting it. |
| Props / buildings | `GameEntity.CreateFromPrefab`, `CreateFromPrefabWithInitialFrameAndRestOffset`, `PrefabExists` | Every vanilla prefab can be streamed in and out. |
| Settlements | Vanilla `SceneObj/<town>/scene.xscene` is XML: `<game_entity prefab=… ><transform position=… rotation_euler=… scale=…>` | Parse town and village scenes and re-place their entities at the settlement's world position. |
| Loading control | `Scene.SetDontLoadInvisibleEntities`, `PreloadForRendering`, `ForceLoadResources`, `IsLoadingFinished`, `GetLoadingStateName`, `MetaMesh.PreloadForRendering`, `PhysicsShape.AddPreloadQueueWithName/ProcessPreloadQueue` | Preload the next ring of cells before the player reaches it. |
| Atmosphere / time of day | `SetAtmosphereWithName`, `SetTimeOfDay`, `SetSun*`, `SetFog*`, `SetRainDensity`, `SetSnowDensity`, `SetWinterTimeFactor` | Per-region weather and a real day/night cycle in one scene. |
| Agent cap | Native `get_maximum_number_of_agents` returns **2040** (`mov eax,0x7F8; ret`) | Lifting it needs a native patch (§5). |

## 3. World scale

- Campaign map ≈ 1.70 × 1.68 km. At **×5** the walkable world is **≈ 8.5 × 8.4 km (~71 km²)**, larger than Skyrim's
  playable area. Scale is a single config value: ×3 gives a denser world, ×8 a larger one.
- float32 at 8.5 km from origin still has sub-millimetre precision, so v1 needs no origin rebasing.
- The persistent world scene's `physics_world_min/max` must cover the full scaled extent **[verify how the native
  physics broadphase uses these bounds]**.
- Detail: upsample the map heightfield with bicubic filtering, then add biome-driven fBm noise so ground that was
  flat on the map isn't flat at walking scale.

## 4. Navmesh: we generate it ourselves

The game ships 117 navmesh prefabs. Their layout, decoded from the files:

**NMG9 is fully decoded.** `tools/navmesh/nmg.py` reads and re-writes **all 54 shipped NMG9 files byte-for-byte**, and
every face's edges join its consecutive vertices:

```
u32  payloadSize                       (= fileSize - 4)
char magic[4] = "NMG9"
u32  vertexCount;  vertex = f32 x, y, z
u32  edgeCount;    edge   = i32 (-1, vA, vB, -1, -1, 0)      unique per vertex pair; shared by ≤ 2 faces
u32  faceCount;    face   = i32 n, i32 vertex[n], i32 edge[n], i32 (2, 0, faceGroupId, 0, -1), u8 flag(0)
                   faces are CCW seen from +Z; n = 3 or 4 in shipped data
trailer            u32 32, then 256 zero bytes            (identical in all 54 files)
```

`tools/navmesh/gen_tile.py` (and `NavMeshWriter.cs`, the same code in C#) generates tiles from a height grid: CCW quads,
steep quads left out, and a unique face-group ID per tile for stitching and unloading. `tools/world/build_world.py`
writes one tile per world cell. Still to test in-game: that the engine accepts generated tiles (F11 probe), and how
the `-1` edge and face fields are filled in after loading.

## 5. Native engine extensions (C++ hook DLL)

A small native DLL that our module loads with `LoadLibrary` at startup. It finds code by **byte signatures**, not
fixed addresses, so patches can survive updates, and it refuses to patch if a signature doesn't match.

1. **Agent cap.** Patch `get_maximum_number_of_agents` and enlarge the native agent pools and every array sized
   from them. Find these by crash-driven search plus the ~32 `cmp …,0x800` sites. Target 10,000+. The next likely
   wall is 32,767 (an int16 agent index).
2. **Navmesh tile unload.** The API can import and disable navmesh faces but has no "remove imported prefab"
   call. Find the native face-group removal routine and expose it, so memory doesn't grow as you travel.
   **[verify: first test whether `SetAbilityOfFacesWithId(false)` plus re-import of the same group is enough]**
3. **Later: native terrain streaming.** Instead of our own terrain meshes, feed heightmap nodes into the engine's
   own terrain system (with its Granite virtual texturing) for full vanilla terrain quality.

## 6. Living world

The campaign normally ticks only from `MapState.OnMapModeTick`, which calls `Campaign.RealTick(dt)` and `Tick()`.
Party AI runs in `Campaign.LateAITick()`. The world mission drives all three every frame, so the simulation keeps
running while you walk. The player's world position maps back to `MainParty.Position` (divided by the scale).
Parties within N km become agents, beyond that banners or markers. Encounters are triggered by proximity.

## 7. Build order (each phase verified in-game before the next)

| Phase | Deliverable | Proves |
|---|---|---|
| **0. Stream proof** | One flat world scene; streamer builds 3×3 procedural terrain cells (mesh + collision) around the player; walk 2 km in a straight line | Runtime terrain plus collision works, and streaming is seamless |
| 1. Real Calradia | In-game exporter dumps map heightfield and ground types → offline builder → cells streamed at ×5 | Real geography is walkable |
| 2. Navmesh | Generator writes NMG9 tiles; load and stitch per cell; AI agent walks across a cell seam | Generated AI navigation |
| 3. Dress the world | Flora and props by biome; roads from map paths; settlements from vanilla xscenes | It looks like Calradia |
| 4. Living world | Campaign ticks in the mission; parties marching as agents; encounters | It plays like Bannerlord |
| 5. Native extensions | Hook DLL: agent cap, navmesh unload | Armies at full size, and travel with no memory growth |

## 8. Open risks (to test, not assume)

- Draw-call and physics cost of runtime-built chunks versus native terrain. Mitigate with LOD and merged chunk meshes.
- Whether `ReplacePhysicsBodyWithQuadPhysicsBody` bodies can be removed and rebuilt cleanly per cell.
- Remaining NMG9 field semantics.
- Engine behaviour with one mission running for hours: memory, entity counts, decals.

---

## 9. What exists now and how to test it

The `CalradiaWorldEngine/` module builds against v1.5.5 and installs into `Modules/CalradiaWorldEngine`.

| Key / file | Where | Does |
|---|---|---|
| **F10** | any mission | Phase 0/1 streamer: builds terrain cells (mesh + collision + navmesh) around you and unloads cells behind you. It uses the built Calradia world if `world_meta.txt` exists, otherwise procedural hills. Logs to `cwe_log.txt`. |
| **F11** | any mission | Navmesh probe: imports the generated `cwe_test_flat` tile at your feet and reports faces before and after (expects +1024). |
| **F9** | campaign map | Exports the map terrain (heights and ground type per node) to `Modules/CalradiaWorldEngine/export/`. |
| `native_patches.txt` | module folder | `agent_cap=N` patches the native 2040 cap in memory (found by signature). Above ~2048 it will crash until the pools are enlarged, so use it for crash-driven discovery only. |
| `tools/world/build_world.py export/ <module dir> --scale 5` | offline | Export → `cells/` + `NavMeshPrefabs/cwe_x_y.bin` + `world_meta.txt`. Restart the game so the new navmesh tiles are found. |

The first in-game test answers the open questions in §8 in one session:
1. Enable "Calradia World Engine" in the launcher, start any battle or town visit, press **F11**, then **F10**, and walk.
2. Check `cwe_log.txt`: do the face counts rise on F11, is `collision=True` on built cells, and how long does a cell build take?
3. On the campaign map press **F9**, run `build_world.py`, restart, press **F10**, and walk Calradia.

---

## 10. Verified in-game (2026-10-10, v1.5.5, unattended run via `tools/run_autotest.ps1`)

The auto-test starts a custom battle on `battle_terrain_h`, lifts a pre-built 3.5 × 0.9 km world (196 cells, made
by `build_world.py`) 150 m above the map, and moves the player 1.6 km through it in 40 m steps:

| Check | Result |
|---|---|
| A. Generated NMG9 tile loads | **PASS**: +1024 faces, face group present, AI path across the tile |
| B. Runtime terrain collision (`ReplacePhysicsBodyWithQuadPhysicsBody`) | **PASS**: 40/40 downward raycasts hit at the built height (within 0.01 m) |
| C. Player stands on streamed ground | **PASS**: 40/40 |
| D1. Each cell's navmesh is under the player | **PASS**: 40/40 |
| D2. AI path across cell seams | **PASS**: 40/40 |
| E. Streaming: build ahead, unload behind | **PASS**: 80 built, 60 unloaded, ≤ 30 live; ~45–60 ms per cell at first |

What these runs established:
- **Navmesh files are indexed at startup.** Tiles written mid-session never load, so tiles must be pre-built
  (`build_world.py`), which is the design anyway.
- **Stitching = the siege-tower path.** `MergeFacesWithId` does *not* connect separate imports (0/40). What works is
  `Scene.ImportNavigationMeshPrefab(name, idStart)` with tiles baked as prefab-local group 1, then
  `entity.AttachNavigationMeshFaces(idStart + 1, isConnected: true)` on an entity at the cell frame.
- `GameEntity.HasPhysicsBody()` returns false for quad physics bodies even though they collide; use raycasts instead.
- **Next problem:** cell build time grew from 58 ms to 157 ms over the walk. Detached navmesh faces probably stay in the
  scene, so the connect cost keeps growing. This is §5 item 2 (native navmesh tile unload). The next test should log
  `GetNavMeshFaceCount()` per step to confirm, before moving on to native work.
