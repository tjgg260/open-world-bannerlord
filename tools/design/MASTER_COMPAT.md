# The master compat patch (2026-12-06)

The user, 12-06: "write master patch that makes all our mods compatible and also ensures they all have a way to interact well with our
open world mod".

## The player moment

I start a campaign with about 290 mods and walk into the world. Every mod's system reaches me as a person, a place or a line of talk,
never as a menu over the world. If anything in my set is wrong (a mod the audit says to leave off, one too old for 1.5.7, our world not
loaded last), one line tells me so, and `compat_report.txt` says which mod and why.

## What it is

One branch, `claude/master-compat`, holding every compat piece the lanes built, plus a hub that ties them together:

| Layer | What it does | Switch | Where |
|---|---|---|---|
| **Hub** | At the first hour of a campaign, matches every loaded module to the master manifest, asks each integration submod whether it came on, and writes `compat_report.txt` (one line per mod). One line on screen only when a mod needs attention. It changes no behaviour. | `compat_hub` | `Compat/CompatHub.cs`, `CompatHubRules.cs` |
| **Master manifest** | Every mod in the audit (379 rows: 270 IN, 25 IN-unread, 5 needs-port, 37 alternatives, 29 skips, 5 folders to turn off, the game, ours), with its batch, load order, system, generic bridges, our submod for it, and the least version that works on 1.5.7. Generated from `MOD_AUDIT.md`; never hand-edited. | | `ModuleData/compat_manifest.tsv`, `tools/compat/make_compat_manifest.py` |
| **Generic bridges** (every mod, no per-mod code) | Visit-menu options as talk with the right person; popups said by someone near you; map notices brought by a courier or a person; a mod's quests and events placed at a real spot (hero there, minimap marker, someone tells you); mod-made parties walk at their real size with kit and voice by culture; battle-only mod logic limited to our in-place battles; other mods' rule models keep our weather, fatigue and track lines. | `mod_menus_as_talk`, `mod_popups_as_talk`, mod notices, `mod_places`, mod parties, battle mod gate, `compat_model_reattach` | `Menus/ModMenuTalk`, `Menus/PopupTalk`, `Compat/ModNoticeRules`, `Compat/ModPlaces`, `Compat/ModPartyRules`, `Compat/BattleModGate`, `Compat/ModelReattach` |
| **Integration submods** (one per big mod, inert without it) | Serve as Soldier (duties, pay, the line), Diplomacy (envoys, pacts), Bellum Civile, Fourberie (rumours, witnesses), Living Economy, Custom Spawns + Calradia at War, AI Influence (facts, hails, letters), Retinues, FeastMod, Tournaments XPanded / Arena Overhaul / More Arena Events (heralds). | each its own `compat_*` key | `Compat/<Mod>/` |
| **Rewriter** | Kingdom Politics Expanded, Living Wanderers and Promoted rewritten for 1.5.7 by the separate CalradiaWorldEngine.Compat module, pinned by SHA-256. Kept out of public releases until the licences are checked. | `compat_rewriter` | `CalradiaWorldEngine.Compat/` |

The manifest's `bridges` column says which generic bridges serve each mod by its system (party and bandit mods: mod parties; battle and
combat mods: the battle gate; quests and settlement life: mod places; politics, clans, family, prisoners, companions: notices; economy:
model reattach; map mods: map only). A mod with rows in `ModMenuTalk/mod_menu_talk.tsv` gets `menus_as_talk`. A mod the manifest doesn't know
is still served by the generic bridges, which detect mods by type at run time; the report lists it as "not in the audit".

## Keeping it true

- The audit changes, so the manifest changes. Run `python -I tools/compat/make_compat_manifest.py`. Add `--check` to fail when the file is
  stale.
- A new integration submod adds its id to `SUBMODS` in the script, `KnownSubmods` in `CompatHubRules`, and a case in
  `CompatHub.SubmodActive`.
- xUnit `CompatHubRulesTests`: the shipped manifest has no problems, has no CR, and has more than 300 rows. Every big mod maps to its
  submod. Every menus-as-talk mod has that bridge. Ours is last. The report gives the right level for each kind of mod.

## Risks

- Nothing here has run in the game yet. The 5 start-up checks after the world build are its first proof (`compat_report.txt` from each).
- `ModuleHelper.GetModuleInfo(id).Version`: if it throws for a module, the hub reads no version, so it warns about no version.
- 25 IN mods have no module id (D: was offline at the audit). They match by name only, until the audit reads their SubModule.xml.

Off line for players: `compat_hub=0` (no report; nothing else changes).
