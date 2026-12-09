# COMPAT: Retinues and Free Company in our world (workstream 8, design for approval; 2026-12-06)

Owner: army-movement-build. Code home: `Gameplay/Compat/Retinues/` and `Gameplay/Compat/FreeCompany/`, each active only while its mod is loaded, behind
`compat_retinues_world` and `compat_freecompany_world` (ON). Read from the decompiled DLLs (Retinues 1.5.14.35, Free Company 1.7.0), never loaded,
never edited or shipped. **A correction to the plan's wording:** neither mod hires a captain in a tavern. Retinues is the player's *own troop tree*
(custom troops with their own kits, doctrines and feats); Free Company is the player's *mercenary status* (a contract, a signing bonus, armies,
and a path to a fief). The plan's moment is built from them as below.

## The player moment
"My sworn men ride at my back in the kit I chose for them, my banner on their shields, and at night they sit round my fire. In Derthert's hall I sign
the company's contract with the old lord's seal and a purse is counted onto the table. When I do well, a steward walks out with the deed to a hill fort;
when I cross my employer, his heralds say it in the square."

## Retinues: what it does today
- A **custom troop tree** for the player's clan and kingdom (`WCharacter`, a loadout of battle, civilian and siege equipment sets per troop), an
  editor screen (Gauntlet, from the clan screen), equipment **stocks** and rebates, staged training and equipping, **volunteer swaps** (notables
  offer your troops), **auto-join**, and 20 **doctrines** with **feats** (Captains, Iron Discipline, Road Wardens, Royal Patronage...).
- In a fight `Mission.SpawnAgent` has a **prefix** (`Mission_SpawnAgent_Prefix`): for a custom troop in a combat mission it picks the troop's loadout set
  by battle type (field, siege, naval) and policy, instead of the character's default kit.
## What is missing / broken in our world
1. **The loadout prefix never fires in our world (a real fault).** Retinues decides "combat mission" **once per Mission and caches it**
   (`MissionHelper.IsCombatMission`, `GetBattleType`). Our open-world mission starts in StartUp mode with no MapEvent, so it caches *not combat* for
   the whole session, and every custom troop in an in-place fight spawns with the default kit, never his chosen siege or field set. Our fights are
   in place (`OpenWorldBattles`), so this is every fight.
2. **PartyPresence spawns custom troops** (`AgentBuildData(c)`) through the same `SpawnAgent` prefix, so their chosen **civilian/battle** sets also
   follow the stale cache on the road.
3. The sworn men have no place at the fire (R-151 seats men by troop, not by "this is your retinue").
## Design
- **Cache reset** (`retinues_combat_cache`): our battle start and end, and `Campaign` daily tick, clear `MissionHelper._cachedMission`,
  `_cachedBattleMission` and `_cachedBattle` by reflection on type name (a few static fields), so Retinues recomputes for the fight in progress and
  falls back to "not combat" on the road. Cost: three field writes a battle. This is the whole fix for 1 and 2.
- **Retinue at the fire** (`retinues_camp`): the player's custom troops take the seats nearest his tent in `PlayerCamp`/`CampEvening`, wearing their
  civilian set, banner and clan colours (`Livery`), and R-151's companion-request talk may use one of them. By `CharacterObject.StringId` prefix
  (Retinues makes `retinues_*` ids; checked at start, else the part stays off).
- **Doctrines as sights** (later): a doctrine such as Road Wardens or Captains shows as a banner bearer or a sentry on the road. Not in this page's cost.
## Free Company: what it does today
- A **mercenary clan** that keeps its freedom: a contract with a kingdom (weight and multiplier models, `ContractMultiplierPatch`, signing bonus,
  `ScornedEmployerBehavior`), **armies only for the clan** (`ArmyClanOnlyGuard`, patches on the army management screen and on joining by dialogue), an
  **earned path** (`EarnedPathBehavior`: influence milestones 25/50/75/100 per kingdom end in a surrender gift of a fief) and a **seized path**
  (`SeizedPathBehavior`), **renunciation** (leave the kingdom), fief and vote guards, and a MCM settings page. One event of its own
  (`PlayerSettlementTaken`).
## What is missing in our world
Every step is a number or a menu: the signing bonus, the contract, the milestones, the fief gift, the scorn. Nothing is a scene.
## Design
- **Contract in a hall** (`fc_contract_hall`): when the contract is made (a native mercenary-service start event plus FC's own state), the lord's hall
  holds a short scene: lord and steward at a table, the signing bonus counted from their purse into the player's hand with a spoken line (our
  paymaster pattern from `COMPAT_SERVEASSOLDIER.md`). Reads the contract through native events, so it needs no FC internals.
- **Milestones spoken** (`fc_milestones`): FC's influence milestones (25/50/75/100) become a line from the kingdom's herald or the lord when next met
  ("Derthert speaks of you at his table"), reusing Recognition and Deeds spoken.
- **The fief gift as a ceremony** (`fc_gift`): the surrender gift of a settlement walks as a steward with the deed to the player at the gate (our
  settlement entry), not a message.
- **Scorned employer** (`fc_scorn`): a lord you crossed refuses you at his door, and a patrol says why (the existing heralds and patrols).
- **Armies:** nothing to do: our ArmyMembership and ArmyColumn already hold an army of the clan; FC's guards only limit who may join.
## Hooks
Retinues: reflection on `Retinues.Game.Helpers.MissionHelper` statics; `CharacterObject` ids. Free Company: native `CampaignEvents` (mercenary
service started and ended, clan influence changed, settlement owner changed, which FC itself listens to); a Harmony **postfix by name** on its
signing-bonus method only if the event path misses it. No FC or Retinues API exists (neither publishes one).
## Switches (ON)
`compat_retinues_world` (`retinues_combat_cache`, `retinues_camp`), `compat_freecompany_world` (`fc_contract_hall`, `fc_milestones`, `fc_gift`, `fc_scorn`).
## Cost (days)
| Part | Days | Risk |
|---|---|---|
| Retinues cache reset (+ test word that logs the recomputed type) | 0.5 | low; the highest value |
| Retinue at the fire | 1.0 | medium |
| FC contract hall + signing bonus | 1.0 | medium |
| FC milestones spoken, fief gift, scorn | 1.5 | medium |
| **Total** | **4** | |
## Decisions for the relay
1. Build the Retinues cache reset first and alone (0.5 day, a real fault, no design risk): approve now?
2. Free Company parts: all four, or only the contract hall and the fief gift?
## Not checked
No game run; FC's and Retinues' behaviour read from source only; MCM settings are not read; whether Retinues' cache is also reset by a Mission end we
do not have (our mission lives for the session, so it is not).
