# Writing ambient talk lines (R-94): the brief for a writer

For whoever writes lines into `CalradiaWorldEngine/ModuleData/AmbientTalk/<culture>.tsv` (a person, or a model asked to). Design and rules:
`AMBIENT_TALK.md` (sections 2-5) and `VALLEY_SOUND_TALK.md`. Check with `python -I tools/voice/check_ambient.py <file>` until it says `0 problems`.

**The user's bar (2026-11-14): "realistic and similar to KCD2".** Period-plausible talk about work, prices, weather, the harvest, lords and
taxes, rumours, worries, sickness, faith, family, neighbours. People who sound as if they belong to THIS culture and its land. Nothing
modern, nothing jokey or winking, no fantasy cliche, no exposition. Plain, earthy, specific, a little terse: overheard fragments of real
lives. People complain, gossip, haggle, fret, tease, mourn, boast.

## Format: TAB-separated, LF, UTF-8, exactly 7 columns

`set  kind  part  speaker  roles  when  text`

- **kind:** `convo` (a conversation part), `bark` (one line at or about the player), `hawk` (a trader's call).
- **part:** `open` / `body` / `close` for a convo; `line` for a bark and a hawk. A body is 2-4 lines, speakers `A` and `B` alternating (never
  the same twice in a row); the game adds an opener said by the other person than the body's first speaker, and a closer by whoever did
  not say the last line. So a body starts as a reply could start, and an opener is a greeting anything can follow.
- **roles:** who may say it: `towns`, `merchant`, `guard`, `keeper` (the tavern or inn keeper), `any`; comma-separated. A body line's roles
  column is `A roles/B roles`, the same on every line of the set. A bark's roles are one list, never `A/B`.
- **when:** world tags, space-separated, all must hold; `a|b` either; `!a` not; `-` always. Every line of one body set has the SAME `when`.
  - news: `war peace siege battle raid famine unrest riot festival prosper poor`; weather and time: `rain snow clear hot cold morning day evening night market`
  - **season: `spring summer autumn winter`** (the land's work follows it)
  - the player: `fame0..fame3 crime noble armed mounted stranger local`
  - place: `street tavern road village castle port`; **the valley's places: `field` (near a furlong's gang), `vines` (a vine or olive plot's gang),
    `pasture` (a shepherd's flock), `mill` (a mill or windmill), `inn` (an inn's or alehouse's yard)**
  - facts for a frame: one `fact_war fact_peace fact_siege fact_battle fact_raid fact_taken fact_death fact_marriage fact_deed fact_famine`, with `ours`, `ourlord`, `lady`
- **text:** one whole spoken sentence or two, 2-20 words, ending in `.` `!` or `?`. English, no spelled-out accent. No `{` `}` except a frame's slots
  (a slot ends its clause: only `. , ! ? ;` may follow it).

## Hard rules

1. **No names** of people, places, kingdoms, clans or gods ("the lord", "the baron", "up the valley", "the old mill"). Lords by name only in frames, by the game's rule.
2. **Any voice may say a line**: men and women, young and old. No "my wife", "my husband", no line that fits one sex only.
3. **Nothing modern** (the checker bans okay, kids, hello, minutes, job, boss, coffee, potato, tomato, sugar...). **No line twice** in a file.
4. **Hostile words are allowed** (a criminal player is insulted, a stranger eyed), words only.
5. **Lines react to the world**: write many with news and season tags.
6. **A line must be sayable by someone doing the thing the tag says**: a `field` line is said by someone in a field with a tool in hand, an `inn` line by someone
   at an inn's door. People at work talk while they work: short, breath between, about the work and the day, not speeches.

## Families (the set id starts with the prefix; the checker counts)

`open` `close` `small_` `news_` `bark_` `guard_` `hawk_` `tavern_` `road_` `work_` `frame_` (see AMBIENT_TALK.md section 4), and
**`valley_<topic>`**: talk of the land's own work and places, each line's `when` naming at least one of `field vines pasture mill inn`.
Vlandia's table needs 60 valley lines, 8 or more for each of the five tags.

Report: the line count and three lines you think best show the culture. Edit only your culture's file; append; keep every other line.
