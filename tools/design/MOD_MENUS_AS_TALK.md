# Other mods' menu options become talk (`mod_menus_as_talk`, 1)

Mod compatibility plan, workstream 2 (shared notes `roadmap/MOD_COMPAT_PLAN.md`). The user, 12-05: no menus over the world
except dialogue. Owner of the adapter and the table: ambient-talk. Owner of the scan and map notifications: aii-wave1.

**Player moment:** I walk into Sargot's tavern. A mod I installed adds "Hire a bard" to the town menu, which our world never
shows. I talk to the innkeeper: "I have other business with you." "Go on." "Hire a bard." "Aye, I can see to that." The
talk ends, and the mod's own code hires the bard, exactly as its menu button would have.

**Pillar:** people with routines; systems shown in the world. A mod's feature is met through a person, not a panel.

## How it works

- **Why it's needed:** our world never shows the three visit menus (`town`, `castle`, `village`;
  `SettlementPresence.IsHiddenVisitMenu`). They are still open, hidden, while the player is in a settlement, so their
  options' code keeps the context it expects. An option a mod adds to them is real but unreachable.
- **The table:** `CalradiaWorldEngine/ModuleData/ModMenuTalk/mod_menu_talk.tsv`, one row per option: mod, menu, option, who
  offers it, and optional wording, answer and `how`. A new mod is one row per option.
- **Where the rows come from:** `tools/menus/import_visit_options.py` builds the table from aii-wave1's menu scan
  (`tools/design/mod_menu_visit_options.tsv` on `claude/mod-menus-scan`, 867 rows; method in its `MOD_MENUS.md`).
  - **Kept:** only options in the game's own settlement menus that the world never shows: town, castle, village, and the
    arena, back streets, keep, dungeon and tavern menus.
  - **Left out:** an option in a mod's own submenu. It is reached through that mod's entry option, whose code opens the
    submenu over the world.
  - **Speaker:** set by the menu where the menu says who it is: the arena master, the back streets' notable, the keep's lord
    or guard, the tavern keeper, a village's notable. Elsewhere the scan's guess stands.
  - **Result:** 199 rows from 61 mods, 12-06. Left out: 572 in mods' own submenus, 62 wait or port menus, 20 repeats, 13
    debug, test or misread options, 1 unread id.
  - **Not hand-checked yet:** every row still says "scan" in its note until it has been checked by hand.
- **Who offers what:** `ModMenuTalkRules.KindsOf` reads the person.
  - merchant: traders, smiths, armourers, horse traders, shop workers, artisans (non-heroes), and merchant notables;
  - notable: any notable;
  - innkeeper: the tavern keeper;
  - lord: lords and ladies;
  - guard: guards and prison guards (the door-guard talk);
  - arena: the arena master.
- **Where the line hangs:** one player line, "I have other business with you.", on the native hubs: `hero_main_options`
  (lords, notables), `town_or_village_player` (other townsfolk), `tavernkeeper_talk`, and our `cwe_door_guard_talk`.
  Behind it are up to 12 option lines, then "Never mind." (back to the person's own talk). So hundreds of mods never crowd
  the native talk.
- **What is offered:** a row is offered when:
  - the person is of a kind the row names;
  - its option exists in this game (its mod is loaded);
  - the player is in a visit;
  - the option's own condition holds and the option is enabled. The condition is asked against the hidden visit menu:
    `GameMenuOption.GetConditionsHold(Game, MenuContext)`. A condition that throws means not offered, logged once.
- **What runs, after the talk has ended** (`ConversationEndOneShot`; never inside the conversation, since the code may
  open a screen):
  - `how=run`, the default. The option's own code runs as a click would: `NativeMenuOption.Run` when its menu is the
    current one, else `GameMenuOption.RunConsequence` against the hidden visit menu, with its condition asked again
    first.
  - `how=menu`: its menu opens over the world (`GameMenu.SwitchToMenu`), and the player picks the option there. This is
    for options whose code needs their own menu as context. Never on the three visit menus, which the world would not show.
  - **The fallback by design:** when an option's code switches to its mod's own menu, that menu is shown over the world,
    because `OpenWorldMenuView` shows every menu but the three visit menus. The native menu appears briefly, the player
    picks, and its "leave" returns to the hidden visit menu.
- **What it leaves alone:**
  - events that need an answer (ambush, sortie, robbery menus): those menus are shown anyway;
  - idle waits (workstream 2's other half);
  - map-only options.
- **AI Influence:** its talk handler (`AiiTalkHandler`) takes only non-hero people that no other handler takes, so it never
  meets these lines on townsfolk. Heroes keep native dialogue. Whether AI Influence's hero chat still shows a native player
  line on `hero_main_options` is the open question below. All our line ids start `cwe_mmt_`.

## The mods' own menus (`mod_own_menus_as_talk`, 1; R-163 brief B4, 12-06)

**Player moment:** I serve in a lord's army. I want new orders, so I walk to the commander's fire: "I would ask for a different
assignment." "I will see what the roster allows." The talk ends, and Serve as Soldier's own code runs as if I had pressed its
"Ask for a different assignment" button. I don't see a menu. Another day I kneel to a priest of Faiths of Calradia and say "I
would pray", or I tell the innkeeper "I will rest here until my hands are fresh" and the night passes with a fade.

**Pillar:** people with routines; systems shown in the world; the body as the interface.

- **What is new over the visit options:** the table `ModuleData/ModMenuTalk/mod_own_menus_talk.tsv` (68 rows, 11 mods, ten of them the 18) holds options
  that sit in a mod's *own* menus, not in the town, castle and village menus. Two columns more than the visit table:
  - `kind`: `visit` (blank; the old rows), `wait` (a wait menu), `event`, `camp` (a place of the mod's: hideout, port) or `other`
    (any other menu of the mod's own). With `mod_own_menus_as_talk` 0 every row that is not `visit` is left out.
  - `hours`: for `how=time` only (1 to 168).
- **Where the offer is made:** the same line, "I have other business with you.", on the same hubs. A visit row still needs the player to
  be in a visit (the hidden visit menu is its context). An own-menu row needs only *a* menu context (`CurrentMenuContext`), and asks its
  option's own condition against it. On the open map with no menu context nothing is offered (see "Not proven" below).
- **New speakers** (`ModMenuTalkRules.KindsOf`, the 6-argument form; the old 4-argument form is untouched):
  - `quartermaster`: a weaponsmith, armourer or blacksmith (they are also merchants);
  - `priest`: a preacher (occupation Preacher);
  - `banker`: a merchant notable (occupation Merchant or Goods trader);
  - `companion`: the player's companion hero;
  - `family`: a hero of the player's clan other than the player.
  A commander is any `lord`; a drill sergeant is a `guard`.
- **A wait becomes "pass time":** a row with `how=time` does not run the option. The line is said, and when the talk ends the adapter
  makes **one call**, `ModMenuTalk.PassTime(hours, "Mod:menu/option")` (`Func<int, string, bool>`, null until R-163 B1's lane,
  branch `claude/r-163-time`, sets it at session start). While it is null a time row is not offered, so no mod's wait is ever run as a menu
  or lost. It returns false when time cannot pass now (the line then logs "time could not pass"). Only `Smithing Essentials`' wait is
  such a row today: its option only waits until smithing stamina is full. The wait menus that *do* something while time passes
  (Faiths' praying, Retinues' timed wait, Serve as Soldier's party wait) are `how=run`: their own code runs, and they are the
  first targets once B1 can fold their wait into the world.
- **Left out on purpose** (in the table's header and in `MOD_MENUS.md` "The mods' own menus"): Back, Leave, Continue and Cancel buttons
  (a talk has "Never mind."); the steps of an event that needs an answer (ambush, sortie, orphan, duel, siege parley); "Talk to..."
  (it already is talk); and options whose id the scan could not read.
- **Coverage, 12-06:** of the 18 mods the fit counts as having menus of their own, 10 get rows (Serve as Soldier 12, Family Control 25,
  Faiths of Calradia 19, Lipotty 3, Tournaments XPanded 2, Simple Bank 2, Auto Trader 1, Hideout Plus 1, More
  Prisoner Interactions 1, Smithing Essentials 1; Arena Overhaul Redux gets 1 more in the same join menu). The other 8 (Molochs Duels, JGUM, Peasant Revenge, Retinues, Improved Hire
  Mercenaries, Better Bandits Plus, Bannerlord Plus, Settlements Change Culture) are events that need an answer, or have ids built at
  run time. The scoring of A2 stays with the relay's watching runs.
- **Proof:** xUnit `ModMenuTalkRulesTests` (kind and hours columns, the bad rows, the switch, the time gate, the new speakers, the
  shipped own-menu table: every row worded by hand, no row repeated in another table). Not run in a game.
- **Not proven (the risks that could sink it):**
  1. An own-menu option's code may expect *its own menu* to be current (`args.MenuContext.GameMenu.StringId`). Run from the hidden
     visit menu it can throw (caught, logged once, "not offered" or "refused"). The fix per row is `how=menu` (its menu opens
     over the world; the old fallback).
  2. On the open map between settlements the world may hold no menu context at all, so Serve as Soldier's party menu would not be
     offered while marching. The check: a run that enlists and reads `CurrentMenuContext` while walking.
  3. Faiths' menu ids for 14 of 19 rows are inferred (the scan read the option id, not its menu), so those rows may never be
     offered until a run reads the real menu.
  4. The time verb does not exist yet; the call is a stub.

## Popups (`mod_popups_as_talk`, 1; the Relay, 12-06: "build it next, as you designed it")

**Player moment:** I'm walking through Sargot's market. A mod's random event fires: "A Stranger. A ragged man asks for
bread." No window comes up. My companion, walking beside me, turns and says it: "A ragged man asks for bread." I answer
"Give him a loaf" or "Ride on", and the mod's own code runs as if I had clicked.

- **The hook:** the game's two popup events, `InformationManager.OnShowInquiry` and
  `MBInformationManager.OnShowMultiSelectionInquiry`. At session start their handlers (the game's popup window) are taken
  aside and ours is put in their place. Ours forwards every popup it doesn't turn into talk. It is not a patch on
  `ShowInquiry`, which is small enough to be inlined into its callers (`Patches/StoryPopups`). A handler that subscribes
  later is taken aside on the next popup, so nothing is shown twice after that.
- **Whose popup:** the code that showed it, read from the stack. Only a gameplay mod's popup becomes talk. These always stay
  popups: the game, its DLC, our own mod, and the settings and error libraries (MCM, ButterLib, UIExtenderEx, Better
  Exception Window, Harmony, .NET).
- **It stays a popup when** (`PopupTalkRules.Decide`):
  - the player isn't walking the world;
  - a talk or fight is on, or another popup is being said;
  - it has a timer (it needs an answer before time runs out);
  - it asks for more than one pick, or has more than 8 choices, or none;
  - nobody is near.
- **Who says it:** a companion within 30 m, else the nearest friendly local within 15 m. Not a lord or notable, and not
  someone already bringing an incident.
- **What is said:** the popup's text, led by its title when the text doesn't carry it.
- **The player's lines:**
  - for buttons: "yes" then "no" as the popup words them; a notice with neither gets "I see.";
  - for a pick list: its enabled items, then "Never mind." if it may be left.
- **When the talk ends:** the popup's own callback runs with the answer. If the talk is left without an answer, the popup is
  shown after all, so no mod's event is lost.
- **News:** every gameplay mod's popup, talk or not, goes to `ModPlacesBehavior.NoteText(source, text)` (things-todo-wild,
  `claude/r-147-mod-places`), so a settlement it names holds it as news. It is found by name, so it's inert until that
  branch is in the build.
- **Not covered:** text-entry popups (`ShowTextInquiry`) and scene notifications stay as they are. So does any mod's own
  custom screen that is not one of these two popups.

## Proof

- **Offline:** xUnit `ModMenuTalkRulesTests` (also the own-menu rows, above) and `PopupTalkRulesTests`. The first covers:
  - the shipped table parses with no problems;
  - columns in any order;
  - each bad row is left out and named;
  - duplicates;
  - who counts as which kind;
  - offers by kind, by whether the option exists and is available, in table order, capped at 12;
  - answers.
- **Game:** to come, once the table has rows. A test word walks into Sargot with a mod that adds a town option, talks to its
  person, and checks: the line offered, the option's code ran (`ModMenuTalk.Ran`), any menu it led to shown, and 0 throws.
  Not run yet: the user's 12-05 rule is to build without test runs, and the table is empty until the scan lands.

## Open

- **AI Influence and hero talk:** does AI Influence's hero chat still show native player lines? If it hides them, the lord
  and notable rows need another way in. Asked of aii-wave1.
- **Rows still marked "scan":** each needs a hand check of its speaker and wording, and of whether its code runs from talk or
  needs `how=menu`. The first are the slice's: Sargot's town, its keep, the arena and the tavern.
- **The port menu (13 options):** left out until we know whether the world shows War Sails' port menu.
- **Wording:** a menu button's text read aloud as a player line ("Recruit mercenaries") can sound like a button. The `line`
  column lets a row say it naturally; the first rows should be worded by hand.
- **How many options run cleanly from talk, and how many need `how=menu`:** found row by row, as each mod's code is read.
