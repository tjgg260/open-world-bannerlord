# Action sounds (action_sounds, D108, R-94)

**The player moment:**
- I ride into the cover and three bandits rise with a shout.
- In the tavern, the room roars as the ring clears and the keeper bellows; the crowd cheers on every blow, and roars for
  the winner.
- I kneel by a body and hear the sack's rustle and a purse's clink.
- At the notice board a page turns, and taking a notice down sounds the quest chime.
- I kneel at a clump of herbs by the road: my hands rustle in the leaves, and the sack takes them.

**Pillar:** systems shown in the world. CLAUDE.md section 0 asks for "sound and feedback for every action". D108 found
these silent.

**Code:**
- `Gameplay/Audio/ActionSounds.cs`: the calls.
- `Gameplay/Audio/ActionSoundRules.cs`: the rules, pure, tested by xUnit `ActionSoundRulesTests`.
- Hooks: `Ambush/Ambushes.cs` (both directions), `Ambush/PartyAmbushes.cs`, `Alive/TavernBrawl.cs`,
  `Looting/LootField.cs`, `Alive/NoticeBoards.cs` and `Survival/Gathering.cs`.

**Switch:** `action_sounds`, default 0.

| Action | Sound (native only) | Where |
|---|---|---|
| An ambush springs (bandits on the player, the player's men, a band on a party) | the men's own voice yell, up to 3, nearest the player first | each man |
| A tavern brawl begins | `arena/cheer_medium`, and the tavern keeper's yell (one within 30 m) | the ring |
| While the brawl lasts | `arena/cheer_small` and `cheer_medium` by turns, every 5-9 s, at most 12 | the ring |
| The brawl ends with a winner | `arena/cheer_big` (none when the watch breaks it up) | the ring |
| A body searched | `ui/inventory/sack`, and `ui/notification/coins_positive` for a purse | the player |
| The notice board read | `ui/panels/encyclopedia_page` | the player |
| A notice taken down | `ui/notification/quest_start` | the player |
| Herbs, greens, berries or mushrooms gathered | `mission/movement/foley/villager/villager_bush_cutting`, then `ui/inventory/sack` | the patch, then the player |

`check_data.py` checks every event name against native's sound data. Each call is a no-op with the switch off, and none
throws.

## Proof

- **Offline:** xUnit `ActionSoundRulesTests` (shouters, crowd gaps, which roar). `check_data` 0 problems.
- **In game, next batch, with `set:action_sounds=1`:** each word records what was made, and checks it with the switch on.
  - `play:ambushes`: "the ambush springs with a shout".
  - `play:brawl`: the room's cheer at the start and the big cheer for the winner. The keeper's yell and the roars in
    between are recorded only.
  - `play:looting`: "searching a body rustles".
  - `play:jobs`: the board's page and the quest chime.
  - `play:things_gather`: "gathering rustles the bush" (added 12-01).
- **Off arm:** the same words with the switch off record 0 made.

**Not checked:**
- whether the arena cheers read as a tavern crowd, which needs a listen at the playtest;
- whether the UI events play when made at a position in the world (2D events should ignore the position);
- whether native's bush-cutting foley reads as hands picking herbs rather than a blade, which needs a listen.
