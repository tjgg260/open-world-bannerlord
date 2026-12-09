# The world map (M): design

A medieval-style map of the open world, opened with **M** while walking `cwe_naval_full`. Travel stays real-time (the
user's decision), so the map is a navigation aid: where am I, where is that town, which way is the road. It never
moves the player by itself. The optional auto-ride in phase 3 rides the roads in real time.

Prototype: `tools/world/map_prototype/render_map.py` renders
- `calradia_map_prototype.png` (3600 px): the full map with sample dynamic layers;
- `calradia_map_prototype_fog.png`: the same map under fog of war, explored along a sample journey (Seonon to
  Epicrotea, 36 km by road);
- `calradia_map_prototype.json`: the transform between the world and the image.

Rendering from cached heights takes about 80 s. The first run also reads the 165k cell files, about 3 minutes.

## 1. The look (what the prototype does)

| Layer | Source | Treatment |
|---|---|---|
| Parchment | procedural | Multi-octave value noise, grain, long fibres, a few coffee rings and blots, darkened and slightly burnt edges. |
| Land | `cells_naval_full/h_*.bin` (16 m samples), sea level 27.2 m | Sepia hill-shading lit from the north-west, 3x relief, with a fine diagonal engraving texture in the shadows. Settlement pads (their own terrain sits there) are filled from the surrounding ring. |
| Sea | heights below sea level | A muted blue-green wash, a little darker in deep water. A shore shadow, then seven engraved water lines that follow the coast; the outer ones are broken. |
| Coast | height iso-line | An anti-aliased ink line. |
| Rivers | campaign navmesh River faces (`NavalDLC/SceneObj/Main_map/navmesh.bin`, terrain type 11) | The same wash with darker banks. |
| Mountains | slope roughness, local prominence and campaign Mountain faces (type 7) | Inked peak glyphs: a light face, a hatched shaded face and snow on the highest. Smaller hill arcs on lower relief. About 1,000 glyphs. |
| Forests | the campaign map's 69k trees (`flora.bin`): spruce, beech, acacia | Clusters of conifer, broadleaf or acacia glyphs where tree cover is dense. About 3,000 glyphs. |
| Roads | `native_roads_cwe_naval_full.tsv` | Thin dashed red-brown ink. Shared trunks are drawn once. |
| Realms | owner clan to kingdom (`settlements.xml`, `spclans.xml`/`clans.xml`) | A faint wash of the kingdom's muted heraldic colour, dotted borders, and the realm name in large letter-spaced capitals. |
| Settlements | `native_settlements_<scene>.tsv` (placed centres), `settlements.xml` | Towns are walled cities with three towers, castles a keep with a pennant, villages two huts. Roofs and pennants take the owner's colour. Ports (the tsv's `_port` pieces) get an anchor. |
| Names | Windows fonts | Old English Text (blackletter) for towns, Garamond italic for castles and villages, with a parchment halo. Labels are placed to avoid collisions, and a village loses its name when there is no room (436 of 440 named). |
| Furniture | none | A 32-point compass rose with a fleur-de-lis north and a cross east, and portolan rhumb lines across the sea. A scale bar in leagues (3 leagues, the first in quarters) with a km scale under it. A frame graduated in half-league blocks with rosette corners and SEPTENTRIO / MERIDIES / OCCIDENS / ORIENS in the margins. A scroll cartouche, "Calradia". The cartouche, compass and scale bar place themselves over open sea. |
| Dynamic samples | (in game: live) | A player arrow at Epicrotea (town_EN1), heading 40 degrees; a discovered hideout (skull, the nearest land hideout over 3 km away); a quest pin (wax red) at a village; a custom waypoint (gold pennant) with a dotted bearing line. The fog image adds the travelled trail. |

Fonts fall back in order (Garamond, Centaur, Baskerville, Palatino, Bookman, Georgia, Times), so the script runs on
any Windows install.

## 2. Baked art

The builder step is the same script in bake mode, run after `build_native_scene.py` has written the scene's
settlements and roads (the map depends on both):

```
python tools/world/map_prototype/render_map.py --bake --no-labels --no-settlements --no-territories --tiles 4 ^
    --out "<game>/Modules/CalradiaWorldEngine/GUI/MapTextures"
```

- `calradia_map_base.png`: the whole sheet with frame, compass, scale and cartouche. Ship it at **4096²** (the script
  takes `--size 4096`; the current 3600 is the prototype size). For the game, convert it to DDS BC1, or BC7 for less
  banding in the sea washes, with `texconv` when it is available. That is 8 or 16 MB of VRAM. The PNG is about 12 MB
  on disk.
- `calradia_map_tile_<i>_<j>.png`: the map square cut into N x N zoom tiles, 2048² each by default. With N = 4 the
  detail is 8192 px across the 52 km world, 6.4 m/px, so a 300 m town is 47 px wide. A tile loads only when the zoom
  passes 2x and the tile is in view.
- The layers that change in play (names, settlement icons, realm colours) are left out with the `--no-*` flags and
  drawn live by the UI (section 3). The prototype PNGs keep them baked to show the intended look.
- A second texture, `calradia_map_blank`, is still to be added: parchment plus the faint coastline, the fog's
  "unexplored" look. It is a small addition, since the fog image already composes it.
- Still to add: an icon sheet (`--icons`). The same glyph functions would draw town, castle, village, port, hideout,
  pin, flag and the player arrow in 16 or 32 directions onto one sprite sheet, with white roofs so Gauntlet's `Color`
  can tint them by owner.
- Re-run the bake whenever the world is rebuilt. Rendering from cached heights takes about 80 s, so it suits the
  builder.

## 3. In game

### 3.1 Where it lives

New feature folder `src/Gameplay/WorldMap/`, registered by `GameplayHost` for `cwe_*` scenes only. This follows the
Phase 0 pattern: thin hooks in the shared files.

- `WorldMapView : MissionView`. It watches the M key in `OnMissionScreenTick` and opens and closes the map. It follows
  the pattern of `SimulationView` and `Recruitment`:
  ```csharp
  _vm = new WorldMapVM(...);
  _layer = new GauntletLayer("CalradiaWorldMap", 150);          // above the HUD, below menus, inquiries and conversation
  _layer.LoadMovie("CalradiaWorldMap", _vm);
  _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
  _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
  MissionScreen.AddLayer(_layer);
  _layer.IsFocusLayer = true; ScreenManager.TrySetFocus(_layer);
  ```
  Closing (M, Esc, or the panel's Exit hot key) reverses this. The map does not open during a conversation, a menu,
  an in-place battle or a siege deployment. The M key is a `GameKey` in our own `GameKeyContext`, so players can
  rebind it. Check that it does not clash with the native mission keys.
- `WorldMapVM : ViewModel`. It has the view transform (`MapX`, `MapY`, `MapWidth`, `MapHeight` and `Zoom`), the player
  (`PlayerX`, `PlayerY`, `PlayerArrowFrame`) and binding lists `Settlements`, `Parties`, `Objectives`, `Pins` and
  `Hideouts` of `MapMarkerVM` (`PositionX`, `PositionY`, `Kind`, `Color`, `Name`, `IsVisible`, `Link`). It also holds
  `LegendVisible`, `HoverText` and the commands (`ExecuteCentreOnPlayer`, `ExecuteOpenEncyclopedia(link)`,
  `ExecuteToggleLegend`).
- `GUI/Prefabs/CalradiaWorldMap.xml`. A dimmed full-screen backdrop and a clipped viewport. Inside the viewport are the
  map `TextureWidget` (a fixed size of base size times zoom, offset by the pan) and one absolutely positioned marker
  container per list. Each container is a `Widget DataSource="{Settlements}"` with an `<ItemTemplate>`, the way the
  native settlement nameplates are built. On top sit a legend panel, a hover tooltip and a small coordinates and scale
  readout ("3.2 leagues / 15.4 km to Epicrotea").
- **The texture.** A `TextureProvider` subclass (`CalradiaMapTextureProvider`, used through
  `<TextureWidget TextureProviderName="CalradiaMapTextureProvider" .../>`). It loads the module's DDS or PNG once,
  through the engine's texture loading (`TaleWorlds.Engine.Texture.LoadTextureFromPath`), and wraps it as a
  TwoDimension texture (`new Texture(new EngineTexture(t))`). Banners and character tableaus reach `TextureWidget` the
  same way. Confirm these names in the 1.5.5 decompilation before coding: `TextureProvider` has moved between
  assemblies across versions. If the provider path fails, fall back to a sprite category packed by the Modding Kit's
  resource packer: a heavier pipeline, but a fully native one.
- **Native examples to read**:
  - `SandBox.View.Map.MapScreen` and the map bar (`MapBarVM` and the `MapBar` movie) for a layer over a running scene
    with hot keys;
  - the settlement nameplates (`SettlementNameplatesVM` and its prefab) for the "many markers positioned from code"
    pattern;
  - the encyclopedia (`EncyclopediaManager.GoToLink`, which `N` already opens over the world: Phase 0, verified);
  - scene notifications (`SceneNotificationVM`) for a full-screen layer that fades in and out over everything;
  - `MissionGauntletNameMarkerView` (the Alt name markers in SP missions) for world-space markers in phase 3.

### 3.2 Zoom and pan

- Mouse wheel and +/- zoom about the cursor, from 1x (the whole sheet fits the screen) to 8x. Dragging with the left
  mouse button pans, and so do WASD or the arrow keys. Space centres on the player. F toggles following the player.
- The view, not the VM, reads the input (`_layer.Input`: wheel delta, mouse position, button down) and updates the
  VM's `Zoom`, `MapX` and `MapY`. Markers stay the same size on screen while the map scales; only their positions are
  recomputed.
- Level of detail: towns always; castles from 1.5x; villages and the names of castles and villages from 3x; the
  `calradia_map_tile_*` detail textures from 2x, and only the tiles in view.
- Opening restores the last zoom and centres on the player.

### 3.3 Live markers

All markers are drawn from campaign data. Positions are converted once per marker (section 4); only the screen
offsets change with pan and zoom.

| Marker | Source | Rule |
|---|---|---|
| Player | `Agent.Main.Position` and `LookDirection` (or the mount's) | An arrow sprite frame chosen from 32 pre-rotated frames. Gauntlet widgets do not rotate freely, so check whether a custom `OnRender` with rotation is worth it. Updated every tick while the map is open. |
| Party | the player's escort column (`Gameplay/Party/EscortColumn`) | A small banner by the player, with "Your party, 212 men". |
| Settlements | `Settlement.All` (towns, castles, villages) | Icon tinted by `Settlement.OwnerClan.Kingdom` colour (muted as in the prototype), or by the clan's colour when it has no kingdom. **Owner changes update** through `CampaignEvents.OnSettlementOwnerChangedEvent`. A village being raided or a town under siege gets a small flame or ring. Clicking opens the encyclopedia page. |
| Hideouts | `Settlement.Hideout.IsSpotted` | A skull only once spotted, natively or by our in-world discovery (walking within sight). A cleared hideout is crossed out until it is re-occupied. |
| Quests and objectives | `Campaign.Current.VisualTrackerManager` tracked objects (what the native map marks for quests), plus `QuestManager.Quests` for titles | A red pin on each tracked settlement, party or hero (`ITrackableBase.GetPosition()`), with the quest title in the tooltip. A tracked moving party updates its position at 4 Hz. |
| Armies and parties seen | `MobileParty.All`, filtered by what the player has seen | "Seen" means within sight of the player in the world. Sight is the native spotting range (`MapVisibilityModel`) scaled by 50 to metres; whether a hill or forest blocks it is a decision. A party in sight is live; one that has left sight leaves a faded "last seen" marker for an in-game day. Armies are larger banners in the leader's colour. Nothing that has not been seen is drawn: no free intelligence. |
| Custom pins | the player | Right-click places a pin, Shift+right-click removes it. One pin can be the **waypoint** (gold pennant). Pins are saved (section 3.6). |

### 3.4 Waypoint, compass and auto-ride (phase 3)

- The waypoint drives a HUD element in the world: a compass strip at the top of the screen with a gold tick at the
  waypoint's bearing and the distance in leagues and km. Alternatively it can be a world-space marker projected to the
  screen, like the native Alt name markers. The HUD element is a small GauntletLayer added to the mission screen when
  a waypoint exists; it costs nothing otherwise.
- Quest pins can be made the waypoint with one click ("track").
- **Auto-ride along roads.** "Ride to the waypoint by road": a Dijkstra search over the road graph. The prototype's
  `travel_path` already does this from the same TSV. It finds the nearest road node to the player and the nearest to
  the target. The player's agent (and mount) then follows the polyline in real time: steering input each tick, or a
  scripted move target 20 m ahead. It stops on any key, a hostile party in sight, an encounter, arrival, or a
  conversation or menu. This is not fast travel: time runs at walking pace (RealTimePacing) and the world streams
  past.

### 3.5 Fog of war

- The world is a grid of 512 x 512 cells, about 102 m each: 32 KB of bits. Every 0.5 s, cells within sight of the
  player (the same sight radius as for parties; a larger radius from hilltops is optional) are set. That costs a few
  microseconds.
- **Saved** by a `CampaignBehaviorBase` (`WorldMapBehavior.SyncData`), as `OpenWorldSaveBehavior` does. The grid is
  stored as a Base64 string, because strings are always saveable. Pins and the waypoint are saved the same way.
- **Rendering.** When the map opens and while it stays open (when bits change), the C# side composes the shown
  texture on the CPU: the baked map where explored, the blank parchment-and-coast texture elsewhere, with a soft
  ragged edge and a faint sepia rim as in `calradia_map_prototype_fog.png`. It works at 2048² from pre-decoded byte
  arrays, in about 20–50 ms, and uploads one dynamic texture. This needs an engine call that creates a texture from
  bytes; finding it in the decompilation is a half-day spike, and the first job of phase 2.
  Fallback: a 32 x 32 grid of soft parchment "cloud" widgets over the map, each with an alpha set by the share of its
  cells explored. That is cruder, but pure Gauntlet.
- Known regardless of fog (a decision): the towns of the player's home culture, and everything named by a quest or a
  conversation ("the hideout lies north of Epicrotea") are revealed as markers on blank parchment.

### 3.6 Encyclopedia link, tooltips, legend

- Clicking a settlement shows a tooltip: name, owner and realm, prosperity and garrison if known, and the distance by
  road. Double-click, or the tooltip's button, calls
  `Campaign.Current.EncyclopediaManager.GoToLink(settlement.EncyclopediaLink)`. The encyclopedia then opens over the
  map, and closing it returns to the map.
- **Hotkey legend** (L toggles it, shown the first time):

| Key | Action |
|---|---|
| M / Esc | open / close the map |
| Mouse wheel, + / - | zoom |
| Left drag, WASD, arrows | pan |
| Space | centre on the player |
| F | follow the player |
| Left click | settlement or marker info |
| Double-click | open the encyclopedia page |
| Right click | place a pin; on a pin: make it the waypoint |
| Shift + right click | remove a pin |
| T | track the selected quest (waypoint) |
| R | ride to the waypoint by road (phase 3) |
| L | show or hide this legend |

### 3.7 Pause or not

- **Default (proposed): the world keeps running.** The layer sits over the mission screen, the agent stops (input
  restricted) and campaign time runs. Reading a map on the road is a risk, which suits a real-time world, and a hostile
  party coming into sight closes the map or flashes a warning.
- **Option: pause.** Add `WorldMapView.IsOpen && pauseSetting` to the `hold` condition in
  `OpenWorldCampaignContext` (campaign time stops, as for menus and conversations), and pause the mission the way the
  native escape menu does (`MBCommon.PauseGameEngine` / `UnPauseGameEngine`).
- **Option: walk with the map.** A smaller, semi-transparent map with `InputUsageMask.Mouse` only, so WASD still
  moves the agent.

## 4. Coordinate transforms

The world (scene) is metres, x east and y north, with the origin at the south-west corner of the cell grid. The world
is `W = cells x cell = 407 x 128 = 52,096 m` square. The campaign map relates by
`scene = map x 50 - origin` (`native_scene_map_cwe_naval_full.txt`: scale 50, origin 0, 0; `LivingWorld.MapToScene` /
`SceneToMap`).

```
// world <-> map UV (0..1 across the map square, v down = south)
u = x / W                     x = u * W
v = 1 - y / W                 y = (1 - v) * W

// map UV <-> baked texture pixel (calradia_map_prototype.json: map_rect = [B, B, MS, MS], image_size = [S, S])
tx = B + u * MS               u = (tx - B) / MS
ty = B + v * MS               v = (ty - B) / MS
// at 3600 px: B = 150, MS = 3300, 15.79 m per pixel; at 4096 px with the same frame: MS = 3796, 13.72 m/px

// map UV <-> screen (zoom z, the UV at the viewport centre (pu, pv), base map size in screen pixels M)
sx = cx + (u - pu) * z * M    u = pu + (sx - cx) / (z * M)
sy = cy + (v - pv) * z * M    v = pv + (sy - cy) / (z * M)

// heading for the arrow: 0 = north, clockwise
heading = atan2(dir.x, dir.y)
```

Notes:
- Campaign positions (`Settlement.Position`, `MobileParty.Position`, quest targets) go through `MapToScene` first.
  Settlements should use our placed centre (`native_settlements_<scene>.tsv`) when there is one: a few are shifted
  from the XML position (`native_settlement_shift_*.tsv`).
- A pin placed on the map stores world metres, not UV, so a re-baked map with a different frame or size does not move
  it.
- A `WorldMapTransform` static class holds W, B, MS and the texture size, read from the JSON that the bake writes next
  to the texture, so the code never hard-codes the frame.

## 5. Performance

- One map texture (4096², BC7 16 MB, or BC1 8 MB). It loads on first open, or in the background at mission start
  (about 100–200 ms for DDS, more for PNG). At most four 2048² detail tiles are in view at deep zoom (4 MB each in
  BC7). The fog's dynamic texture is one more 2048² (16 MB RGBA).
- Markers: about 440 settlements (positions fixed, colours only on owner change), at most 20 objectives, at most 100
  parties seen, and pins. Screen positions are recomputed only on pan or zoom, and markers outside the viewport are
  culled (`IsVisible`). Live data (the player, moving parties, tracked objects) refreshes at **4 Hz**, the player
  arrow every frame. That is well under 1 ms a frame, next to the 12 ms per 1,000 fighters already spent on
  battles.
- Map closed: no layer and no VM. Only the fog bookkeeping runs (0.5 s timer, microseconds) and the waypoint HUD when
  a waypoint exists.
- No Harmony is needed for phases 1–2. The texture and fog work through engine calls that exist (to be confirmed by
  the spikes noted above).

## 6. Phased plan

Each session estimate assumes one focused Claude session with an in-game check through the test harness
(`livingnew town_EN1 1 play:map`).

| Phase | Scope | Done when | Effort |
|---|---|---|---|
| **1. Static map and player** | Bake step in the world build (`--bake ... --size 4096`, to DDS). Texture provider spike. `WorldMapView`, VM and prefab; M opens and closes; zoom and pan; player arrow and heading; legend; distance readout; "doesn't open in menus or battles" rules. | M opens the map over the running world in under 1 frame after the first load; the arrow sits on the player within 1 px at 1x; `play:map` opens, zooms, pans, closes and verifies the transform at three towns. | 2–3 sessions (texture spike 0.5) |
| **2. Markers and fog** | Live settlement icons (owner colour and events, siege and raid state), live localised names with level of detail, hideouts (`IsSpotted`), quests through `VisualTrackerManager`, parties and armies seen with last-seen memory, encyclopedia link and tooltips. Fog grid, saving and its rendering (dynamic texture spike, or the widget fallback). Icon sheet (`--icons`). | A conquered castle changes colour while the map is open; a spotted hideout appears; a tracked quest's pin follows its target; fog survives save and load; `play:map` covers all of these. | 4–5 sessions |
| **3. Waypoints, compass, auto-ride** | Pins and waypoint (saved), HUD compass strip or world marker with distance, "track quest", auto-ride along roads with its stop rules. | Set a waypoint 10 km away, follow the compass on foot, then auto-ride by road to it with a stop when a hostile party appears; `play:map` covers it. | 3–4 sessions |

Total: about 9–12 sessions. Phase 1 alone already gives a usable navigation aid.

## 7. Decisions for the user

1. **Accuracy.** The prototype's geometry is exact (coasts, rivers and settlements where they are in the world) and
   only the drawing is medieval. A real medieval map is distorted: wrong distances, swollen towns, guessed coasts.
   - (a) **Exact geometry, medieval style**, as in the prototype (recommended: the player's arrow must agree with the
     ground for the map to help);
   - (b) lightly stylised: hand-drawn wobble of coasts and rivers by up to ~100 m, oversized icons; harmless;
   - (c) deliberately distorted (a "period" map). This conflicts with the player arrow, so the arrow becomes
     approximate.

   A gameplay variant of (b) and (c): map quality improves when you buy better maps from cartographers in towns.
2. **Does opening the map pause?** (a) No, the world runs and a threat closes or warns (proposed); (b) yes, it pauses
   like the escape menu; (c) a setting, default (a).
3. **Fog of war.** (a) On, revealed by travel and saved; (b) off, the whole map known; (c) a setting. Also: what is
   known at the start (home-culture towns? all towns as names only?), and the sight radius: the native spotting range
   scaled (a few hundred metres to ~1 km; to be measured) or a fixed 2–3 km (the prototype's sample).
4. **Names and icons: baked or live.** Live (recommended): localised (settlement names are `{=...}` TextObjects),
   level of detail, owner colours that change. Baked: simpler, English only, fixed. Live labels use a native Gauntlet
   font. A real blackletter would need a font asset made with the mod tools. Bannerlord's own medieval serif is close
   enough to start.
5. **Realm colours.** Show the territory wash and borders (useful, but they must update with conquests, so it would be
   a live layer recomputed from owners), or keep only the owner-tinted icons and the realm names (simpler, closer to a
   period map).
6. **Parties on the map.** Only those seen (proposed), or also those reported (rumours, scouts, army messages).
7. **Auto-ride.** In or out of scope? It is real-time riding, not fast travel, but it does take the hands off the
   reins.
8. **Key.** M, rebindable. Check for clashes with any key the player uses in missions.

## 8. Data notes from the prototype

- 440 settlements from `NavalDLC/ModuleData/settlements.xml`: 57 towns, 76 castles, 307 villages; 29 ports from the
  scene's `_port` pieces. There are 99 `Hideout` settlements with positions. The "297 hideout spots" are presumably
  the spots inside the hideout scenes, so the map uses the 99 settlements.
- Owners: clan to `super_faction` (`spclans.xml` and NavalDLC `clans.xml`), 9 kingdoms; a village takes its bound
  town's or castle's owner.
- Rivers exist in both the campaign navmesh (973 River faces) and the world's height field (carved channels), and
  they agree.
- The heights carry settlement pads and holes (their scenes supply the ground). The map fills them from the
  surrounding ring.
- 69,485 campaign map trees: 49k spruce, 19.5k beech, 943 acacia. They give the forest density directly.

## 9. Traveller's map and orientation

User decision (2026-10-15): the precise map above is "a bit too perfect". Keep it as an option, and make the default
a **traveller's map**: a credible period object, built on the road system, with **no marker for the player**. You find
your way by roads, signposts, landmarks, towns and the sun, and by asking your companions and soldiers where they
think you are. Their answers vary with who they are. Over time you learn to recognise your surroundings yourself.

### 9.1 The prototype

User decision (2026-10-15, second pass): the first traveller sheet was still too accurate ("medieval maps were not
that accurate, it should be somewhat crude"). The crude sheet is now the default traveller style; the earlier,
nearly accurate one stays available as `traveller_fine`.

`python tools/world/map_prototype/render_map.py --style traveller` (code in `traveller.py`, which reuses
`render_map.py`'s data loading; `--style precise` is still the default there and is unchanged). It takes 2-4 minutes
from cached heights and writes:
- `calradia_travellers_map.png`: the sheet at 3600 px, with `_preview.jpg` at 1600 px;
- `calradia_travellers_map_annotated_preview.jpg`: the same sheet with a sample of the owner's annotation layer;
- `calradia_travellers_map.json`: the transform, including the distortion grid and its inverse (9.6), the warp's
  statistics, and the names as this scribe spelled them.

`--style traveller_fine` writes the same set as `calradia_travellers_map_fine*`: the earlier sheet, with about 2 %
distortion (`calradia_travellers_map_fine_preview.jpg` is kept for comparison).

**What the real maps got wrong.** The crude sheet copies the errors of the 12th-14th century itinerary and regional
maps, not just their look:
- **The Gough Map** (c. 1360, Bodleian): routes as red lines with the distance between towns written on them, towns as
  pictograms drawn bigger for bigger places, rivers prominent. Positions are good in England but vary by region:
  Scotland, then a foreign country, is poorly drawn ([Wikipedia](https://en.wikipedia.org/wiki/Gough_Map),
  [Bodleian](https://blogs.bodleian.ox.ac.uk/maps/2020/04/22/mr-goughs-map/)). Distortion-grid studies find marked
  regional differences in accuracy
  ([QUB](https://pure.qub.ac.uk/en/publications/cartographic-veracity-in-medieval-mapping-analyzing-geographical-),
  [Liverpool](https://www.liverpool.ac.uk/geography-and-planning/research/mapping-lineages/digitising-and-analysing-maps/)).
  Recent work reads the red lines as routes or drawn distances rather than surveyed roads
  ([IHR blog](https://blog.history.ac.uk/2022/04/the-gough-map-project-a-tale-of-two-maps/)).
- **Matthew Paris's maps of Britain** (c. 1250): built along the road from Dover to the north, so the island is drawn
  along that spine and the south-east is distorted to stress it
  ([Old Hampshire Mapped](https://oldhampshiremapped.org.uk/hantscat/html/HMAP0352.htm),
  [oldmap.co.uk](https://oldmap.co.uk/the-matthews-map/)). His **itinerary** from London towards Apulia and Jerusalem
  is a strip of towns joined by lines with the days between them; the order of the stops matters, the geography
  does not ([Medieval Itineraries](https://www.peterrobins.co.uk/itineraries/paris.html)).
- **The Tabula Peutingeriana** (13th-century copy of a Roman road map): a roll about 6.75 m by 0.34 m, so north-south
  is squeezed and east-west stretched, and the seas become thin channels. The network of roads and stations stays
  correct ([Britannica](https://www.britannica.com/topic/Peutinger-Table),
  [Geographicus](https://www.geographicus.com/cartocuriosity-the-peutinger-table-an-ancient-roman-map.html)).
- **Arab and portolan-era sketch maps:** the Balkhi school (al-Istakhri, Ibn Hawqal) drew seas as smooth geometric
  shapes and rivers as straight strokes. Portolan charts are the opposite case: coasts good where sailors went,
  interiors empty.
- **Scribal error:** the Hereford Mappa Mundi labels Africa "Europa" and Europe "Affrica", left uncorrected because the
  gold lettering went on last ([Carleton](https://hist231.hist.sites.carleton.edu/items/show/5)).

The common rule, and the sheet's: **topology right, geometry wrong.** Every road joins the right places in the right
order, and nothing changes side of a river or coast. Distances and angles are wrong, room on the page goes to what
travellers know, and the far places are vague, empty or guessed. The day counts along the roads, the useful part,
stay approximately right.

| Layer | Source | Treatment (crude sheet; the fine sheet as before unless noted) |
|---|---|---|
| Roads (the backbone) | The **258 native fortification neighbour pairs** from `settlements_distance_cache_Default.bin` (ROADS_DESIGN 2.1), each routed over a 163 m cost grid: land only, slope, campaign Mountain x3.5, rivers x9 except at the 22 bridge sites in the campaign navmesh's UnderBridge faces, with reuse discounts so routes merge (the coarse pass of ROADS_DESIGN 5.5) | Faded vermilion ink with a varying pen width and a hand wobble. **Main roads** are drawn heavier: the 114 links that carry the most town-to-town shortest journeys (edge betweenness over the 57 towns). Once `native_road_graph_<scene>.tsv` exists, the bake draws that instead. |
| Distances | The navmesh path length of each pair (from the same cache) / **3.9 km, a day's march on foot** (GAMEPLAY_PLAN pacing: 1.4 m/s over a 47-minute day) | Not touched by the warp. Written at each link's midpoint, to the quarter day, in a medieval hand (`¾`, `j`, `j¼`, `ij`; a final i is written j). 233 of 258 links have room. The navmesh lengths are about 0.9 of the routed lengths, so the days stay approximately right. |
| Settlements | `settlements.xml` and our placed centres | **Size by importance:** the 57 towns scale by prosperity rank (glyph x0.74 to x1.6, names 23 to 42 pt), the 76 castles are small towers (x0.7), and only **6 villages** are drawn: the largest on the main roads, at least 1.5 km apart (the fine sheet draws 30). Each name has a 22 % chance of a scribal variant (u for v, c for k, y for i, a doubled or dropped letter, a final e). That gives 35 of 139 here, listed in the JSON as `names_as_written`. The hand is looser (letter jitter x1.45). |
| Mountains | The precise map's mountain score | **Symbolic bands where travellers meet them:** the mountain (90th percentile) and hill (81st) masks are warped and thinned to ridge lines. They are drawn as **chains of humps along the ridge**, but only within about 1.3 days (mountains) or half a day (hills) of a road. Far ranges get nothing, or a few humps under a "here are wild hills" note. Peaks are named only where the roads see them. (The fine sheet fills every mountain area with rows of humps.) |
| Forests | The campaign map's 69k trees | **Clumps lining the roads they border:** sampled 25-55 px either side of each road, where the forest cover is. The interior of a far forest stays empty. |
| Rivers | Campaign River and NonNavigableRiver faces | **Only what travellers know, schematically.** The traced lines are kept only within about a day of a road, then simplified to a few straight strokes. Each of the 52 road crossings is a fixed vertex, so the bridge or ford sits on the river. The vertex next to any settlement is also kept, so no place changes bank. 31 known stretches are drawn, against 56 traced. Bridges (34) are small arches; fords (18) are three ticks, with one "ford" word per cluster. |
| Coast and sea | Heights | **Schematic:** the land is smoothed hard (300 m where known, 760 m where unknown), and low-frequency noise exaggerates or erases bays and peninsulas, more where unknown. It is then contoured on the sheet and simplified to a few strokes (Douglas-Peucker: 10 px tolerance where known, 44 px where unknown), with long strokes drawn freehand with gentle bulges. **Topology guards:** every road, town and castle is forced onto land (0.00 % of road points end up at sea), and a sea channel along the Voronoi boundaries of separate landmasses keeps any two from merging. Land at the world's edge runs off the sheet instead of ending in a straight line. The stroke is heavier where known and broken where guessed. The sea is still a grey-green wash with broken rows of wavy hatching. |
| Landmarks | Found in the geography | The peaks the roads see, the inland lake ("Lake of Makeb"), 3 straits, 4 capes, the open seas and two ships. The names are **placeholders** (decision 10). |
| The unknown | Certainty from the roads | **Certainty** comes from the roads (main roads count double), towns, castles and the ports' coasts. More than a day from any road it is near zero. The biggest unknown patches are left empty with a note chosen by the terrain ("here are wild hills", "great woods, no road", "unknown", "waste land, unknown"), plus "of this coast nothing is known" off the least known coast. |
| Regions | The cultures of the towns and castles | Old peoples, not current owners: IMPERIUM, VLANDIA, BATTANIA, STURGIA, NORDLAND, ASERAI, KHUZAIT, in faded red spaced capitals under everything. |
| Imperfection | `traveller.Warp.crude` | A smooth, fold-free warp on a 97x97 grid, built from five parts. (1) The whole drawing is **35 % longer along the main roads' principal axis and 25 % narrower across it** (like Matthew Paris and the Peutinger roll), turned 6-9°. (2) A **cartogram step** spreads the road web and squeezes empty land and sea (`D = k grad(phi)`, `lap(phi) = road density - mean`). (3) Three long sinusoids per axis (wavelength 1.3-2.4 map widths). (4) More wander where unknown. (5) Islands moved by 3-5 % of the map and resized (x0.6-0.8 or x1.25-1.5). What the travellers know (roads, towns, castles) is then fitted to the frame; the unknown may run off it. The non-affine part is scaled down until `det(I + grad D) >= 0.3` everywhere, so nothing folds. **Result:** after removing the best-fitting rotation and scale, positions are off by 4.4 % of the map on average (RMS) and up to 15.5 % (about 8 km, two days). Local scale runs from 0.51 to 1.04 of the mean (5th-95th percentile), with 8° net rotation. Each region's own layout stays usable. *(The fine sheet: about 2 % sinusoids, 1.3° rotation, 1.5 % extra wander where sparse; largest shift 2.4 km.)* |
| Furniture | | No scale bar, compass rose or player marker. The four quarters are marked by the sky: the pole star at SEPTENTRIO ("the star that does not move"), the noon sun at MERIDIES, the rising sun at ORIENS and the setting sun at OCCIDENS, each with a face. A title box ("Itinerarium Calradiae ... as told by carters, pilgrims & the men of the caravans, copied at Diathma, in the year 1084") and a note on distances with a hand-ruled "about a day's march": 7 % short and drawn at the sheet's median scale at the towns, so it is wrong elsewhere, as it should be. Two margin notes from an earlier owner; on the crude sheet a third, after Matthew Paris: "had the skin been longer, the land had been drawn longer". |
| Paper | | Mottled, foxed parchment, folded in four (ridges, shadows, ink rubbed away along the folds and worn at the crossing), nine creases, a tea stain with a tide line, a wax drop, paper grain over the ink, and a deckle edge with small tears and a worn corner, on a dark table. |
| Annotations (second image) | A sample journey to Epicrotea by Dijkstra over the link graph. The start is the town 4-8 stops away whose road length (navmesh, not sheet) is nearest 32 km: Baltakhand, 7 stops, 24 km of road | Everything goes through the sheet's mapping, so it lands where this sheet draws those places, not where they are. In the owner's darker, bluer ink: ticks at the places passed and 2 visited earlier, "set out from here, 3rd of spring", "good inn - the Red Ox". In pencil: the ridden route (gone over twice in places), a dashed leg off the road, a ford circled with "ford too deep after rain", and **Ulfr's circle** with "Ulfr reckons we are here" and his words, "half a day north of Epicrotea, by the river". The true position and his guess are chosen in **world** metres (on true land, by the true river) and then mapped onto the sheet. His words come from the world, not the sheet. The circle's radius is half a day's march times the warp's **local scale** at his guess. The JSON records the true and guessed positions in world metres and on the sheet. |

### 9.2 Two styles, and maps as items

- **Setting:** `Map style: Traveller (default) / Precise`. Precise is sections 1-8 unchanged (player arrow, compass
  strip, waypoint). Traveller replaces the player arrow, the waypoint bearing and the fog of war with the systems
  below. Both use the same `WorldMapView`, prefab and texture provider (3.1); only the texture, the layers and the
  allowed markers differ.
- **Optional: maps are items** (decision 2). You buy a map of a region in its towns, from the general goods
  merchant, a scribe at the tavern, or a ship's chandler in ports. Each region map comes in three qualities:

  | Quality | Distortion | Detail | Price (sketch) |
  |---|---|---|---|
  | Itinerary | the crude sheet, `--style traveller` (up to about 15 % off, schematic coasts) | roads, towns, castles and distances; a few villages, rivers at the crossings, ranges and woods along the roads | cheap |
  | Regional chart | between the two: `Warp.crude(strength=0.5)` and the fine detail rules | plus large villages, peaks, rivers, bridges and fords | moderate |
  | Chancery or portolan copy | the fine sheet, `--style traveller_fine` (about 2 %), or better | everything; coasts near exact (portolans only sold in ports) | dear, and rare outside capitals |

  - Regions are the culture areas (7) or the realms of 1084 (9).
  - The bake writes one sheet per region and quality: the same script with a region mask and per-quality parameters
    (`--region`, `--quality`; still to add). 21 sheets at 2048² in BC1 is about 4 MB each, loaded on demand.
  - The map screen lays the owned sheets on blank parchment, each with its own distortion, so neighbouring sheets
    disagree slightly at their edges, as real ones do.
  - Losing your belongings (captivity) loses the maps but not your annotations. The annotations live in the
    familiarity save (9.5), so they reappear on a new copy.
  - Without this option, the player owns one crude (itinerary) sheet of the whole world from the start: the default.

### 9.3 Orienting without a marker

**The sun.**
- The game's year is 84 days (4 seasons x 21). Take day-of-year `n` from `CampaignTime.Now.GetSeasonOfYear` and
  `GetDayOfSeason` (spring day 1 is the vernal equinox), the hour `h` from `CampaignTime.Now.CurrentHourInDay`, and a
  latitude of about 42° N.
- Then:
  - declination: `δ = 23.44° · sin(2π · n / 84)`;
  - hour angle: `H = 15° · (h − 12)`;
  - elevation: `asin(sin φ sin δ + cos φ cos δ cos H)`;
  - azimuth: `atan2(sin H, cos H sin φ − tan δ cos φ) + 180°`, measured from north, clockwise.
- What it gives:
  - at noon the sun stands due south: 71° high in midsummer, 25° in midwinter;
  - it rises at about 58° (north-east) in summer, due east at the equinoxes, and at 122° (south-east) in winter;
  - shadows point north at noon.
- **The world's sun must be this sun.** The open-world mission's atmosphere is driven from C# (`Scene.SetSunAngleAltitude`
  is a live setter: memory "atmosphere-weather-seasons"). Feed it the same formula, with world north = +y. The sky the
  player reads is then a true compass, and the map's quarter suns say which way it lies.
- `MapWeatherModel.GetAtmosphereModel(CampaignVec2)` returns the native `AtmosphereInfo` (its `SunInfo` carries an
  altitude and angle). Use it for colour and brightness; keep the direction from the formula unless the native one
  turns out to be the same (confirm in the decompilation).
- **At night: the pole star.** Check whether the native night sky has stars that rotate. If not, add one fixed bright
  star decal on the sky dome at north, 42° up (a half-day spike). Overcast or rain hides sun and stars
  (`GetWeatherEventInPosition` not `Clear`).

**Roads, signposts and milestones** (ROADS_DESIGN 6 and 7.4):
- **A road is a line you can follow without knowing where you are.** Every road on the sheet ends at a named place,
  and that is what the sheet is for.
- **Signposts at junctions and gates.** In traveller style the `InteractionHub` prompt reads "Ortysia, Lycaron" with
  the arms pointing, and distances in days ("Ortysia, ¾ day") instead of km. Reading one is a **fix** (9.5): it gives
  your exact position. It inks the junction on your map ("a signpost here"), resets your dead-reckoning error, and
  names the roads.
- **Milestones** (Empire T1 roads, every Roman mile): "Lycaron XII". They are a fix along that road, and Imperial
  roads become the easiest country to navigate, as they should be.

**Landmarks visible from afar.**
- Settlement skylines: the far models from `far_models.py` show walls and towers several km away.
- Peaks: the sheet's named peaks are the same hills in the world, enlarged on the paper.
- Coasts, straits and lakes.
- When one is in view, a familiar player recognises it (9.5); otherwise it is only what the eye sees. The sheet's
  landmark table (bake output) lists each landmark's world position, so the game knows which named feature is in view.

**A compass.**
- Period-appropriate: Neckam describes the magnetised needle around 1190; it reached Mediterranean and North Sea
  sailors first, and the dry pivoted compass came about a century later.
- The item is a **lodestone and needle** in a small water bowl. It is sold only in ports, by Nord and Aserai traders
  (and Sturgian ports), and is rare and dear.
- It adds a small HUD needle pointing north, with some jitter. It only settles when you stand still for 2-3 seconds,
  not at a gallop. It gives direction, never position.
- At sea it reduces dead-reckoning growth (9.7). On land it is mostly a fallback for overcast days.

### 9.4 "Where are we?"

**Who you can ask, and how.**
- **A companion:** walk up and talk (physical-first). There is a new player line in the hero conversation hub:
  `CampaignGameStarter.AddPlayerLine("cwe_where_are_we", "hero_main_options", "cwe_where_answer", "{=}Where do you reckon we are?", condition, null)`
  plus the matching `AddDialogLine`, which reads the answer text from a `MBTextManager.SetTextVariable`.
- **Your scout:** `MobileParty.MainParty.EffectiveScout`, or `GetRoleHolder(PartyRole.Scout)`. A hotkey (rebindable;
  the map-bar keys I, P, C, L, K, J and N are taken, so pick a free one after a clash check) asks the scout, or the
  best companion if there is no scout.
- **"Ask the men":** from the hotkey's second press, or the map screen. The best-placed troop in the roster answers
  ("one of your Battanian archers reckons ...").
- **From the map screen:** an *Ask...* button lists the party's heroes with portrait, culture and Scouting.
- The answer appears as quick information with the asker's portrait:
  `MBInformationManager.AddQuickInformation(text, 0, hero.CharacterObject)` (confirm the 1.5.5 signature). Optionally
  it also draws a pencil circle on the map.
- **Locals:** villagers, caravan masters and shepherds met on the road answer with near-exact knowledge of their own
  area ("Epicrotea? Follow this road, you'll be there by noon"). The same model applies with a large home bonus.

**The accuracy model.** The answer is an estimate `e = p + N(0, σ²)` (2-D) of the true position `p` (the player
agent's world position). σ in metres is

`σ = max(150, σ_skill · f_region · f_time · f_fix · f_light · f_weather)`

| Factor | Rule | Values |
|---|---|---|
| `σ_skill` | `2400 · exp(−S / 140)`. S is `hero.GetSkillValue(DefaultSkills.Scouting)`, or `CharacterObject.GetSkillValue(...)` for a troop; troops of tier ≥ 4 get at least 30 | S 0: 2.4 km (over half a day). S 50: 1.7 km. S 100: 1.2 km. S 200: 0.58 km. S 275: 0.34 km. |
| `f_region` (culture) | The region's culture is the `Settlement.Culture` of the nearest settlement; the asker's is `Hero.Culture` / `CharacterObject.Culture` | Within a day of `Hero.HomeSettlement` or `BornSettlement`: 0.3. Own culture's region: 0.55. A neighbouring culture: 0.9. Foreign: 1.25. |
| `f_time` (been here before) | Hours the asker has spent in this region (9.5 tracks companions while they are in the party) | `1 / (1 + hours / 24)`, at least 0.45 |
| `f_fix` (references and recent travel) | Distance and route since the last fix (a settlement visited, a signpost or milestone read): on roads the error barely grows; off road it grows with the distance | `(1 + offroad_km / 5 + road_km / 40)`, times 0.35 when standing on a road, 0.25 when a settlement is in sight (≤ 2 km, its far model visible), 0.6 when a named landmark is in sight |
| `f_light` | `CampaignTime.Now.IsNightTime`, or the hour within 1 h of sunrise or sunset | Day 1.0. Dusk 1.3. Night 1.8; 1.4 with a clear sky for Scouting ≥ 100, sailors, Khuzait and Aserai (they read the stars). |
| `f_weather` | `Campaign.Current.Models.MapWeatherModel.GetWeatherEventInPosition(mapPos)` (`MapWeatherModel.WeatherEvent`) | Clear 1.0. LightRain 1.2. HeavyRain 1.5. Snowy 1.4. Blizzard 2.2. NavalDLC's storm value (5) at sea 2.0. |

**Wrong answers.**
- With probability `P = clamp(0.22 − S / 500, 0, 0.22) · min(1, f_region)`, the asker confuses the place with a
  lookalike. For example, two castles of the same culture, the wrong side of a river, or the next valley.
- The estimate is then set 2-4 σ away towards that reference, and stated with the same confidence.
- So a bad scout is not just vague but sometimes wrong. With skill and familiarity, P falls to 0.

**From the estimate to words.**
- Candidate references:
  - the towns, and the castles and villages the asker knows (their culture region, or places the party has visited);
  - the road graph ("on the road from Lageta to Rhotae");
  - rivers, bridges and fords;
  - the bake's landmark table (peaks, lakes, straits, capes).
- Score each as salience over its distance **from `e`, not `p`**. Take the best within 1.5 days, plus an optional
  qualifier: "by the river", "in the hills", "near the coast".
- **Distance words:**

  | Distance from the reference | Words |
  |---|---|
  | under 0.6 km | "just outside" or "within sight of" |
  | under 1.5 km | "an hour or two" |
  | under 2.5 km | "half a day" |
  | further | "a day" |

- **Direction precision follows σ:** 8 points when σ < distance / 2, 4 points when σ < distance, else "somewhere
  near".
- **Hedging follows σ:** "I'd swear we're ...", "I reckon ...", "Somewhere around ..., but don't hold me to it".
- Lines vary with the culture's voice (a Khuzait reckons by the sun's height, an Aserai by the stars, a Nord by the
  coast).
- Example (the prototype's annotation, generated from the geometry): "half a day north of Epicrotea, by the river".
- **The pencil circle:**
  - centre `e`, radius 1.2 σ, drawn through the sheet's distortion (9.6) so it lands where the map draws those places,
    with the radius times the warp's local scale at `e` (the crude sheet's scale varies by about 2:1);
  - labelled with the asker's name and the day;
  - the last three circles are kept, fading after two days.
  - Whether a circle is drawn at all is decision 3.

**XP and cooldown.**
- XP: `hero.AddSkillXp(DefaultSkills.Scouting, 25)`, +25 if the true error came out under σ. At most once per asker
  per campaign hour; troops get none.
- Cooldown: the same asker repeats the same answer ("As I said, ...") until the party has moved more than σ/2 or two
  campaign hours have passed (about 4 real minutes). This stops re-rolling for a lucky answer.

**Native types and how to read them** (all exist in the 1.5.5 `TaleWorlds.CampaignSystem.dll`; check signatures in
the decompilation before coding):

```csharp
var party = MobileParty.MainParty;
Hero scout = party.EffectiveScout;                                   // or party.GetRoleHolder(PartyRole.Scout)
foreach (TroopRosterElement e in party.MemberRoster.GetTroopRoster())
{
    CharacterObject c = e.Character;                                 // c.IsHero ? c.HeroObject : a troop type (e.Number of them)
    int s = c.GetSkillValue(DefaultSkills.Scouting);                 // Hero.GetSkillValue for heroes
    CultureObject cu = c.Culture;                                    // cu.StringId: empire, vlandia, sturgia, battania, nord, aserai, khuzait
}
Settlement home = hero.HomeSettlement ?? hero.BornSettlement;
Settlement near = NearestSettlement(worldPos);                       // our placed centres (native_settlements_<scene>.tsv)
CultureObject regionCulture = near.Culture;
CampaignTime now = CampaignTime.Now;                                 // now.CurrentHourInDay, now.GetDayOfSeason, now.GetSeasonOfYear, now.IsNightTime
var weather = Campaign.Current.Models.MapWeatherModel;
MapWeatherModel.WeatherEvent w = weather.GetWeatherEventInPosition(LivingWorld.SceneToMap(worldPos).ToVec2());
Vec2 wind = weather.GetWindForPosition(mapPos);                      // at sea (NavalDLC overrides it)
hero.AddSkillXp(DefaultSkills.Scouting, xp);
```

### 9.5 Familiarity: the player learns the land

**`TravelFamiliarityBehavior : CampaignBehaviorBase`**, saved through `SyncData` as strings (like the fog in 3.5).
- **Per settlement** (440): visits, the first and last visit day, and hours spent within 2 km. A "region" is a
  settlement's Voronoi cell, using our placed centres, so there is no extra geometry. It accumulates on
  `CampaignEvents.HourlyTickEvent` from the player agent's position.
- **Per companion:** the same hours array for each hero while they are in the party, so Ulfr learns Epicrotea's
  country by riding through it. That is 440 floats per hero, which is negligible.
- **Fixes:** the last fix (time, position, kind), the road and off-road km since then (sampled every 2 s), and the
  pencil route legs. These feed `f_fix` in 9.4.
- **The player's own reckoning:** the same model with `Hero.MainHero`'s Scouting and familiarity. "Where am I?"
  asked of yourself (map screen button, no cooldown) gives your own guess in your own words.

**What familiarity changes:**
- **Ink on the map:**
  - a visited settlement gets a tick in your ink;
  - a village or castle missing from the sheet gets its name written in, in your hand, at its sheet position (through
    the distortion);
  - a signpost read adds a small junction mark.
  - That is the annotated image's ink layer, generated, not hand-placed.
- **The pencilled route:** at each fix, the leg from the previous fix is pencilled in, along the roads if you used
  them, else a dashed straight line. It is never drawn up to your live position: that would be a marker by another
  name.
- **Recognition (implicit; decision 3):**
  - in a region with 12 or more hours, approaching a known settlement (its far model in view, 2 km or less) shows a
    one-line HUD note "Epicrotea, ahead" instead of nothing;
  - on a road whose next town you have visited: "You recognise the road to Epicrotea";
  - an unfamiliar town is "a walled town ahead" until you enter it or read a signpost.
- **"Eventually you recognise your surroundings anyway":** in regions with 48 or more hours and at least 3 visits,
  your own σ falls under about 400 m. Optionally, and only there, the map shows a faint pencil "about here" ring of
  your own reckoning, refreshed when you open the map. Elsewhere, nothing.

### 9.6 UX

- **M** opens the sheet over the running world, as in 3.1 and 3.7: it doesn't pause by default, and a threat closes it
  or warns.
- **Zoom** is 1x-4x: the sheet is coarse and deeper zoom shows nothing more.
- **There is no "centre on player"** (Space centres on the last fix or the newest pencil circle) and no follow mode.
- **Layers:** the baked sheet, then the owner's ink (generated: ticks, written-in names, junctions), then pencil
  (route legs, companions' circles, the player's pins and notes).
  - The player's pins become **pencil marks with a typed note**: right-click to place, Shift+right-click to rub out.
  - Notes are rendered in a handwriting font as live text. The baked sheet's own names stay baked (decision 6).
- **Asking from the map:** the *Ask...* button (9.4). The answer appears as a speech line at the bottom of the screen
  and the circle draws itself in pencil.
- **What replaces the precise marker:**

  | Precise style | Traveller style |
  |---|---|
  | Player arrow | Nothing. Instead: the sun and sky, the companions' circles, your own reckoning, the pencilled route up to the last fix. |
  | Waypoint compass strip (3.4) | Only with a compass item, and then only the cardinal points, never a bearing to a target. |
  | Auto-ride "to the waypoint" (3.4) | **"Follow this road to X"** where you stand on a road. X comes from the road graph, the same as the signpost. You don't need to know where you are to follow a road. |
  | Quest pins | Allowed for quests that name a *settlement* (it is on the sheet). Moving targets get words only: "last seen near Y". |

- **Transform:** a mark at world position `p` goes on the sheet at `B + w2m(p) + D(w2m(p))`. `D` is bilinear on the
  n x n grid in `calradia_travellers_map.json` (`warp.n`, `warp.dx`, `warp.dy`, in pixels of the map square; 97x97 on
  the crude sheet, 65x65 on the fine one; clamped outside the square). The `WorldMapTransform` from section 4 gains
  this one lookup. The crude warp is too strong for fixed-point inversion. A pin or click on the sheet is mapped back
  with the stored inverse, `p = q + E(q)`, bilinear on `warp.inverse` (161x161, built by Newton steps; residual under
  0.01 px). It is stored in world metres. The fine sheet has no inverse grid and still inverts with fixed-point steps,
  as `Warp.inverse_maps` does. A circle or ring of a given ground size is scaled by the local scale `sqrt(det J)` at
  its centre (`Warp.local_scale`).
- **The bake** is the same builder step as section 2, with `--style traveller`. The sheet carries its own names,
  because hand lettering can't be done live in Gauntlet. Ship it at 4096² in BC7, the same budget as the precise base.
  The landmark table and the road graph (links, crossings, distances) go out as JSON beside it for 9.3 and 9.4.

### 9.7 Edge cases

- **At sea** (War Sails):
  - The skills: use `NavalSkills.Mariner` (or the navigation-flavoured one of Mariner, Boatswain and Shipmaster;
    check the perks) in place of Scouting for estimates at sea.
  - Any hero with Mariner of 50 or more counts as a sailor: no foreign-region penalty within sight of a coast, and
    the night factor drops to 1.2 under a clear sky (the pole star).
  - Dead reckoning grows with distance out of sight of land (`f_fix` +1 per 4 km). The compass halves that growth.
  - Coasts and capes are the references ("two hours off Cape Lysia, the land to port").
  - The portolan quality (9.2) is sold in ports.
  - Storms (`WeatherEvent` 5) at 2.0.
- **Inside interiors** (sky pockets above the settlements):
  - Everyone knows where they are ("In the tavern at Epicrotea, captain"). Being inside is a fix.
  - The map opens; there is no circle, and the settlement gets its tick.
  - The pocket's real position is the sky above the town. The behaviour must use the settlement, never the agent's
    position.
- **In a settlement's streets:** a fix. Ticked on entry, through `SettlementPresence` (Phase 1).
- **In battle, a siege deployment or captivity:** the map doesn't open (3.1) and you can't ask. In captivity the
  map items are taken (9.2), but your annotations are kept.
- **Alone** (no companions, no troops): your own reckoning and locals only.
- **In an army you don't lead:** ask your own party; the army leader's scouts aren't yours.
- **Fog, night or a blizzard:** landmarks and skylines are out of view, so the "in sight" bonuses don't apply. That
  needs a visibility distance from the weather, the same one the spotting decision in 3.3 needs.

### 9.8 Effort

Effort assumes section 6's phase 1 already exists: the view, the VM, the prefab and the texture provider.

| Phase | Scope | Done when | Effort |
|---|---|---|---|
| **T1. Sheet and style** | Bake `--style traveller` in the world build (and the landmark and road JSON). The style setting. The traveller layers in the VM: no arrow, ink ticks from visits, the transform with D. | M shows the sheet with no marker; a visited town gets its tick at the right place on the distorted sheet; `play:map` checks three towns through D. | 1.5-2 sessions |
| **T2. Sky and signs** | The sun driven by the 9.3 formula (shared with the atmosphere work), the pole-star spike, the compass item and needle, signposts and milestones read as fixes (depends on ROADS W1). | Noon shadows point north in-game in summer and winter; reading a signpost inks the junction; the compass settles only when still. | 2 sessions (plus the roads dependency) |
| **T3. Where are we?** | The model, the reference picking and wording, the conversation line, the hotkey, the map button, the circles, XP and cooldown, locals. | `play:whereami`, unattended: 40 samples at known spots with test heroes of Scouting 0/100/250, home and foreign, day and night. The measured error matches σ (median about 1.18 σ), wrong answers stay at or below P, and the wording names a reference within 1.5 days. | 2-3 sessions |
| **T4. Familiarity** | The behaviour and save, the companions' hours, fixes and dead reckoning, route legs in pencil, recognition lines, your own reckoning, typed pencil notes. | Save and load keep ticks, notes and hours; a second ride through a region gives tighter estimates and the "ahead" line. | 2 sessions |
| **T5. Maps as items** (optional) | Region and quality bakes (`--region`, `--quality`), the items, sellers in towns and ports, composing the owned sheets, losing them in captivity. | Buying a better Vlandian map visibly sharpens Vlandia on the sheet; the at-sea portolan is sold only in ports. | 2-3 sessions |

Total: about 8-10 sessions on top of the precise map's phase 1; T1 and T3 alone give the core of the idea.

### 9.9 Decisions for the user

1. **Default and option.** Traveller is the default and precise a setting (proposed). Alternatively, precise is a
   rare, dear item, "a copy from the Imperial chancery", rather than a setting.
2. **Maps as items:**
   - (a) regional sheets in three qualities, bought in towns;
   - (b) one regional-chart sheet of the whole world from the start (proposed for a first build, with (a) later);
   - (c) a crude sheet of your home region only, at the start.
3. **How much help from recognition:**
   - (a) none beyond your eyes and your companions;
   - (b) subtle HUD lines in familiar regions (proposed);
   - (c) (b) plus your own pencil "about here" ring in very familiar regions.
   - Also: do companions' answers draw a circle on the map, or stay words only?
4. **Wrong answers** at low skill (up to about 20 %, proposed), or always honest but vague.
5. **Orientation of the sheet.** North-up (proposed: the sun motifs make the quarters explicit), or east-up like
   Matthew Paris and the mappae mundi: authentic, but it fights every instinct.
6. **Names baked** in hand lettering, English only (proposed), or live, localised labels in a Gauntlet font, which
   looks less like a period object.
7. **Fog of war** with the traveller style: dropped, since the sheet is a bought document and visits are inked
   instead (proposed), or kept.
8. **The compass:** none; rare, from port traders (proposed); or common.
9. **Auto-ride** in traveller style: "follow this road to X" only (proposed), or none.
10. **Landmark names:** the prototype's placeholders ("the White Mount", "Narrows of Varcheg") or a hand-written
    names table per culture's language (proposed; the bake reads it).
11. **Distance units on the sheet:** days on foot (prototype), or leagues and miles (more period, less useful).
12. **The ask hotkey**, and whether "ask the men" exists or only heroes answer.

## 10. Implementation status (2026-10-15, branch `claude/world-map-m`, not yet run in game)

**Bake** (`render_map.py --bake`, with `bake.py`): a DDS with a full mip chain (DXT1, 4096², 13 levels, 11.2 MB; Pillow
encodes each level), written with a unique stamp into `Modules/CalradiaWorldEngine/GUI/MapTextures/`:
`cwe_map_<style>_<stamp>.dds/.json` (+ `.bin`, the warp grids as float32, for traveller sheets),
`cwe_map_atlas_<style>_<stamp>.dds` (the icon atlas, DXT5) and the pointer `cwe_map_current_<style>.txt`. The JSON
carries the landmark table, the road links (world-metre polylines and days), the places the sheet draws and the
scribe's spellings. Commands (about 2 min and 1 min from cached heights):
- `python -I tools/world/map_prototype/render_map.py --style traveller --bake --out <scratch>`
- `python -I tools/world/map_prototype/render_map.py --style precise --bake --no-settlements --no-territories --no-fog --out <scratch>`
  (precise: names stay baked, the settlement icons are live so they take their owner's colour).

Checked offline: the DDS decodes; the transform from the JSON and `.bin` puts Epicrotea and Omor on their drawn icons.

**Game** (`src/Gameplay/WorldMap/`, one view in `GameplayHost.CampaignWorldViews`, one campaign behaviour):
- `WorldMapView`: M opens and closes a layer at priority 45 (`CweWorldMap` prefab); it doesn't open in a conversation,
  a menu other than the unseen visit, the player's battle or captivity, and closes when one starts or a hostile party
  comes within 300 m. The world keeps running (`map_pause=1` pauses it). H asks the scout where we are (twice within 3 s:
  the men).
- `CweMapCanvasWidget`: draws the visible window of the sheet as one quad and every mark as quads (atlas icons, pencil
  and ink strokes, rings); left drag pans, the wheel zooms about the cursor; WASD and +/- from the view; Space goes home
  (precise: the player; traveller: the last fix).
- Traveller layer: ink ticks at visited places (a dot where the sheet doesn't draw the place), the pencilled route leg by
  leg up to the last fix, the last three circles (fading after two days), pencil pins, the player's own ring in a region
  with 48 h and 3 visits.
- Precise layer: the arrow, settlements tinted by owner (towns 1x, castles 1.5x, villages 3x; not in unexplored cells
  except towns), siege and raid flames, spotted hideouts (crossed when cleared), tracked quest targets (the
  `VisualTrackerManager`'s objects), parties seen within 1.5 km (fading for a day; armies bigger), pins and a waypoint,
  the fog veil (512², `CreateFromByteArray`).
- `TravelFamiliarityBehavior` (saved as one JSON string): visits, hours per settlement region for the player and each
  hero in the party, fixes, road and off-road km since the last fix, route legs, circles, pins, fog bits.
- `WhereAreWe`: the 9.4 model (sigma from Scouting, culture and home, hours there, km since a fix, road, settlement or
  landmark in sight, light, weather; lookalike errors; words from the best reference near the estimate; XP and the
  repeat cooldown). Asked by a companion line ("Where do you reckon we are?"), the H key, or the map's Ask buttons.
- Recognition (`Recognition`, user decision: a quiet line): in a region with 12 h, a settlement within 2 km ahead reads
  "Epicrotea, ahead" once visited ("A walled town ahead" before), and on a road towards a visited town "You recognise
  the road to Epicrotea"; once per place per day, as a plain log line.
- Danger (user decision: warn, don't pause): with the map open, a hostile party within 1 km is named with its distance,
  once per party per 30 s; the encounter itself closes the map.
- Settings (`battle_settings.txt`): `map_style` (0 traveller, 1 precise), `map_pause` (0 by decision), `map_arrow_sign`.
- The user's decisions (GAMEPLAY_PLAN "Roadmap decisions", 2026-10-15) all hold: precise is a setting, one crude
  whole-world sheet, quiet recognition plus the ring only in well-known regions, companions pencil their guess,
  low-skill scouts can be wrong, north up, no pause and a warning on danger.

**Test:** `livingnew town_EN1 1 play:map` (not part of `play:all`). It covers the textures, the transform of three towns
on both bakes, open, zoom and pan and close over the running world (screenshots at 1x and 4x), visits, a pencilled leg
and the save string, 60 "where are we" answers against sigma, and 20 veil swaps.

**Needs the in-game spike** (MAP_UI_ENGINE.md 6):
1. Whether Gauntlet samples the DDS mips: the 1x screenshot shows it (shimmer on the hatching and the wave lines).
2. `CreateFromByteArray`'s byte order and release: the veil test paints the top-left red; check the screenshot, and the
   log for "Trying to render a released texture".
3. The rotation sign of a rotated quad (`Rectangle2D.LocalRotation`): the precise arrow should point the way the player
   faces; `map_arrow_sign=-1` flips it.
Also first-run checks: that `EventManager.MousePosition` and `Widget.GlobalPosition` share a space (pan and the
hover), that late `HotKeyManager.RegisterContext` and the `ButtonBrush2` / `BlankWhiteSquare_9` assets are fine, and
that `ClipContents` clips the canvas.

**Not done yet:** written-in names for visited places the sheet doesn't draw (needs live text in a hand font), typed
pencil notes, signposts and milestones as fixes (ROADS W1), the sky and compass (T2), maps as items (T5), the waypoint
compass strip and auto-ride (phase 3), level-of-detail zoom tiles for the precise sheet beyond 4x.
