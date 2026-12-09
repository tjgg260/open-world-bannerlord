# Briefs: gameplay systems and the living world (from 2026-10-24 evening)

User, 2026-10-24 19:35: "resume the plan but focus on building out the gameplay systems and living world". Looks
polish (light, pulsing, plates) waits. Read VISION.md (the game), STATE.md (what is live), then your brief.

Rules for all: never a plain `dotnet build` (compile-check with `-p:ModuleName=<copy> -p:ModuleDir=<scratch>
-p:OutputPath=<scratch>\`); tests through tools/run_autotest.ps1 with your own module copy (SceneObj a junction to
CalradiaWorldEngine\SceneObj, world_data.txt = CalradiaWorldEngine), under 15 min, one ticket at a time; close your
own crashed games; never kill another session's runner; commit explicit paths, LF; push your branch; the coordinator
merges, deploys and switches features on in battle_settings.shipping.txt (code default and profile together;
tools/check_settings_profile.py must pass). A feature is "on" when its test passes and the user meets it in play.
Report DONE:/BLOCKED: with commits and one line per feature: "what the user should try".

## G1 Things to do (Sonnet; S6 session, branch claude/s6-things-to-do-ad9c1b)
Finish the bundles: C tavern (native crash at the step's start: read cwe_crash.txt; fix or report), D wildlife native
tier, E hideouts, F contests and festival. Then send the merge commit; I merge and switch on alive_encounters,
alive_jobs, alive_places, alive_tavern, fishing and whatever else passed.

## G2 World systems switch-on (Sonnet; new session)
Each of these is merged on main but off: run its play:* test on current main, fix what fails (no redesign; BLOCKED on
design questions), and report it ready to switch on. Order (what a player meets most first): society_law and
society_recognition; weather_live and weather_effects; fatigue and camp_pitch; messengers and news_physical; war_marks;
physical_loot; ambushes; baggage_train and baggage_wagons; roads_speed and roads_ai; alive_events and
alive_incidents; quest_scenes; wilderness; world_music and ambient_beds. Batch at most three features per ticket.

## G3 Wildlife and hunting (Opus; new session)
The user allowed new assets (2026-10-22). Build hunting the KCD2 way on WISHLIST_WORLD section 4: animals streamed
by biome near the player (native tier first: hares, birds, herds; then deer, boar, wolves), flee and herd AI, kill,
butcher at the body (meat and hides into the roster, Scouting/Bow XP), poaching near royal forests as a crime through
Society/Law, wolves at night near camps kept off by fire. Assets: deer/boar/wolf need skinned meshes on native
skeletons (hog, dog, horse sets); the runtime route only does rigid meshes, skinned ones need the one-time editor
import (tools/assets/EDITOR_IMPORT_GUIDE.md): prepare the FBX and the click list so the user can do the import in one
sitting, and build everything else to work with stand-ins (native hog for boar, horse scaled down for deer, dog for
wolf) until then. Budget: 30-40 animal agents, under 0.5 ms a frame.

## G4 People and life (Sonnet; towns session, branch claude/native-behaviours)
Finish the per-culture indoor/outdoor checks and the crowd branch for merge. Then the life events of ALIVE_WORLD
section 9 that exist in code: the town crier with real news, weddings and funerals from campaign events, executions
already staged; market days and festivals visible in town. Nobody idle, nobody stuck, nobody off the navmesh.

## G5 Living countryside map-wide (Fable; S5 session, branch claude/s5-countryside-a146af)
Roll the countryside rules from Seonon and Epicrotea to the whole map (work sites from every village's production
with workers, footpaths, fords, mills, forest dressing), with the world appearance session running the build. Then
make the road alive: travellers that are campaign parties (caravans, villagers to market, lords' armies) visibly on
the roads at real size, plus the roadside happenings, so a 10-minute ride meets people.

## Coordinator
Merges, deploys, switches on, the regression (play:all) after each batch, playtests with a short checklist.
Performance session: measure the frame cost of each batch of switched-on systems (agents and ticks) and flag anything
over budget. Light and world sessions: idle unless a build is needed.

## Change, 2026-10-24 ~21:25 (user): build everything, no testing
"Build everything without testing or requiring me to playtest. I will playtest once everything is built." So from now:
- No in-game test runs. Withdraw your own queued tickets (never another session's). Compile-check only, into a scratch
  module. World builds (Python, the World appearance session) still run.
- Build your whole scope, not just the next item. Every feature behind its own battle_settings switch, set ON in
  battle_settings.shipping.txt and in its BattleSettings.cs accessor default, with tools/check_settings_profile.py
  passing, so a fault in the final playtest is one line to turn off.
- Read your code against the native code it calls (ilspycmd decompiles) where a test would have caught a mistake.
- Push and send the coordinator your merge commit plus one "what the user should try" line per feature. The
  coordinator merges, deploys and calls the user once for the big playtest.
- G2's scope grows: after reviewing and switching on the 21 off systems, build the designed-but-unbuilt living-world
  and society features of tools/design/ALIVE_WORLD.md, WISHLIST_WORLD.md and WISHLIST_SOCIETY_WAR.md (inventory first).
