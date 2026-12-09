# The captain's report, voiced (`captain_voice`, 0)

The user, 2026-12-02: "Can there be voice lines for when your captain reports". This voices R-146's `battle_summary_in_world`
(LIVING_SIEGES.md, "No battle summary"). Owner: ambient-talk (R-94) for the voice; siege-works for the talk and its hooks.

**Player moment:** the last of them breaks and runs. My captain walks over, tired and hoarse: "We held, my lord, but we
paid for it. We lost seven. Four are wounded. We took eleven of them alive. And the prisoners, my lord?" I say "Chain them,
they walk with the wagons." He nods: "Aye. I'll see them chained."

**Pillar:** people with routines; systems shown in the world. The fight's numbers come from a person, not a panel.

## How it sounds natural with any numbers

The report is a few **whole sentences**, each its own clip in one voice, said back to back with a 0.25 s breath between them:

1. **Opener, by how the fight went** (3 each, with the delivery set by mood):
   - a clean win, relieved: "It's done, my lord."
   - a costly win, grim: "We held, my lord, but we paid for it."
   - a near thing, shaken: "We're still standing, my lord. Barely."
2. **The dead:** "We lost no one." / "We lost one man." / "We lost seven."
3. **The wounded:** "None are badly hurt." / "Four are wounded."
4. **The prisoners:** "We took eleven of them alive."
5. **Captives freed**, when there are any: "We freed three of their captives."
6. **Loot**, when there is any: "Their gear is in the packs."
7. **His question:** with prisoners, "What do we do with the prisoners, my lord?"; without, "Your orders, my lord?"

**Counts:** exact up to twelve. Beyond that, in bands, as a captain would say them: fifteen or so (13-17), about a score
(18-24), near thirty (25-34), two score or more (35-49), more than fifty. Each count sentence is recorded whole, so there is
no word splicing. The breaks fall where a speaker breathes anyway.

**How the fight went** (`CaptainReportRules.OutcomeOf`, from our men at the start, dead, wounded and the enemy's count):

| Outcome | When |
|---|---|
| Near | half our men or more are down, or a third are down against a host half again ours |
| Costly | ten or more dead, 15% of ours dead, or 30% down |
| Clean | anything else |

**His answers to the player's order** (two takes each): chain them, "Aye, my lord. They'll walk with the wagons."; let the
common men go, "Aye, my lord. I'll cut them loose."; see to the wounded, "Aye, my lord. I'll see to them."

"my lord" becomes "my lady" for a woman player. Each form is its own recorded line.

## Voices

One captain per culture, a man (`captain`) and a woman (`captainf`), because the captain is the player's first companion and
may be either. Both are cast as hardened soldiers, measured and tired after a fight, hoarse from shouting, with the culture's
accent in the same words as its town cast. The voices are synthetic and designed from a written description: no real person
and no native clip. Casts: `tools/voice/casts/captain_<culture>.json`, written by `make_captain_casts.py`. Lines:
`tools/voice/captain_lines.tsv`, 104 lines.

- **Accents:** vlandian, imperial_low (also used for the empire's high register: a soldier, not a senator), sturgian,
  battanian, khuzait, aserai, nord.
- **Kept to the captain:** the voices have the class `captain`, which no speaker has, so the game never casts them for
  anyone else (`VoiceCasting`; xUnit `A_captain_voice_is_never_cast_for_anyone_else`).
- **Moods:** `voice_pack.py` MOODS gains relieved, grim and shaken. A line's `mood:<name>` in its "who and where" picks one.
- **Clips:** 104 lines × 2 voices × 7 cultures = 1,456 clips, about 60-100 min of GPU. Vlandia (the slice) goes first: 208
  clips, one slot.

## The hook (for siege-works)

- `CaptainReportRules.OutcomeOf(oursAtStart, dead, wounded, enemyAtStart)` gives a `CaptainOutcome`.
- `CaptainReportRules.Compose(outcome, dead, wounded, prisoners, freed, goods, playerFemale, seed)` gives a `Report`.
  `Report.Text` is the line the talk shows. `Report.Lines` are the sentences to say. `seed` is anything stable for the fight.
- `CaptainVoice.Instance?.Say(captainAgent, report.Lines)` is called when the report line shows. It returns false, and
  nothing is said, when `captain_voice` is off or his voice lacks any sentence.
- `CaptainReportRules.Ack(order, playerFemale, seed)` gives the captain's answer line. Show it, and call `Say` with that one
  line.
- `CaptainVoice.Instance?.Hush()` when the talk ends early.
- **Native's own voice:** the report's whole text has no clip, and native leaves companions to their own actors, so native
  plays nothing over him.

**Lip sync:** this uses the D162 guard as ambient talk does. Lips start only on a sound that started, and are let go when the
words end (the clip's `talk=` length, with its 3 s silent tail still playing). Lips always go before the sound is stopped.

## Proof

- **Offline:** xUnit `CaptainReportTests`. The table holds exactly the sentences the rules can say. 5,000 random fights
  compose only table lines. Bands, outcomes, my lady, and the same fight giving the same words are covered. Then
  `check_voice_pack.py` runs on the made pack.
- **Game:** siege-works' `battlesummary` word with `set:captain_voice=1 set:voice_lines=1 set:lip_sync_guard=1`. Pass: the
  report is heard, sentence by sentence (`CaptainVoice.Said` equals the report's sentence count), 0 refused, 0 not started,
  and no "Null sound event for lip sync" in rgl_log. Checklist for the ear: same voice and pace across the sentences, and the
  breath between them sounds natural.
- **Synthetic-voice disclosure:** these are covered by the release's existing line (all our voices are synthetic).

## Not yet

- **A defeat:** he does not come (LIVING_SIEGES.md cut list).
- **Sea fights:** the same report, but a "ship" variant for freed captives and loot is not written.
- **Names of the fallen** (a companion lost): not in this pass.
