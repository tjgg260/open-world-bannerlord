# R-147 x R-158 wave 2: hailed on the road, and the bandit toll

Owner: things-todo-wild (relay 12-02: the two ideas split to R-147, built on wave 1's groundwork, which is in the vc17 line).
Ranked list: shared notes `roadmap/aii_ideas/AII_IDEAS_RANKED.md` #5 and #6. Status: designed; not built.

**Gate:** both ideas have people come to the player (`Scene.ApproachPlayer`), so each AI line's stall (AII-2, 250-450 ms
seen on 12-01) is in the player's face.
- Both are built behind their switches at 0, and neither turns on until AII-2 is measured from the user's play logs
  (`compat_aii_freeze_probe`).
- Without AI Influence both are inert, and today's roadside scenes and native meeting talk stay as they are.

## Hailed on the road (`compat_aii_hailed`)

**Player moment:** "A carter with a broken wheel waves me down, or a farm wife asks after her goat, which really is by the
oak. I help, and later her husband nods at me in the field. About once every few minutes, never twice in a row."

**Pillar:** people with routines; land with a story.

- **Who:** a person of a live roadside scene (`Happenings`). These scenes are real and already staged with their props:
  the broken wagon, the wounded man, the lost child, pilgrims, refugees, deserters, a funeral, and R-147's moments (a
  traveller, strayed sheep, a pedlar, a dead horse, a hunter, a messenger, the ford, a beggar).
- **When:** the player passes within 30 m of them (unforced). All of these must hold:
  - on foot or at a walk (under 4 m/s);
  - not in a fight or a talk;
  - no AI Influence request already out;
  - at most one hail per 4 real minutes;
  - never the same kind twice in a row;
  - each scene hails once.
- **How:** `Scene.ApproachPlayer(scene_agent_N, situation)`. The situation (600 characters at most) comes from the scene's real
  state: the kind's line, the place ("on the road a kilometre east of Calioc"), and what they want ("help with the wheel";
  "the child is the miller's, from Calioc"). The person walks up and speaks first.
- **Their action:** `cwe_help_here` runs the scene's own consequence, the one our scripted talk already has: mend the wheel,
  tend the wound, feed the refugees, alms for the pilgrims, take the child home. Wave 1's point-the-way and leads stay
  offered as before.
- **While the request is out:** the hailer holds a waiting pose, and our ambient talk within 8 m holds its line
  (`AiiFacts.RequestOut`).
- **Fallback:** if AI Influence is absent or busy, or the approach is refused, nothing new happens. Walking up and pressing
  Talk opens our scripted lines, as today.
- **Afterwards:** the scene is done by its own consequence. The deed and the news follow today's paths (R-150 deeds; wave 1's
  local news).

## The bandit toll (`compat_aii_toll`)

**Player moment:** "Four looters step out at the ford: 'Three silver or your horse.' I bluff, pay or threaten. They melt
into the reeds, or we fight right there in the water. That evening the inn is talking about it."

**Pillar:** systems shown in the world; land with a story.

- **Who:** a hostile bandit party that meets the player in the world. Today native's meeting talk opens
  (`OpenWorldConversations`, the map conversation with the party).
- **With the switch:** before native's meeting talk opens, the band's leader (its agent in the world) approaches through
  `ApproachPlayer`. His situation carries the real numbers:
  - his men, the wounded, the band's food in days, its morale;
  - the player's men;
  - the toll he asks.
- **The toll** (a pure rule, xUnit):
  - 3 denars a man of his, more if the band is hungry, less against a stronger party, never more than a tenth of the
    player's gold.
  - Against a party three times his strength he asks nothing and tries to slip away.
- **His actions:**
  - `cwe_toll_paid,amount:N`, when the player agreed. We move the gold (`GiveGoldAction`), clamped to the toll he asked.
  - `cwe_stand_down`: the band lets the player pass. The encounter ends, and the band keeps clear of the player for 6
    campaign hours.
  - `cwe_fight_here`: the fight starts at once, in place (native's attack path, no menu).
- **The veto:** for this speaker, `attack:` is swapped for `mod:cwe_fight_here` (AII-6), and AI Influence's own
  `transfer_gold:receive` is dropped, so only our clamped toll moves gold.
- **Holding native:** the meeting stays not-done while the talk is live, for 90 s at most. A timeout or a failed approach
  hands back to native's meeting talk, as today.
- **Afterwards:** the inn talks about it. A local fact of the Bandits kind at the nearest settlement goes out through wave
  1's local news.
- **Before building:** read `OpenWorldConversations`' meeting path and `PlayerEncounter`'s meeting state (0.5 day). Holding
  native's encounter while another talk runs is the riskiest part.

## Cost, order, proof
| Item | Days | Runs |
|---|---|---|
| Hailed: pure rules (situation text and caps, budget, kind to consequence) + xUnit | 0.5 | 0 |
| Hailed: game side (approach trigger, action, waiting pose) | 1 | 0 |
| Toll: read the meeting path | 0.5 | 0 |
| Toll: pure rules (toll, veto swap, clamps) + xUnit | 0.5 | 0 |
| Toll: game side (hold, approach, three actions, fallback) | 1.5 | 0 |
| One no-request run: the triggers fire and the approach is called (it fails gracefully with AII's backend refusing or absent) | 0.25 | 1 |

- **Order:** hailed first (lower risk, its scenes are already staged), then the toll.
- **Proof:**
  - Offline: xUnit.
  - The run above: the triggers and the fallback.
  - The talk itself: the user's play, with one checklist line each:
    1. Walk past a broken wagon: the carter waves you down and asks for help. Say yes: the wheel is mended, as in our
       scripted talk.
    2. Meet a small band: the leader names a toll that fits the band and your purse. Pay: the gold moves once. Refuse: you
       fight where you stand, with no menu.

## Risks, and the check that retires each
- **AII-2:** a stall in the face of an approaching person. Retired by the freeze probe numbers from the user's play, and
  this is the gate.
- **AII-6:** an `attack:` opening the encounter menu. Retired by the veto swap plus the toll run's provoke step.
- **Nagging:** retired by the hail budget, counted in the run (hails per 10 minutes).
- **The approach refused by AI Influence's own filters** (our spawned people): retired by the fallback, and the run logs
  each refusal.

## Not checked
- None of it is built.
- The meeting path is not read yet.
- Whether `ApproachPlayer` works on people spawned by Happenings is unknown. The 1b risk ("AI Influence's own filter may
  refuse our spawned agents") applies here too.
