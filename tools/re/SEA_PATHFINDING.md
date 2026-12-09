# War Sails' sea path-finding (`SeaPathfindingEnabled`) and the open world

Offline RE, 2026-10-26, from the decompiled NavalDLC 1.5.5 (`NavalShipsLogic`, `AIShipController`). For AI ships at sea
and river fleets (`RiverShips.cs`, `NavalFight.cs`'s "not added: SeaPathfindingEnabled").

## How native does it

- **Switch on.** `NavalShipsLogic.AfterStart`:
  `SeaPathfindingEnabled = (Mission.IsNavalBattle || Mission.IsNavalRaidBattle) && Scene.SetAbilityOfFacesWithId(1, false) > 0`.
  So it is only on in naval battle / naval raid missions, and only when the scene has faces with group id **1**: the
  naval scenes carry a water navmesh under id 1, which is switched **off** at once so walkers never stand on it. The
  property has a private setter; nothing else sets it.
- **Use.** `AIShipController.HasNavigationPath` creates a `NavigationPath` when the switch is on. Every target change
  (`SetTargetPosition`, `SetTargetState`, `SetTargetShip...`) and the per-tick target update call
  `ReComputeNavigationPath(current, target)`, which, when `ShouldRecomputePath` says so:
  1. `Scene.SetAbilityOfFacesWithId(1, true)`: the water faces on;
  2. `GetNearestNavigationMeshForPosition(start / target, 1e6, true)`: the nearest enabled face to each end;
  3. `GetPathBetweenAIFaces(startFace, targetFace, start, target, r, path)` with `r` = lerp of the hull's physics box
     x / y at 0.75 (the clearance the path keeps);
  4. `Scene.SetAbilityOfFacesWithId(1, false)`: the water faces off again;
  5. the ship then steers point to point (`UpdateNavigationPath`), the last point overridden by a moving target.
- **Off**, as in our world mission (not a naval battle mission), ships steer straight at their target (`DecideControl`).

## Why it is off in the open world

1. **Id 1 is not water here.** The world navmesh keeps native's siege convention: a settlement's walled interior reads
   "inside the castle" by `id % 10 == 1` (SIEGE_AUDIT 5, `tools/world/build_native_scene.py` `siege_locals`, SiegeScope).
   Switching id 1 off scene-wide would take faces of the settlements' navmesh away from walkers (`tools/world/ship_lanes.py`
   says as much), and switching it on and off per path would toggle them under the towns' people every recompute.
2. **No water navmesh.** The world has no faces over the sea or the river channels, so step 2 would find a land face
   at the shore and step 3 would route over land.
3. **Cost.** Each `SetAbilityOfFacesWithId` walks every navmesh face of the scene (3.5 M on cwe_naval_full, 20-40 ms
   a call; ShipNavmeshFaces' finding). Two per recompute, for every AI ship, is a frame-time disaster.

## A way to have it (needs a world build: not tonight)

- **Builder (world lane):** bake a *coarse, separate* water navmesh: big polygons over open sea, and strips along the
  sailable river lanes (`ship_lanes.py` already knows depth and width per point), under a face group id of its own (for
  example 9 000 000, far from the settlement blocks and the dynamic ship ids), **sharing no edge with the land
  navmesh**. Disconnected, A* from a water face can never leave the water; walkers can never walk onto it.
- **Mod, behind a switch:**
  - set `SeaPathfindingEnabled` true after `NavalShipsLogic.AfterStart` when the scene has that id (the private setter
    through `AccessTools.PropertySetter`), in the open world only;
  - a transpiler on `AIShipController.ReComputeNavigationPath` that removes both `SetAbilityOfFacesWithId(1, ...)`
    calls (the water faces simply stay enabled: disconnected, no walker reaches them; no scene-wide walk per path);
  - `GetNearestNavigationMeshForPosition(pos, 1e6, true)` then returns the nearest enabled face, which at sea is a water
    face; near the shore it could still be a land face, so a prefix that snaps the ship's two ends to the water
    component (nearest water face by id, `Scene.GetNavMeshFaceIndex` / a face-id check) is needed. Check that call's
    third argument against the engine (enabled-only?) before relying on it.
  - River fleets: with channel strips in the bake, the native path follows the river instead of `RiverLanes.Waypoint`;
    `r` (about three quarters of the hull's beam-to-length) may exceed a narrow channel's clearance. There the path
    fails and `ClearNavigationPathAux` leaves the ship steering straight: keep `RiverLanes` as the fallback.
- **Checks once built:** the face count under the new id (the `SetAbilityOfFacesWithId` return), a path round a
  headland in a test, the frame cost of `GetPathBetweenAIFaces` with a few dozen ships, and that no walker's nearest
  face ever lands on the water mesh (people pushed into the sea, swimmers).

## What it would replace

`NavalPartyMirror.Steer` (straight at a point 150 m ahead of the party), `RiverLanes.Waypoint` on rivers, and the
straight approach of shown sea battles and sea raids' ships. Until then, AI ships near land can run aground on a
headland between them and their target; the mirror's catch-up teleport (out of the player's sight) hides most of it.
