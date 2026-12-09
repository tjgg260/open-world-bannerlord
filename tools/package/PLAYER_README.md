# Open World Bannerlord (0.2)

> 0.2 NOTE: this draft is older than the 0.2 release. The README in the mod folder and CHANGELOG_0_2.md are the
> truth for 0.2; 0.1.x saves do not load in 0.2. TODO(0.2 gate run): refresh this page from them before posting.

> DRAFT player README (2026-10-15). Shipped as `Modules/CalradiaWorldEngine/README.md` and used for the Nexus and
> Workshop pages. Refresh "Known issues" from GAMEPLAY_PLAN.md before every release. It assumes the P0/P1 gating
> change in README.md section 2.3 is in: the version refusal, no debug keys, `cwe_log.prev.txt`.

Calradia World Engine plays the sandbox campaign inside one seamless 3D world: the whole War Sails map at walking
scale, with no loading screens. 0.2 is the Sargot valley, a new world built from the same map. The campaign runs underneath as usual:
- parties walk the land at their real size;
- battles and sieges are fought where they happen;
- towns, taverns and halls are places you walk into;
- you talk to people by walking up to them.

**This is an early alpha.** Expect rough edges, and read "Known issues" before playing.

## Requirements

- **Mount & Blade II: Bannerlord v1.5.5** (build 1.5.5.124170). The mod patches the engine for this exact build. On
  any other version it switches the open world off and the campaign plays as vanilla. After a game update, wait for a
  mod update.
- **War Sails DLC.** The world is the War Sails map.
- **Harmony** v2.4.2.248 or newer (Nexus: "Harmony" by BUTR; Steam Workshop: "Harmony").
- **Windows 64-bit, 32 GB of RAM.** The game uses about 17-18 GB in the world. With 16 GB, expect stutter or
  out-of-memory crashes.
- **Disk:** about 2 GB, plus room for the settlement pieces the mod unpacks while you play. The game folder must be
  writable (the Steam folder is).
- **Sandbox campaigns only.** Story mode is not supported.

## Install

**Manual:**
1. Download both files: `CalradiaWorldEngine-<version>-core.zip` and `CalradiaWorldEngine-world<N>-cwe_naval_full.zip`
   (one or more parts).
2. Extract them into your Bannerlord folder, e.g.
   `C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\`. Both contain
   `Modules\CalradiaWorldEngine\...` and merge into one folder.
3. When updating: delete the old `Modules\CalradiaWorldEngine` folder first, but keep your `battle_settings.txt`. If
   the world number did not change (`world<N>` in the file name), you only need the new core zip.

**Vortex / Mod Organizer:** install both archives as normal. They share one module folder.

**Steam Workshop:** subscribe to Calradia World Engine and to Harmony.

**In the launcher**, enable and order the modules:

```
Harmony
Native
SandBox Core
Sandbox
StoryMode
War Sails (NavalDLC)
Calradia World Engine
```

## Playing

1. Start a new **Sandbox** campaign (or load one) and finish character creation as usual.
2. On the campaign map, press **Ctrl+O** to step into the world where your party stands.
3. The campaign keeps running underneath. Saving inside the world and loading that save puts you back in the world.

| Key | What it does |
|---|---|
| Ctrl+O | Enter the open world (on the campaign map) |
| M | World map: a hand-drawn traveller's map, not a GPS. It keeps running unless `map_pause=1` |
| H | Make camp and rest (outside towns). On the map screen it asks your scout where you are |
| Y | Send scouts ahead (your fastest riders) |
| Home | Light or put out a torch (`torch_key`) |
| I, P, C, L, K, J, N | Inventory, party, character, clan, kingdom, quests, encyclopedia, as on the campaign map |
| Walk up to someone | Talk prompt: merchants, notables, lords, the party leader you meet |
| Ctrl+E | Enter or leave an interior at its door (fallback while seamless doors are being finished) |
| Esc | Game menu (save, load, options, leave) |

## Settings and turning features on or off

The mod creates `Modules\CalradiaWorldEngine\battle_settings.txt` on first start. Edit it with a text editor while
the game is closed. Settings are read once at start-up. Lines are `key=value`; `#` starts a comment; a key you leave
out takes its default.

| Setting | Default | What it does |
|---|---|---|
| `battle_size` | 2000 | Most soldiers on the field at once, both sides together; reinforcements come up as men fall. 2000 suits a 32 GB PC; stronger machines can go higher (10000 tested) |
| `battle_engine_patches` | 1 | Engine speed-ups for big battles. 0 = the engine's own behaviour |
| `spawn_budget_ms` | 4 | Milliseconds per frame spent bringing men onto the field (whole numbers). Higher = armies form faster, with more hitching |
| `terrain_ring` | 1 | Finer ground near you: the land around you (up to 30 areas of 1.6 km) gets heights every 1.6 m instead of the map's coarse ones. Each area costs one 10-20 ms frame as it comes in. 0 = off (the coarse ground everywhere) |
| `grass_far_distance` | 0 | Grass is the biggest GPU cost. 0 = normal; e.g. `160` thins grass beyond 160 m |
| `day_night` | 1 | The sky follows the campaign clock (sun, moon, darker nights). 0 = the time of day stays as you entered |
| `night_follows_sun` | 1 | Gameplay night (party speed, spotting, bandits) follows the real sunset instead of 22:00-02:00 |
| `pacing` | 0 | **Experimental.** Real-time pacing: parties march at walking speed and a day lasts about 47 minutes; waiting in a town or resting in camp is the only time skip |
| `pacing_walk_speed` | 1.4 | With pacing: metres per second of a party on foot |
| `pacing_wait_scale` | 1 | With pacing: how fast time runs while waiting or resting |
| `party_presence` | 1 | Parties near you walk at their real size (a 300-man army is 300 men) |
| `escort_size` | -1 | How many of your own men walk behind you (-1 = all of them) |
| `world_walkers` | 1500 | Most people walking in the world at once. Lower it on weaker PCs |
| `scouts` | 4 | Riders sent by Y |
| `line_of_sight` | 1 | What you and your scouts know of the parties around follows what could really be seen: hills, woods and walls hide a party, night and rain shorten sight, height lengthens it; the map keeps a party you lost sight of as a fading "last seen" mark, and a column far off is told in a line. 0 = the old plain circle. Needs `sight_<world>.bin` in the world's folder (it comes with the world); without it nothing changes. `line_of_sight_crest=0` stops your scouts looking for high ground |
| `map_style` | 0 | 0 = traveller's map (no "you are here" marker); 1 = precise map with your position |
| `map_pause` | 0 | 1 = opening the map pauses the world |
| `story_popups` | 0 | 0 = War Sails' "Call of the Oceans" pop-up is skipped; 1 = shown |
| `routines` | 1 | Towns keep hours: busy mornings, empty streets at night, merchants home at dusk, guard shifts |
| `curfew` | 1 | Town gates shut after dark. The owner's clan and renowned allies are let in; others pay a guard at the gate (`curfew_bribe`, 50 denars + the town's prosperity / 100). `curfew_castles=0` keeps castles open |
| `market_days` | 1 | One day a week each town's square is crowded until noon. `holy_days=1`: one feast day a season per culture |
| `torches` | 1 | Torches at night: yours on `torch_key` (Home), and one man in `torch_column_every` (10) of your column. With `torch_spotting=1` a lit party is seen from farther at night and a dark one less far |
| `banter` | 2 | Companions walking with you remark on the road, the weather and your deeds: 0 off, 1 rare, 2 normal. In camp (T), "Sit by the fire" talks with them (`campfire=0` hides it) |
| `alive_tavern_fixes` | 1 | A board game's host and the musicians a tavern sets out (the players on a room's music points) can be spoken to, so the bard's "Sing of my deeds" can be reached. `alive_tavern_fixes=0` takes it off |
| `properties` | 1 | Your properties as places: buy a house at its door in any town (a servant and a chest; sleep there), your workshops' foremen in town by day, and in your own fief's hall your court (`court=1`): your spouse on the throne, a steward (treasury), a captain (garrison), a chaplain. `property_children=1` also shows your children (untested) |
| `enlist` | 1 | Serve as a soldier in a lord's army: talk to a lord who leads an army and say you want to serve (hand your own men to a garrison or a companion first; a lord you are at war with, or who wants you, refuses). Your party joins his army, you march with it and fight in its line as a recruit with no command. If you stray from the army you are a deserter (crime rating, the lord's liking, the realm's patrols). `enlist=0` takes it off |
| `enlist_discharge` | 1 | With `enlist`: ask your lord for your discharge (honourable after the term, a release before it in a town, refused in the field). `enlist_discharge=0` takes the line off (the army ending and desertion stay part of `enlist`) |
| `save_in_army` | 1 | Saving while you walk with an army (as a soldier, or after joining a lord's army): the save, the quicksave and the autosaves were refused with "a menu is open". `save_in_army=0` goes back to refusing |
| `helm_first_person` | 1 | At a ship's helm you stay in first person; the camera key (R) switches to War Sails' ship camera and back. Aiming a ship's ballista uses War Sails' own aim view. `helm_first_person=0` goes back to the ship camera at the helm |
| `gate_no_face_scan` | 1 | Riding up to a castle or town no longer gives a short freeze as its gates come in (the game was searching the whole ground mesh for a gate it could not find). `gate_no_face_scan=0` goes back to the old way |
| `shadow_scratch_kb` | 4096 | Room the game gives each worker for a lamp's or torch's shadows. The game's own 512 could overflow and crash the load of a big scene with many objects near one light. `shadow_scratch_kb=0` goes back to the game's own size |
| `wildlife_artem_animals` | 1 | The deer, wild boar and wolves you meet and hunt are Artem's animals, from the companion module **Calradia World Engine: Animals (by Artem)** (tick it in the launcher). `wildlife_artem_animals=0` brings back the old stand-ins (a horse, a hog and a dog); unticking the companion does the same |

Settings not listed here are for development. Please leave them alone.

**War Sails ships in the world** are on. To turn them off, add this line to `battle_settings.txt`:  `naval_world=0`
(an old `naval_world.txt` in the module folder is no longer read; you can delete it).

**Turning the whole mod off:** disable it in the launcher. The mod adds no saved object types, so its saves should
load without it: saves made inside the world should open on the campaign map at your party's position. This has not
been tested much yet, so keep a save from before you tried the mod.

## Performance tips

- Lower `battle_size` (e.g. 1000) and `world_walkers` (e.g. 800) if big fights or busy roads stutter.
- Set `grass_far_distance=160` if your GPU struggles in fields and forests.
- The first load of the world builds shader caches and takes longer; later loads are faster.
- Blurry, or looks like 720p on a 4K screen? That's Bannerlord's own dynamic resolution or DLSS mode, not this mod: turn it off or set DLSS to Quality in Options > Video.

## Known issues (alpha)

- **Sieges:** assaults start and are fought in place, but are not yet decisive. Attackers queue at the ladders and
  the fight can stall. Expect 2-5 s hitches when siege engines load.
- **Ships:** on, and still young (off line: `naval_world=0`):
  - the sea near ships can look white;
  - there is no boarding prompt yet;
  - ships around you sail on your side outside battles.
- **Day and night:**
  - reflections and baked terrain shadows keep the light from load time;
  - seasons only change snow and dryness;
  - without `pacing`, the sun moves very fast (a day passes in minutes).
- **World map:** the key legend overlaps the message log; town ticks and pencil routes are faint. The "you've been
  here" hints appear only after you've spent time in a region.
- **Doors:** some doorways look dark, and stepping into a few interiors jumps the camera a
  little.
- **World:**
  - a few castle ruins float above the ground (castle_B8);
  - distant flora is thinned;
  - most rivers are dry land for now.
- **Keys:** H is used both for resting and, on the map screen, for asking the scout where you are.
- **Not in yet:** fleet battles at sea, village raids in place, tournaments in the world, and some quests that open
  their own scenes. These still fall back to the native screens or are missing.

## Reporting a bug

Send these files from `Modules\CalradiaWorldEngine\`:
- `cwe_version.txt`, which says exactly which build you have;
- `cwe_log.txt`, and `cwe_log.prev.txt` if present;
- for crashes, the newest folder under `C:\ProgramData\Mount and Blade II Bannerlord\crashes\`.

For crashes you can reproduce: create an empty `crash_probe.txt` in the module folder, reproduce the crash, then send
`cwe_crash.txt` as well. Delete `crash_probe.txt` afterwards.

## Credits

Built on Mount & Blade II: Bannerlord and War Sails by TaleWorlds Entertainment. The world is generated from the
game's own scenes and the War Sails campaign map, and you need both to play. Harmony by BUTR and contributors.

Letters carried by a companion are from **Nuntius: Living Letters** by FrannCC, used with permission: the idea, and the
use of the game's own reading scroll for a letter. The rest is built on our own systems, and none of Nuntius's files are
included.

Animals by Artem (ArtemsHunts), used with permission: the deer, boar and wolf come in the companion module
**Calradia World Engine: Animals (by Artem)** (`CalradiaWorldEngineAnimals`). If you also play ArtemsHunts, tick only one
of the two: they carry the same animals. ArtemsHunts itself also needs his ArtemCore ticked (his DLL is built on it); ours needs neither.
