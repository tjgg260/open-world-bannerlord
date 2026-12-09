OPEN WORLD BANNERLORD -- 0.2 ALPHA (SARGOT VALLEY)
==================================================

The War Sails campaign map as ONE seamless world for Mount & Blade II: Bannerlord. You ride, walk and sail
between the game's own towns, castles and villages with no loading screens, while the campaign (parties, wars, trade,
sieges) keeps running around you. 0.2 brings a new world: the Sargot valley, at real walking scale.

This is an early alpha. Expect rough edges, long loads and crashes. Keep your normal saves apart: play it on a new
campaign.

0.1.x SAVES WON'T LOAD IN 0.2 (start a new campaign). 0.2 replaces the 0.1.x module and its world; delete the old
folder first (see INSTALL).


NEW IN 0.2
----------
The full list is in CHANGELOG_0_2.md. In short:

Living people and towns
* Townsfolk, travellers and guards go about the day: contests at feasts and markets, field work, inn and tavern
  life, evenings, castle watches, companions who ask things of you, notice boards with valley jobs, and quests found
  in the world.
* Fist fights do damage and break up; people greet you and react as you pass.

Roads and countryside
* The new Sargot valley world: roads you can read, river water with a new river look, valley mist, birds, hearth
  smoke, farm animals, and thicker flora near you (more far-off flora too).
* Lasting marks on the land (burned ground, fields, kilns, mines), trees you can fell, and wild animals in the woods.

Sieges, camps and marches
* Sieges raise an alarm, the walls are manned, and you can open a siege by dialogue; siege works and engines are
  seen in the world.
* Camps have fires, evenings and incidents; marching hosts keep real paces, rests and crossings.

Talk and voices
* People talk among themselves out loud as you walk by, with subtitles, in synthetic voices (their lips stay still).
* Beacon fires pass warnings along.

Quality of life
* No stamina for sword swings.
* Smoother screens, loading and autosaves, and a keep-in-the-valley guard so a new game never starts beyond the land.

Optional mods (none are bundled; this mod makes no LLM calls itself): see WHAT YOU NEED.


NEW IN 0.1.2 (kept for reference)
---------------------------------

Everything built between 0.1.1 and 0.2 (0.1.x saves do not load in 0.2; see above).
To update: delete the folder Modules\CalradiaWorldEngineAlpha, then extract this archive.

Crash fixes
* On v1.5.7 the game crashed when you left your ship at a port (Ctrl+B, docking) or went ashore to haul it overland
  (Ctrl+G). Fixed. Hauling a ship overland: the men at the ropes now appear and walk to the hull.
* Loading a save and then walking into a town could crash the game with no message. Fixed.
* Long campaigns with many riders on the road could crash when a rider out of sight was removed without his horse.
  Fixed: an unseen rider and his horse now leave together.
* Fixed a rare crash in big battles when a party joined late, a crash when a soldier was struck down just after his
  battle ended on the campaign map, and a crash when a fallen hero was made captain after a big battle.
* A battle already being fought in the world no longer also opens the game's separate battle scene.
* Hauling a ship whose hull could not be shown no longer floods the shore with men and freezes the game.

Starting, saving, leaving
* The first start takes about 3 minutes instead of 15-20: the compiled terrain shaders for v1.5.6 and v1.5.7 come
  with the mod.
* The M key's world map opens (0.1 and 0.1.1 shipped without its map sheets).
* On v1.5.7, loading a save from inside the game no longer holds the loading screen about 20 seconds too long.
* In a long campaign the saved caravan toll records are now trimmed; before, a save could grow until it no longer
  loaded.
* Quick save in the open world is now the ] key (F5 is also one of the game's order keys).
* War Sails is now a declared requirement: the game's launcher will not start the mod without it.
* The mod no longer ships a battle_settings.txt; its settings are built in (see GOOD TO KNOW).
* The download holds no launcher scripts any more (no .cmd or .ps1 files): start the game from its own launcher
  (see START). The only program code in the package is the mod's DLL.

The world
* A HUD compass: a parchment strip at the top of the screen with the winds, the sun or the moon. It wavers a little
  in cloud, fog, forest and at night; a road or a signpost steadies it. Reading a signpost marks where you stand on
  the traveller's map.
* Line of sight: what the world map marks, the danger warning, and what scouts, lookouts and witnesses know now
  follow real sight and hearing over hills and woods. Scouts ride to the best crest nearby.
* Armies, lords and caravans keep to the roads and follow them over passes and through villages, instead of cutting
  straight across the country.
* A host you can see in the world walks at a real pace, halting and closing up as a column does.
* With the start option Swift Travel, parties and ships in the world still move at a real pace (before, 25 %
  faster than walking); the option now shows as more ground covered in a campaign day.
* AI parties act only on the enemies they can see or hear, not on ones hidden behind hills and woods.
* Sprint: hold Left Shift to run faster for a while (it costs wind); soldiers sprint when fleeing, charging or
  closing on archers.
* Soldiers wear their kingdom's colours, with their lord's banner on their shields (before, many were plain white).
* Finer ground right around you: the land near the player uses the detailed heights.
* Smoother play: entering a town or village no longer stalls for a tenth of a second or more; strollers appear
  near you a few at a time; the world's files are read ahead in the background.
* Ruins, shrines, standing stones and lookouts can be found in a new campaign (before, none ever appeared).
* Hunting parties no longer stand frozen picking and dropping the same herd.
* Sargot's tavern room, lord's hall, dungeon and arena sit at street level (they were 2-3 m too high).
* Tavern hosts and musicians can be spoken to, and the bard's song works; asking for a song after a quest no longer
  switches the tavern's people off.
* Roadside inns: you hear of an inn or post ahead on the road; its yard has tables, horses and patrons, and the
  keeper sells a hot meal that cheers your men.
* After a fight, each fallen man's gear lies on him (the sword on the swordsman, the mail on the man in mail).
* Leaving an arena practice part-way through is a forfeit and ends the fight (before, it kept running).
* Marriage, peace and ransom offers brought by courier now survive a save and load.
* Seasons no longer change while you rest. In 0.1 and 0.1.1 that change made trees and grass vanish until you loaded
  a save; now the world keeps the season it loaded with (see KNOWN ISSUES).
* A ship launched over a drowned coastal flat floats (before, it could sit far below the ground for good).
* Door guards speak their lines aloud in every text language, not only English.
* Our own sky gives way to the game's sky when its shader cannot be put in place (for example with ReShade, DXVK or
  Special K, or after a game update), instead of drawing a wrong sky.

Battles
* A fight won because the last enemies ran now ends as a win (before, the battle menu stayed open).
* Enemy armies no longer treat townsfolk, travellers and other civilians as targets.
* Big battles: a rout no longer stalls one frame for about a tenth of a second, and the battle's end screen comes
  a moment after the fight instead of in the same frame.


WHAT YOU NEED
-------------
* Mount & Blade II: Bannerlord, version v1.5.6 (tested). v1.5.7 ran in earlier tests but was not part of the 0.2 test runs. The mod patches the game engine in memory and checks the
  exact game build first: on any other build the patches stay off and the world is NOT expected to work. The game's
  launcher shows your version at the bottom of its window.
* The War Sails DLC (the world is its map).
* Harmony for Bannerlord ("Bannerlord.Harmony", from Nexus Mods or the Steam Workshop). It is not included.
* 32 GB of memory. The world holds about 22-24 GB while you play. Windows also grows its page file by about
  10 GB while the game runs: keep 15 GB or more free on the system drive.
* About 7 GB of disk space for the mod itself.
* Other mods: it was tested with the vanilla modules, War Sails and Harmony. Known to work as optional extras:
  AI Influence (optional, not bundled; this mod makes no LLM calls). Custom Spawns works alongside: a crash seen with
  Custom Spawns and Calradia at War loaded together is fixed in 0.2 (off line: compat_customspawns=0).
  Serve as Soldier works alongside and replaces this mod's own enlisting when it is loaded: you walk in your lord's column, and SaS's
  service menu opens when the army halts or camps (off line: compat_serveassoldier=0).
  With Serve as Soldier, the sergeant also calls the dawn, reads your record, names where your post is, and speaks at a promotion and at the end of
  service; the paymaster pays its wage weekly; the quartermaster opens its equipment talk (off line: compat_sas_world=0).
  Other mods are untested; if the game misbehaves, untick them first.


INSTALL
-------
1. If you have an older version, delete the folder <Bannerlord>\Modules\CalradiaWorldEngineAlpha first.
2. Extract the archive into your Bannerlord folder (the one that holds "bin" and "Modules"), so that this file ends up
   at  <Bannerlord>\Modules\CalradiaWorldEngineAlpha\README.txt
3. Install Harmony if you do not have it.
That is all. No game file is replaced.


START
-----
1. Start Bannerlord's own launcher (from Steam) and open Singleplayer > Mods.
2. Tick Harmony, the game's own modules, War Sails (NavalDLC) and "Open World Bannerlord". Untick every other mod.
   Harmony must load first; if the launcher shows the mods in another order, drag Harmony to the top.
3. Press Play.
4. In the game's main menu:
   * a new Sandbox campaign: after character creation the open world opens by itself;
   * Continue or Load: a save made in the open world opens the world again (about 15 s behind the loading screen);
   * a save made on the campaign map loads on the map: press Ctrl+O there to open the world.


THE FIRST START
---------------
* If the game shows "Mod change detected", press OK.
* The first time the world loads takes about 3 minutes: the mod copies its compiled terrain shaders into the game's
  shader cache (about 70 MB, in a second). Later starts take about the same.
* If the first load takes far longer and the game looks frozen, it is compiling those shaders itself (15-20 minutes,
  once). That happens when the included set does not fit your game; the line "terrain shaders:" in cwe_log.txt says
  why. Let it finish.
* After a crash the game may offer Safe Mode at the next start: answer No.
* Quitting to the desktop takes a few seconds; leaving the world for the main menu about 5 seconds.


GOOD TO KNOW
------------
* Saving works from the escape menu. A save made in the world opens the world again when loaded (about 15 s behind
  the loading screen). Saves made with the mod need the mod.
* SWITCHES. The mod's settings are built in. To change one, open battle_settings.txt in this folder (the game makes
  an empty one at the first start; make it yourself with Notepad if it is not there), add a line such as
  voice_lines=0  and restart the game. Remove the line to get the built-in value back. A battle_settings.txt kept
  from 0.1 does no harm, but its lines stay in force over later updates: best delete it.
* VOICES ARE SYNTHETIC, ALL OF THEM, including the ambient talk you overhear. Some people in Sargot (townsfolk answering your questions, door guards, tavern patrons,
  merchants, the prison guard) speak the mod's own lines aloud. These voices were generated by a text-to-speech model
  (VoxCPM2), each designed from a written description; no actor was recorded and no real person's voice was copied.
  Their mouths move with lip-sync data made by Rhubarb Lip Sync. To silence them, add the line  voice_lines=0  to
  battle_settings.txt in this folder.
* A few developer keys are still live: F9 on the campaign map (writes a terrain export), F10 / F11 and Ctrl+E in the
  world (test views). Avoid them.


EXPERIMENTAL IN THIS BUILD (and how to turn each off)
----------------------------------------------------
These parts are new or were switched on with little testing. If something misbehaves, add the line shown to
battle_settings.txt in this folder and restart the game.

New in 0.2:
* Townsfolk talk to each other out loud as you walk by, in the synthetic voices:  ambient_talk=0
  Their mouths stay still while they talk in passing (the lip sync for these lines could crash the game; it is off
  until a fix is proven). Conversations with you keep moving lips.
* Other mods' town, castle and village menu options are offered in talk by the right person ("I have other business
  with you." to a merchant, notable, innkeeper, lord or door guard):  mod_menus_as_talk=0
* The options a mod keeps in its own menus (Serve as Soldier's party menu, Faiths of Calradia's temple, Simple Bank, Tournaments
  XPanded...) are offered in talk too, by a fitting person (commander, quartermaster, priest, banker, companion, family); a
  mod's plain wait becomes "pass time":  mod_own_menus_as_talk=0
* Other mods' popups said by a companion or a local near you, their buttons your lines (timed popups stay popups):
  mod_popups_as_talk=0
* The mod check: at the first hour of a campaign, every loaded mod is matched to our master list and written to
  compat_report.txt in our module folder; one line on screen when a mod needs attention:  compat_hub=0
* Passing days: a room at a town's inn (ask the innkeeper: a night, three nights or a week), "Rest three nights" and
  "Rest a week" in camp; you wake at dawn, so other mods' "come back in N days" can be met:  pass_time=0
  The short fade as you fall asleep and wake:  pass_time_fade=0
  Another mod's faster fast-forward is held to twice the game's own while you rest:  mod_time_speedup_cap=0
* No stamina for sword swings:  combat_stamina=1  gives the game's stamina back.
* The new river look (water shader):  water_river_shader=0
* Memory kept flat on long rides: a short clean-up (about a third of a second) while you pause, talk, open a panel
  or rest:  quiet_gc=0

Everything below is ON in 0.2. To turn a feature off, add its line to battle_settings.txt in this folder and restart
the game. Group by what you see; the words after each line say what it turns off.

People and towns:
  alive_contests_far_notice=0        townsfolk notice contests from afar
  alive_contests_feast=0             feast contests
  alive_contests_field_hours=0       contests only at field-work hours
  alive_contests_joust_teams=0       joust teams
  alive_contests_market=0            market contests
  alive_contests_pot_stationary=0    pot-throw stands still
  alive_contests_pots=0              pot-throwing contests
  alive_contests_race_flags=0        flags at village races
  alive_jobs_courier_ring=0          couriers ride a ring between towns
  alive_jobs_gate_share=0            gate guards share the work
  alive_jobs_gate_traffic_unseen=0   gate traffic hidden out of sight
  alive_tavern_inn_extras=0          extra inn and tavern life
  alive_tavern_yard=0                tavern yard people
  board_places=0                     notice boards in places
  board_valley_jobs=0                valley jobs on notice boards
  companion_requests=0               companions ask things of you
  evening_life=0                     evening life in towns
  incidents_in_world=0               incidents played out in the world
  inn_rooms=0                        inn rooms
  notice_board_timber=0              timber notice boards
  pass_reactions=0                   people react as you pass
  player_greet=0                     people greet you
  tavern_place_rumours=0             tavern rumours about places
  world_quests=0                     quests found in the world
  world_quests_near=0                quests offered nearby
  world_quests_pacing=0              quest pacing
  world_quests_report=0              quest reports back
  world_quests_salt=0                quest variety
  alive_contests_path_hits=0         contest hits along the path
  alive_contests_pot_centre=0        pot contest centre mark
  alive_fishing_strike_key=0         fishing strike key
  alive_inn_travellers=0             travellers at inns
  alive_quest_lines_fetch_again=0    fetch quests offered again
  alive_real_gate=0                  real town gates open and close
  alive_roadside_escort_walk=0       escorts walk beside the road
  anim_kneel_from=0                  kneeling animations
  castle_garrison_outside=0          castle garrison seen outside
  castle_night=0                     castle night life
  castle_watch=0                     castle watch on walls
  closing_drunks_unseen=0            closing-time drunks hidden
  field_work_villagers=0             villagers work the fields
  field_work_vine_rows=0             villagers tend vine rows
  fist_fights_damage=0               fist fights do damage
  fist_fights_gone_break_up=0        fist fights break up
  hall_household_outside=0           hall household seen outside
  house_servant_at_once=0            house servants appear at once
  market_carts_steady=0              market carts keep steady
  meetings_director=0                staged meetings
  rumour_pins_once=0                 rumour pins appear once
  yard_planned_table=0               planned yard tables

Roads and countryside:
  alive_places_lookout_land=0        lookouts sketch the land
  flora_cells_near_in_m=250          denser flora ring near you
  flora_radius=150                   farther flora around you
  sky_birds=0                        birds in the sky
  tree_felling=0                     felling trees
  wildlife_packs_come=0              wild packs come near
  worksite_slope=0                   worksites avoid steep slopes
  alive_hunters_stalk=0              hunters stalk their game
  anim_fell_physics=0                felled-tree fall physics
  anim_player_axe=0                  your axe swing for felling
  baked_gi_pilot=0                   baked light pilot
  farm_livestock=0                   farm animals
  farm_livestock_sounds=0            farm animal sounds
  felling_saplings=0                 saplings after felling
  flora_bodies_trees=0               tree bodies in near flora
  flora_edge_guard=0                 flora edge guard
  flora_palettes=0                   flora colour palettes
  hearth_smoke=0                     hearth smoke from chimneys
  land_marks=0                       lasting marks on the land
  land_marks_burned=0                burned-ground marks
  land_marks_fields=0                field marks
  land_marks_kilns=0                 kiln marks
  land_marks_mines=0                 mine marks
  light_tile_fill=0                  light tile fill
  livestock_cow_idles=0              cow idle animations
  pasture_flocks_seasons=0           seasonal pasture flocks
  place_sounds=0                     sounds of places
  place_sounds_flocks=0              flock sounds
  rock_pilot=0                       rock detail pilot
  signpost_carpentry=0               carpentered signposts
  sky_own_noise_file=0               own sky noise file
  sky_own_shader_cache=0             own sky shader cache
  valley_mist=0                      valley mist
  vine_leaf_matte=0                  matte vine leaves
  water_falls=0                      waterfalls
  water_ribbons_flow=0               flowing river ribbons
  water_world_uv=0                   world-scale water texture
  wildlife_valley_woods=0            wildlife in valley woods
  wildlife_wolves_dusk=0             wolves at dusk
  wind_fixed_direction=0             fixed wind direction
  worksite_ground=0                  worksite ground marks
  yard_place_heights=0               yard heights follow the land

Sieges, camps and marches:
  ambush_lure_ahead=0                bandit lures ahead on the road
  ambush_parties=0                   ambush parties
  camp_incidents=0                   camp incidents
  camp_life_fire=0                   camp fires and camp life
  fight_stall_men_clock=0            stalled-fight clock for men
  march_paces=0                      marching paces
  naval_berth_table=0                ship berth table at ports
  siege_alarm=0                      siege alarm bells
  siege_alarm_hands=0                hands run to arms in a siege alarm
  siege_alarm_walls=0                walls manned in a siege alarm
  siege_by_dialogue=0                start a siege by dialogue
  aftermath_clear_ground=0           battlefield cleared afterwards
  aftermath_livestock=0              livestock after battle
  aftermath_loot_sacks=0             loot sacks after battle
  camp_march_day=0                   camp breaks on a march day
  camp_medic_tent=0                  medic tent in camps
  camp_waits_for_column=0            camp waits for its column
  march_crossings=0                  marches use crossings
  march_crossings_sim=0              crossings in the campaign sim
  march_day=0                        march day rhythm
  march_forced=0                     forced marches
  march_gait=0                       march gait
  march_going=0                      going (ground) slows marches
  march_midday=0                     midday halts on marches
  march_rest_days=0                  rest days on marches
  naval_pop_unseen=0                 ships appear only out of sight
  naval_ship_pool=0                  pooled raider ships
  party_inside_built_land=0          parties kept inside built land
  party_pop_occluded=0               parties appear out of view
  party_prison_wagon=0               prisoner wagon in parties
  party_tracks_fade=0                party tracks fade
  rout_mounts_on_main=0              routed mounts handled on main thread
  siege_camp_ground_guard=0          siege camp ground guard
  siege_works_barricades=0           siege barricades
  siege_works_engines=0              siege engines
  siege_works_finished_engines=0     finished siege engines
  siege_works_sound=0                siege works sounds
  triumph_form_behind=0              victors form up behind
  loot_screens_take_all=0            prisoners and loot taken without a screen after a fight (0.2.1)
  siege_proximity_managed=0          siege ladders and stone piles find men without the engine's map (0.2.1)
  siege_fades_safe=0                 riders leaving a siege's field take their horse with them (0.2.1)

Talk and voices:
  ambient_talk_3d=0                  talk sounds from the speaker's place
  ambient_talk_passing=0             talk as you walk past
  ambient_talk_subtitles=0           subtitles for overheard talk
  compat_aii_talk_all=0              AI Influence: everyone can be asked
  lip_sync_guard=0                   guard on talk lip-sync (keeps lips still)
  ambient_base_layer=0               ambient base sound layer
  voice_removed_guard=0              guard for removed voiced people

Quality of life:
  alive_quest_lines_clear_at_start=0 clears stale quest lines at start
  autosave_calm_late_s=0             late calm autosave
  screen_jit_warm=0                  warm-up of screens
  screen_return_no_preload=0         no preload on screen return
  action_sounds=0                    action sounds
  arena_hide_standins=0              hide arena stand-ins
  compass_item=0                     compass as an item
  far_shells_drop_own_frame=0        far shells dropped in own frame
  load_hold=0                        hold loading until land is ready
  map_sheet_window_origin=0          map sheet origin for the valley
  minimap=0                          the minimap in the bottom left
  mod_map_ui=0                       other mods' tracked marks on it, and asking the way to them
  music_end_by_result=0              battle music ends by result
  save_screen_pause=0                pause on the save screen
  window_guard=0                     keeps you inside the valley

New in 0.1.2:
* Line of sight (what the map marks and what scouts and witnesses know follows real sight):  line_of_sight=0
  Scouts riding to the best crest nearby:  line_of_sight_crest=0
* The HUD compass:  compass_hud=0  takes it away;  compass_unsure=0  keeps it but always exact. If the strip looks wrong
  (colours, position) please report it.
* Reading a signpost marks where you stand on the traveller's map:  map_signpost_fix=0
* AI parties keep to the roads:  march_route_going=0  gives the old choice back, by bare distance.
  Roads over passes and through villages followed round their awkward stretches:  roads_ai_detour=0
  Villagers, caravans and lords take the road for short trips too, and join it at its nearest point:  roads_move=0
  At most 200 men shown walking near you (the nearest host whole, those behind it by a few of their men):  party_near_walkers=0
* A shown host's real walking pace:  march_gait_world=0
* Real pace with Swift Travel:  pacing_swift_travel=0
* AI parties act only on what they see or hear:  line_of_sight_ai=0
* Sprinting, yours and the soldiers':  move_sprint=0  move_sprint_ai=0
* Two big-battle frame fixes:  formation_recache_once=0  battle_end_menu_next_frame=0
* Soldiers in their kingdom's colours with their lord's banner:  troop_livery=0
* Finer ground near you:  terrain_ring=0  (if the game crashes in the graphics driver while you ride, try this first)
* World files read ahead in the background:  stream_read_ahead=0
* Smoother town and village entry, one line each:  people_spread_steps=0  townsfolk_near=0  alleys_preload=0
  frontier_forts_at_load=0  construction_site_once=0  arrival_mem_one_call=0  flora_record_estimate_by_layer=0
* Quick save on ]:  rebind it in Options > Keys > Open world, or bring F5 back:  quicksave_key=native
* The included terrain shaders (the 3-minute first start):  terrain_shader_pack=0  makes the game compile its own.
* Civilians as their own side, so that armies leave them alone:  world_civilians_team=0
* The fix for characters lying sideways in character creation and the inventory:  defer_anim_patches=0
* A fight ends when the last enemies have run:  battle_rout_ends_encounter=0
* Ruins, shrines and lookouts in new campaigns:  alive_places_load_fix=0
* Hunting parties' new range rule:  alive_hunters_range=0
* Tavern hosts and musicians you can talk to, and the bard's song:  alive_tavern_fixes=0
* Roadside inns: you are told of an inn, a relay post or a trading post ahead; an inn's yard has tables, a hitching
  rail, torches at night and patrons, and the keeper sells a hot meal:  alive_inn_told=0  alive_inn_yard=0  alive_inn_meal=0
* Loot lies on the men who wore it (the sword on the swordsman) instead of being dealt out round-robin:  loot_bodies=0
* Leaving an arena practice is a forfeit:  arena_leave_forfeit=0
* Courier offers kept through a save:  couriers_offers_saved=0
* Ships floated up over drowned coastal flats:  water_field_ships_dry_sea=0
* Door guards voiced in other text languages:  voice_lines_other_languages=0
* The men who haul a ship start on the shore and walk to the hull:  portage_haulers_ashore=0
  Haulers spawned once when a hull cannot be shown (a freeze fix):  portage_spawn_once=0
* Crash fixes. Only turn one off if we ask you to:
  the docking crash on v1.5.7:  naval_player_ship_guard=0  (off brings the crash back)
  the crash after loading a save:  world_statics_clear=0  people_extras_mission_guard=0
  riders and horses leaving together:  fade_unseen_together=0  fade_mount_after_rider=0
  a soldier struck down after his battle ended:  battle_stale_origin_guard=0
  a battle in the world not opened twice:  battle_opener_running_fight=0

From 0.1:
* Our own sky (stars, the moon, our clouds):  sky_own=0  gives you the game's own sky back. It works by replacing one
  of the game's shaders while it loads; it was only ever tested on an NVIDIA graphics card. If the game crashes while
  the world loads on another card, turn it off first. If the sky looks wrong after a game update, turn it off too.
  If the game loses the graphics device while loading after a game update, rename the folder
  C:\ProgramData\Mount and Blade II Bannerlord\Shaders\CoreShaders (the game rebuilds it).
* War Sails ships in the open world (set sail from a port):  naval_world=0  (0.1 and 0.1.1 needed a naval_world.txt
  file for this; the file is no longer read and can be deleted)
* Hauling ships overland at all (Ctrl+G):  portage=0
* Synthetic voices for some people in Sargot:  voice_lines=0
* The new water level for dry low ground (no wading where no water is drawn):  water_field_query=0
* Faster battle line moves in big fights:  widen_search_fast=0
* A memory clean-up just before a big battle ends:  battle_end_gc_before=0
* Faster re-forming of a battle line (a rare case; never tested in a game; soldiers standing in odd places in a
  line, or a battle error, would point to it):  frame_change_fast=0
* A crash guard: attackers in a second siege assault with no ladder or engine left on their side head for the gate
  instead of crashing the game (only turn it off if asked to):  siege_assault_walls_guard=0


KNOWN ISSUES (short list; the release notes have the full one)
--------------------------------------------------------------
* A siege assault may crash the game (seen once in testing). Save before you storm a town.
* The party screen right after winning a very large battle may crash the game (seen once in testing). Save before a big battle.
* Frame rate was not measured for 0.2 (this release puts features first); the figures below are 0.1.2's.
* Water runs too fast below a few waterfalls, and the foot of some falls shows white foam patches (to be fixed in an update).
* Frame rate, measured on the development laptop (RTX 4070 Laptop GPU, 32 GB): about 40-45 fps riding the roads round
  Sargot with dips to about 27; battles of 1,000 fighters about 38 fps with dips to 25; 2,000 fighters about 31 fps
  with dips to 21; a harbour full of ships about 28 fps. A rare single frame of a third of a second can still happen
  when the PC's memory is nearly full.
* Water: in a few low fields the sea stands on the ground (Mareiven, Echarfurd) or land shows under the water near
  the coast; people and horses there move as if wading. Some inland places that lie below sea level are drawn under
  water. Rivers have no waterfalls (flat stepped pools). A new water system comes in the updates.
* The 0.2 world is a new build (the Sargot valley), played much less than 0.1's. Sieges, ports and interiors were
  checked by our tools but little played.
* In testing, 0.2 rode 12 km of the valley with every feature on without a crash, and a 28-view tour of the world was taken.
* Switched off in 0.2 because they failed their tests twice: town idles (town_idles, town_idles_pb), woodchop
  (alive_woodchop), carried loads (carry_loads), AI fist fights (fist_fights_ai_fight). Persistent Bannerlord
  pieces (pb_* keys, siege_works_pb_*) are out of 0.2.
* Living letters (companions carrying letters) are not part of 0.2: its test did not run in time.
* Lips do not move on ambient talk you overhear.
* After hunting and then quitting the game to the desktop it can crash (D092, known issue).
* Seasons do not change while you rest: the world keeps the season of its last load until you load again.
  Changing season in play comes back in a later update, once the trees and grass stay.
* Sargot's tavern: part of the room's plank wall shows through the lower roof at one end of the building.
* Rocks: a few rock and cliff pieces can still be seen through from behind.
* Light in the countryside is flatter than in the game's own scenes at noon, and shade is too dark in the evening.
* Sieges are fought in the real town, but the attackers do not get up the walls: an assault that makes no progress
  for 7 minutes is called off. A siege with 100 attackers or fewer makes one push and raises no ladders (as in the
  game itself). When an AI siege starts close to you the game can freeze for a moment.
* A second assault on the same town in one siege can crash the game when the attackers have no ladder or siege
  engine left. A fix is being tested for the next update.
* A big field battle can still crash the game now and then, around the moment one side breaks and parties join
  late (once in three 700-1,000-man test battles for this release). Save before a big fight.
* Big battles start and end without the long pauses of earlier builds; at the very end of a battle of 1,000 or more
  one frame can still take about a tenth of a second.
* A field battle you lead starts with a deployment pause of up to about 46 seconds; order Charge to end it.
* The quest line "Bring 6 fish" (tribute) can stall after its fight: a second battle may start right after you win.
* Soldiers who lose their weapon do not pick one up again (switched off: it crashed big battles).
* The inventory screen's character preview can show your hero lying sideways in mid-air. A fix is being worked on.
* Village ferries ("Take the ferry to ...") are switched off: in testing a crossing never ended. Sail your own
  ship instead. They come back in an update once fixed.
* Ships: setting sail from a port, docking and hauling overland each passed their test on v1.5.7, a few times
  only. When you haul from the sea, fewer men than the full crew may take the ropes. Other parties at sea show as
  ships; sea battles and boarding fights were not tested.
* Hunting parties still catch very little.
* On a 32 GB PC the game can hitch for 0.2-0.4 s now and then when memory runs nearly full (0.1's launcher
  scripts set a .NET option against this; the package no longer has scripts).
* Some planned activities are switched off or unfinished in this build. If something does nothing, it is probably
  one of them.


REPORTING A PROBLEM
-------------------
Please send, with a sentence on what you were doing and where:
* cwe_log.txt and, if it exists, cwe_crash.txt from this folder (they are replaced at every start: copy them first);
* the newest rgl_log_*.txt from  C:\ProgramData\Mount and Blade II Bannerlord\logs
* your game version and how much memory the PC has.


UNINSTALL
---------
Delete the folder <Bannerlord>\Modules\CalradiaWorldEngineAlpha. The mod writes its logs and screenshots only into that
folder. The game's own compiled shaders for the world stay in
C:\ProgramData\Mount and Blade II Bannerlord\Shaders\TerrainShaders\CalradiaWorldEngineAlpha and can be deleted too.
