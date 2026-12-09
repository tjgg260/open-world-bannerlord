# Portal brief: a live window into the interior behind a door

The user wants a live view of the room through an open door, the "tardis" effect, not a porch. This is for the
performance lane to reverse-engineer after Friday's reset. Code: `CalradiaWorldEngine/src/Gameplay/Interiors/PortalDoors.cs`
(planes, M, camera, the two live-view attempts), `DoorwayLooks.cs` (today's stills), `InteriorLoader.cs` (pockets).

## Geometry
- **Pocket:** each interior is the native interior scene, copied into the world mission high above its settlement's
  centre:
  - height PocketHeight 400 m + 200 m x its order (tavern, lordshall, prison, arena, house_1..3, port);
  - the pocket frame's origin is the scene's sp_player;
  - it is hidden until the player is near one of its doors (InteriorLoader.NearRadius 350 m, ActiveRadius 25 m for the
    door itself).
- **Planes:** a door and its interior's exit door form one doorway, two portal planes, E (street) and I (room).
  - Each plane's origin is the aperture's bottom centre on the floor, f points through the door, u is up.
  - The planes sit Clearance 0.42 m in front of the door's surface, where a walker can still reach.
  - The rigid map M = I * flip(xy) * E^-1 (Pair.In/Out) carries the player, AI walkers and the camera across.
- **Quad:** the doorway quad is 1 cm beyond its plane. The aperture is ApertureW 1.5 m x ApertureH 2.4 m by default
  (portal.txt). Each door's real face is measured (Pair.FaceE/FaceI, DoorFace) and the picture is fitted to it.
  - Today the quad shows a still captured once per interior scene (DoorStills/doorstill_<scene>.png), or a warm
    gradient where there is none.
  - The quad is self-lit; the room side shows daylight.

## The camera a live view needs (already written: AimDoorwayCamera)
- **Eye:** the player camera's eye mapped into the pocket, `eye' = Pair.In(eye)`, recomputed every frame (LiveEyeE).
- **Frustum:** off-axis (Camera.SetViewVolume(perspective, l, r, b, t, near, far)). It looks along -I.f, with the near
  plane on the far portal's plane (I) and the left/right/bottom/top edges at the aperture's edges. The image maps 1:1
  onto the doorway quad, and nothing between the eye and the far plane is drawn.
- **Far:** ViewFar 80 m.
- **Field of view:** follows from the aperture and the eye's distance. There is no separate FOV.
- **Target:** RtWidth x RtHeight 640 x 1024 (portal.txt). The quad's material takes it as DiffuseMap, as banner render
  targets do.

## What was tried (2026-10-15, turn 3b) and how it failed
1. **`SceneView`** (view_mode=sceneview):
   - setup: `Texture.CreateRenderTarget("cwe_portal_rt", 640, 1024, false, false, false, true)`, then
     `SceneView.CreateSceneView()`, `SetScene(Mission.Scene)`, `SetRenderTarget`, `SetAutoDepthTargetCreation(true)`,
     shadows and postfx on or off, `SetPointlightResolutionMultiplier(0)`, `SetRenderOrder(-100)`, `SetCamera`;
   - enabled when the player nears a door;
   - result: the game crashed within a frame of the first render.
2. **`TableauView.AddTableau("cwe_portal_rt", PortalRender, Mission.Scene, 640, 1024)`** (view_mode=tableau, the
   default), with MapConversationTableau's setup in the callback (`SetScene(Mission.Scene)`, skybox, shadows, contour
   off, continuous rendering): same result.
3. Separately, the `no_shading` shader on the world-mesh quad froze the game.
- **Crash site and thread: not recorded.** There was no crash probe then. To get them, rerun with
  `-RunFiles "crash_probe.txt=1"` (CrashProbe logs the address, registers, vtables and stack) and
  `portal.txt: live_view=1`. Two candidates:
  - the render thread, walking the world scene's per-view data for a second view; the whole-map scene has ~180k
    entities and its own occlusion and streaming patches (OcclusionCuller, RenderAllocPatch);
  - our engine patches that assume one view: the render-object pool (RenderAllocPatch), the occluder.
- **Next steps, in order:**
  - (a) a minimal view (no shadows or postfx, SetRenderOnDemand once) to bisect;
  - (b) a second scene holding only the pocket's meshes, as the map conversation tableau does. It's a separate small
    scene, so it avoids a second view of the 180k-entity world, and is probably the robust route. The pocket's pieces
    are already streamed as separate scenes (StreamPacks/<world>_interiors4), so they could be read into that scene
    instead of, or as well as, the world.

## Render budget
- **Doors per town:** median 7 (all rooms with a door: tavern, hall, prison, houses, port, arena); castles have 2.
- **Doors near each other:** within 25 m of any door, the median is 2 and the maximum 4. Within 60 m, the median is 3
  and the maximum 7.
- **One live view at a time:** only the nearest door within ActiveRadius 25 m is "active". The others keep their still,
  which is the same picture at a distance. So the budget is a single 640x1024 view, plus one more briefly when two doors
  are about equally near.
- **Cost reference:** native's MapConversationTableau renders a second full deferred scene every frame with postfx and
  a shadow map, so one extra view is normal for the engine.
