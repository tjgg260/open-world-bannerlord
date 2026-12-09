# People react as you pass (R-148, the movement half)

Switches `pass_reactions` and `player_greet` (both 0), `player_greet_key` (N). Owner: the animation lane (movement);
ambient-talk (R-94) owns the lines. Code: `Gameplay/Alive/PassReactions.cs` (the game side), `PassReactionRules.cs` (pure,
xUnit `PassReactionRulesTests`).

## Player moment

"I ride into Sargot at a trot and the woman with the basket steps off the cobbles to let me by. On foot in the market a
man raises a hand as I pass on his left; a boy trots after me for a while. With my sword out, the gate guard stops and
watches me. When I come back as an enemy of the realm, people scatter." Pillar: people with routines.

## What is native

- **Greetings:** `act_greeting_front_1-6`, `act_greeting_left_1-4` and `act_greeting_right_1-4`. They are in `as_human_warrior`
  (front) and `as_human_hideout_bandit` (left and right), which the town sets build on. Each carry set maps them to its own
  greeting while carrying (`anim_greeting_carry_head`, `_back`, `_front`, `_axe`, `_staff`...). No native code plays them in
  the sandbox.
- **Fear:** `act_scared_reaction_1-2`, `act_scared_idle_1-3` and `act_scared_to_normal_1-3`. They are in the hideout-bandit
  set; the carry sets map them to their walking idle, so a carrier only runs.
- **There is no bow, nod or hand-on-sword clip.** A bow is a front greeting for now. These three go on R-144's list of new
  clips.

## Who does what (PassReactionRules.Decide)

Each person within 15 m is decided once per pass: a 120 s cooldown per person, at most 4 reacting at once, 0.4 s between
starts. Stepping aside and fleeing skip the gap, but never the cap.

| The player | Townsfolk / merchant | Guard | Child |
|---|---|---|---|
| at war with the place, or wanted (crime over 30) | flee within 12 m, else stare | stare | flee within 12 m |
| riding faster than 1.5 m/s, them ahead in his lane (within 10 m, within 2.2 m of the line) | step aside 2.5 m | step aside | step aside |
| killed someone in the last 5 min | stare; 3 in 10 back away within 6 m | stare | stare |
| weapon drawn | 7 in 10 stare | stare (even unseen) | 5 in 10 stare |
| a noble (holds a fief or rules) | 8 in 10 bow | 8 in 10 salute (bow) | - |
| on bad terms with the place's lord (-20 or worse) | 4 in 10 snub (a cold look) | - | - |
| anyone else, seen | greet 2 in 10 (merchant 4, clan tier 3+ 4.5), more with a good relation | 15 in 100 stare | follow 2 in 10 (mounted 3.5) within 10 m and under 4.5 m/s, else 3 in 10 wave |

Nobody reacts who is busy: on a horse, using a spot, held by a town idle, or in a pose that is not standing or walking. The
player's own men, heroes, enemies and anyone in a conversation, near a fight, or in a mission of more than 600 agents are
left alone.

## How a reaction plays (PassReactions)

- **Their walk is kept.** The person's scripted target is read when the reaction begins and given back at the end. If they
  had none, they go back to where they stood. If another system gives them a new target meanwhile, the reaction lets go at
  once and gives nothing back: the owner wins (counted as "taken over").
- **Greet / bow:** a walker stops, looks at the player and plays the greeting for the side he passes on (front within 35
  degrees, else left or right). The hold lasts the clip's length (1.5-4 s), then they walk on.
- **Stare / snub:** they look at the player for 3-6 s. A guard also stops.
- **Step aside:** 2.5 m off the rider's line, on the navmesh, away from it. Back on their way once he is past, at most 10 s.
- **Flee:** the scared start, a run of 18 m away from the player (navmesh), a cowering idle there for up to 4 s, then
  scared-to-normal, then back.
- **Follow:** a child keeps 3 m behind the player, a little to one side, for 12-25 s. They stop if he rides off fast or
  gets 25 m ahead.
- Each reaction is staggered by 0.2-0.8 s (0-0.3 s for safety), so people never move in step.

## The greeting key (player_greet)

- N (rebindable in Options > Keys) greets the nearest free person within 5 m in front.
- **A tap is kind.** The player plays `act_greeting_front_1` if he is standing on foot. They answer with a bow (to a noble),
  a greeting, or a snub (at war, wanted, or disliked).
- **A hold of 0.6 s is rough.** The player plays `act_conversation_threat_point`. A guard stares. Others stare or, 2 in 5,
  flee.

## The hook for ambient-talk (the lines)

- `PassReactions.Reacted (Agent, string tag)` fires as each reaction shows. The tags are `react_greet`, `react_bow`,
  `react_step_aside`, `react_stare`, `react_flee`, `react_follow` and `react_snub`.
- `PassReactions.PlayerGreeted (Agent, bool hostile, Reaction answer)` fires on the key's greeting.
- `PassReactions.TagOf(Agent)` gives what a person is doing for us now.

Ambient-talk keys a bark to the tag ("My lord", "Mind the horse!", "Run!"). We play no sound and show no text ourselves.

## The lines (pass_barks, 0; owner ambient-talk)

"I trot through the gate and a carter hops aside: 'Mind the horse!' A woman with a basket dips her head: 'My lady.' I press N
at the baker and he says 'And good day to you.'"

- **Where they come from:** each reaction has its own set in the culture's table, named by its tag (`react_greet`, `react_bow`,
  `react_step_aside`, `react_stare`, `react_snub`, `react_flee`). Vlandia has 47 lines. They are never said in passing talk, only
  as the reaction shows (`AmbientTalkRules.PlanReaction`; the game side `Alive/AmbientTalk.React.cs`).
- **Who:** only people ambient talk already hears: voiced, grown, on foot, within its ring. The line is said in their own voice
  with lip sync, as a bark, and fits their role (towns, merchant, guard) and trade (`line_fit`).
- **What fits:** the world's tags as for any bark (mounted, armed, crime, war, the hour, the place), plus the player's sex
  (`male`/`female`: "My lord." or "My lady."). Two tags are true only here: `answer` (the reaction answers the greeting key:
  "And good day to you.") and `threatened` (that greeting was the rough one: "I want no trouble.").
- **How often:** greet 6 in 10, bow 7, step aside 6, flee 7, snub 5, stare 3 (a stare is mostly silent), follow never (no
  child's voice is cast). One person at most once in 120 s; reactions' lines at least 3 s apart; never over another bark. A
  crowd stepping aside is one "Mind the horse!", not a chorus.
- **The greeting key is always answered**, past the chance and the cooldowns, and the answer cuts a passing bark short.
- **Silent until voiced:** a line plays only when its clip is in the pack. The 47 lines need a voice-pack slot (`ambient_pack.py
  prepare`, then `voice_pack.py gen`/`finish`); until then the reactions stay silent.
- **Cost:** nothing per frame. One plan per reaction shown (at most 4 at once), a walk over the table's barks.
- **Cut:** a child's line as they follow (no child voice is cast; casting rules: children are on screen only); other cultures'
  sets (after Vlandia is heard).
- **Proof:** xUnit `PassBarkTests` (never said in passing, the set's own line, lord or lady, answers only to the key, one voice
  not a chorus, cooldowns, the chance, the shipped table has a line for each). In game: one Sargot ride with `pass_reactions=1`,
  `pass_barks=1`: the log's "begins as they react" lines, one per reaction said, never two within 3 s.

## Cost

- One `GetNearbyAgents` in 40 m (the calm check) and one in 15 m every 0.25 s, then a few dot products per person.
- An action name is read only for a candidate.
- At most 4 held at once.
- No allocation in steady state: the lists are reused, and a `Held` is made only when a reaction starts.
- Nothing runs in battles or crowds of more than 600.

## Proof

- **Offline:** xUnit `PassReactionRulesTests` (22): every row of the table, the side of the greeting, native's clip ranges,
  every reaction's tag and hold, the cooldown, gap and cap, and pruning.
- **In game (not run yet):** `play:pass_reactions` (start in Sargot). The player rides into the centre at a trot, walks two
  slow loops of the market and stands. It checks:
  - the greeting and scared clips exist in the sets present;
  - 3 or more reactions of 2 or more kinds begin by themselves;
  - none is refused for want of a clip;
  - nobody is left held, and everyone was given back or taken over;
  - each reaction fired its tag.

  The off arm, `play:pass_reactions_off`, must fail at "reactions begin". `play:player_greet` adds the key's greeting, kind
  and rough. The key press itself is stood in for: the word calls what the key calls.

**Not checked:**
- How the greetings read, and whether a walker stopping to greet looks right. This needs a picture beside native.
- Whether the step-aside can be seen at a trot. Glide teleports the player, so his speed is read from his moves.
- The run's speed when fleeing (the agents' walk mode may keep them walking).
- The children's follow against DistrictCrowd's re-routing (it should show as "taken over").
- Frame cost (in the batch's frame check).
- The key on a pad (keyboard only).
- That N is free outside the free camera (the keys survey word will tell).
