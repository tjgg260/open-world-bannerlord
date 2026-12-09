# G2 World systems: state and what to try (2026-10-24 night, updated 23:20; round 3 added 2026-10-26)

Lane G2 (brief: tools/handoff/BRIEFS_LIVING_WORLD.md). Branch `claude/g2-world-systems-ec6476`. Everything below is switched ON in
`battle_settings.shipping.txt` and in its `BattleSettings.cs` accessor default (tools/check_settings_profile.py passes); a fault in the
big playtest is one line to turn off. **None of it has run in the game**: from 21:25 on the user asked for no more test runs, so each
system was read against the decompiled native code (ilspycmd, `%TEMP%\decomp155_g2`), reviewed by an independent reader, and
compile-checked into a scratch module. The reviews, with native evidence and the patch for each finding, are in the shared notes folder
(`side-session-notes\...\G2_review_*.md`, `G2_inventory.md`).

## Part 1: the 21 systems of the brief (each reviewed, fixed, on)

| Switch(es) | What the player meets | Try |
|---|---|---|
| society_law, society_recognition, society_heraldry, society_parley | crimes seen by witnesses, arrest talk (pay / yield / resist), a petty fine below Moderate crime (no empty menu), contraband search at war towns (only the excess over ten pieces), bounty hunters, disguise at a hostile gate; unmet lords described by colours; a 90 s stand-off before lord-led field battles | punch a townsman beside a guard; walk to an enemy gate in plain clothes; ride into a lord's host and wait |
| weather_live, weather_effects, mud_world | live rain and snow, mud slows party and the player's stride, fog shortens spotting | ride into a wet day |
| fatigue, camp_pitch, camp_life, fatigue_battle, water_sources, alive_foraging | march fatigue and thirst, the horse's wind, T makes camp (tents, fires, men sit and sleep), tired men fight slower, rivers slake thirst, gather wild greens/berries/herbs on foot, cut hay at camp | long ride, T at dusk |
| messengers, news_physical, alive_deeds, crier_news, roadside_facts, dialogue_ask, ask_weather, courier_posts | news held back until a rider, a town or a crier brings it; heralds; letters; your deeds are news that travels; "I have some questions..." with topics (news, lords, ways, bandits, prices, recruits, lore, weather); wayside inns send riders | war news, ask an innkeeper |
| war_marks, raid_flame_marker, physical_loot, ambushes, night_ambush, ambush_warnings, ambush_lords | battlefields and village scars, a flame on the map where a raid is known, bodies to search and captured horses, road ambushes both ways (more in the dark and fog, warnings, calculating lords too) | ride to a battlefield; O to take cover |
| baggage_train, baggage_wagons, baggage_loot | pack animals and wagons follow, cut off = no meals, taken goods come back with the victory | |
| roads_speed, roads_ai | faster on roads, AI parties and caravans keep to roads | |
| alive_events, alive_incidents | the crier reads at noon, staged executions, native incidents as roadside scenes | |
| quest_scenes, wilderness | quests in place (street fights, prison break), inns/posts/tolls/camps/ruins in the country | |
| world_music, ambient_beds | battle/travel music (ambient_beds is a no-op as written: see below) | |
| work_rules, work_waterside | field work follows holy days and weather; ports have dock/beach/shipyard workers | |
| banter_more, scouts_banner, parley_more, night_torches_ai, siege_attrition, market_look, economy_shortage | burnt-village/battlefield/fog/mud remarks (+90 lines, +8 exchanges); scouts report unmet lords by colours; "leave this land"; torches on the watch; fever and desertion in long sieges; stalls thin with the town's supply and stallkeepers call out | |

## Part 2: the living-world features of the inventory (Stage A, each behind its own switch, ON)

| Switch | What the player meets | Try |
|---|---|---|
| alive_deeds | a deed (a quest done, a crime seen, a kindness) is a saved fact that travels with the people who saw it | do a good turn, then ask in the next town |
| ask_weather, ask_hide, ask_report, ask_guide | "I have some questions..." gains: the weather and roads, "hide us" (a village may cover the party from its hunters), a companion's report on the company, a hired local who walks ahead on the road graph to a town | ask a headman for a guide to a town |
| courier_posts | wayside inns and relay posts take a letter to a companion or clan party | ask the keeper at a wayside inn |
| economy_shortage, market_look | a market's goods props thin or heap with the town's supply; stallkeepers call out when something is dear or cheap | walk the market of a town short of grain |
| work_props, work_waterside, work_rules | washing lines, ploughs and hay carts beside the work; dock, beach, shipyard and sawyers; nobody in the fields on a holy day or in heavy rain | ride past a village on a feast day |
| board_notices | notice boards carry the realm's proclamations and a wanted notice with your bounty | read a board while wanted |
| toll_tariff | the toll at wayside forts counts pack animals and trade goods | ride through a toll with a heavy train |
| bearings | a signpost cannot be read after dark without a torch | try one at night, then light a torch |
| music_naval, music_stealth | sea-battle themes in naval fights; StealthA while disguised or lying in ambush | board a ship fight; disguise at an enemy gate |
| baggage_fodder | with the train cut off, the horses get no grain (cut hay only) | ride far ahead of the train in winter |
| town_lights | the towns' torches and braziers are kept by day and lit at dusk within 450 m of you (the nearest 48 give light), out at dawn | stand in a town at dusk |
| caravan_loads, village_donkeys, baggage_ai_trains | loaded mules (camels for the Aserai and Khuzait) walk behind caravans, a village party taking goods to market, and lords' hosts | watch a caravan pass on a road |
| season_path (2) | at a camp rest or a town wait, when the campaign's season has turned, the engine's own SetSeason runs (a pause of a second or two inside the rest) and the near flora is re-planned: leafless trees, winter flora, snow; a line says the season has come | rest at the turn of a season (e.g. T at dusk in the first days of autumn) |
| world_camera, camera_paths | the free camera on Page Up (Page Down: slow motion; the torch keeps Home), W/A/S/D/Space/C/Shift/mouse; . saves a keyframe, / plays the path eased, , clears it; for watching, closes in your own fight | Page Up on the road, fly out, . at two places, / |
| photo_mode | the native photo mode from the escape menu (pauses the engine) | Esc, Photo mode |
| caravan_spill | a beaten caravan's (or a market party's) goods lie where it fell for three days | win a fight against a caravan, come back within a day |
| water_wells | in a town or village, [F] at a well or fountain drinks (the party's thirst is slaked), at a trough with the horse under you gives it its wind back | stand at a well, press F |
| quickinfo_news, news_page | native's banner notices are also kept in your journal; Delete opens the journal as a list (newest 30, when and from whom on hover) | Delete after a day's riding |
| ambient_emitters | out of doors, looping country sounds near you by the ground: surf, rivers, birds by day, crickets by night, wind in the hills | stand at a river or a shore |
| greet_names | a lord who has not met you, of a realm not at war with you, greets a famous player (renown 150+) by name and goes straight to his own introduction | meet a lord once your renown is up |
| courier_intercept | an enemy realm's host being raised sends a rider with the order; waylay and beat the rider and you read the letter (your journal) | beat an enemy courier on the road |
| ask_persuade | after an unanswered question, press for the answer with native's persuasion: a bribe (30 denars), a threat (costs goodwill and a little crime) or a plea | ask a villager about a lord he does not know, then press |
| outlaw_patrols | a realm you are Moderate or Severe outlaw with (not at war) sends its nearest patrol after you; the meeting is a talk: pay the fine, come quietly (taken prisoner) or resist (war with the realm) | ride past a patrol of a realm whose crime you have |
| suspicion (and los_detection) | in a town where you are wanted or an enemy, the guards' glances add up while they can see you; a line at 35 % and 70 %, at 100 % the guard acts; walls hide you | slip past guards in a wanted town in plain clothes |
| camp_ai | a lord's host near you halts at nightfall and camps (tents, a fire, a pot) until dawn | ride past a host at night |
| town_construction | a town with a building in hand shows a site on open ground: a scaffold in the stage the work has reached, timber, sacks and three men at work | walk a town that is building something |
| alive_millers | a miller carries a sack between each country mill near you and the way to its village, by day | find a mill |
| floods | in the spring thaw (first 14 days) and on heavy-rain days a river rises over a game hour (flood planes from river_flood_*.tsv); a ford or low road stretch under 0.35 m or more of water holds you to a wade and says so at the bank, and slows parties on it 50 %; village workers keep off the flooded spots; idle without the world's flood table | ride to a ford in the thaw |
| pass_snow | a mountain pass (a road segment flagged pass) is slowed in snow, -40 %, -60 % in a blizzard, for parties and for your own stride | cross a pass in winter weather |

## Reconciled with main (merge 7831326, 22:38)
Another session (S6) built, on main, some of what this lane had built. One of each is kept: market_look/economy_shortage (this lane's, TownDecor kept from main),
crier_news (this lane's events through PlayerNews), work_rules (this lane's factor; main's market-day carters kept), roadside facts and banter (main's
alive_roadside_facts / alive_roadside_banter; this lane's duplicates and the keys roadside_facts / roadside_banter are gone), notice boards (this lane's wanted and
proclamation sheets plus main's tournament list and posted facts), the ask topics (both sets).

## Changed after the coordinator's answers (23:00)
- ambient_beds is OFF now. society_parley: striking first, or riding at the host past its leader, ends the stand-off at once and says so on screen.
- The three reviews' fixes are applied (Stage A review: camp life poses, sentries' torches, foraging, battle fatigue only in your fights, mud not in fights or streets, ambush lords re-check war, the crier frees only its own fact; check of the earlier fixes: no weather flapping in winter, autosave waits for the loot field, the guard sweep, the petty fine, riders carry only offers that outlive the ride, executions without an executer lapse).
- vc2_raids is ON (village raids in place: menu Threaten the village, looters walk house to house, fires follow the hit points, Defend by striking a looter). It never ran; read against native, 17 of 18 findings fixed (not R7: in the world a village never surrenders, so a no-resist raid is fought anyway). Playtest checklist in G2_review_raids.md.
- The third Stage A review's fixes are applied (G2_review_stageA_3.md): a released outlaw patrol holds and re-plans so the meeting does not come back; every exit of the patrol talk leaves the encounter (no battle between realms at peace); no chase while you are in an army; only an independent player or ruler may resist; the persuasion has a way out without 30 denars and its cool-down is per speaker; camp_ai starts empty each load, ends the halt when an enemy is near and re-plans at release; greet_names reads the lord, not the last talk, and marks him met; construction shows only a queued project; quick notices with a voice (crier, banter) are not kept as news; the miller returns to where he started; the news list does not stack a second inquiry.
- Worker-thread safety (the naval lane's tripwire, 2,000-man battle): the road routing (MobileParty.ComputePath postfix) and the party AI guard (distance helper, SetMoveEngageParty) run on the campaign's parallel party tick. Now on a worker they allocate nothing, take no lock and write only Interlocked counters and lock-free slots: RoadRouting reads the published road graph (RoadNetwork.Published; MainTick loads it) and immutable node-pair legs (a ConcurrentDictionary only the main thread writes), asks for a missing pair through a ring and keeps the native path; RoadRouting.MainTick (LivingWorld, before the campaign tick) builds the asked pairs in a 1.5 ms budget. PartyAiGuard notes a fault as references in a ring and the main thread's sweep logs it. The road speed, weather mud/pass/fog and flood postfixes read the same published network and build no strings.

## Round 3 (offline, 2026-10-26): war-mark leftovers and the free camera's streaming and orders
Seven switches, each ON in `battle_settings.shipping.txt` and as its accessor default (`free_camera_far_range` 6000 is the one float). Compile-checked into a scratch module; nothing was run. What to try, one line each:
- `war_mounds`: after a fight with at least 4 dead, ride past its site (wreckage) at day 2 (stone piles with a log at the head), and again after day 6 (moss-green mounds with grass tufts, no logs); then keep clear until the native site is gone (6-30 days) and come back: the mounds are still there until day 90 (`BattleMoundsBehavior` ledger, saved).
- `war_burned_swaps`: raid or loot a Battanian village (pict houses) and walk in at its Ruins stage (hit points under 0.2): the houses are burned shells; half of them still are while it is rebuilt; a sacked Battanian town shows a share of its houses burned. Other cultures have no burned meshes native-side.
- `war_wall_scaffolds`: after a siege that broke a town's or castle's wall sections (peace again, walls under full health in the campaign), approach it: castle scaffolds with timber and sacks stand against the wall stretches that were hit, rising a stage as native's daily repair heals them.
- `war_repair_crews`: the same town by day, or a sacked town / a village being rebuilt: workers hammering (repair pose) at the scaffolds and at the town's repair spots; they leave at dusk.
- `free_camera_streaming`: fly the free camera (Page Up) a few km from the player over open country: terrain, flora, roads, settlements and the parties' real men load round the camera (up to `free_camera_far_range`, less beside a settlement you stand in). Page Up again returns to the player.
- `free_camera_orders`: with your party out, Page Up, then Enter (the cursor appears; the middle button looks): left click one of your men (Ctrl adds, Q picks all), right click the ground: that formation walks there under a flag; right click an enemy: it charges him; Z follow, X hold, V charge, N retreat; Enter leaves the command view.
- `free_camera_in_fights`: start a fight you lead, Page Up: the camera opens (the player's man fights on as AI), Enter, order the formations from above; Page Up closes it and you take control again.
Design calls: the camera may now open in your own fight (decision 12.3 was "watching only"); the native order bar is left alone and not aimed from the camera (its flag looks from the player's eye, and its ray is cut to 30 m).

## Keys (audited against native's mission, panel and map hotkeys and everything we bind)
Free of native: Page Up / Page Down (free camera, slow motion), . / , (camera keyframes: save / play / clear), ' (wait out a raid you are plundering), Delete (news).
Ours that share a native key (left as they were): O (ambush; native Cheer), U (notices; native equipment switch / fleet window), G (army; native drop weapon). F5-F9 and Backspace are native's order keys and are not used by us. Home is the torch.

## What is left of the G2 inventory (23:50)
Built by other lanes and merged on main: stages B, C and D (roadside kinds, tavern, jobs, places, contests, fishing, town events, holy-day life, hunting, dogs). Built here: everything listed above.
Not built, with the reason:
- the letter-writing UI (the towns lane's) and siege terms and camp works (the sieges lane's).
- los_detection as a patch of native detection: the disguise mission's logic is not loaded in the world; the suspicion meter uses the same ray cast our guards already use (Sees).
- the windmill's turning: it is the native WindMill script's, if it survives the bake.
Weather re-apply (W-3b) is dropped: native applies no weather stats to agents, so there is nothing to re-apply.

## Design calls to confirm (revert with one line each)
- Contraband gate search: only what is over ten pieces, at most +10 crime (it was all war gear, +25, at nearly every town).
- `fatigue` also turns on the blown-horse cap (about 75 s above 8 m/s, then 5.5 m/s until rested).
- `ambient_beds` is on but does nothing while a visit menu is up (always, in a settlement); fixing it doubles the towns' baked ambient emitters.
- `society_parley` adds a stand-off to every lord-led field battle you lead (strike first to skip).
- Armed civilians fight back (Battanian townsmen carry knives): a punch at one now brings only the guards who see it.

## Not built (and why)
caravan_loads / village donkeys / AI trains (PartyPresence is G5's); holy_day_life, town_decor, market-day stalls (G4's town life); town_lights (the native LightCycle removes the flames by day: needs in-game iteration); pass_snow, floods, crop calendar (world data); roadside deserters / lost child / duel / funeral and the tavern, jobs, places and contest extras (G1's files); wells and troughs as water sources; siege camp works and the starving town's terms; letter-writing UI.
