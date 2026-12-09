# Other authors' mods: final load order and launch batches

Generated 2026-12-06 by `tools/modcompat/order3.py` from the installed set (the user's "install the newest copies of all
mods", 12-05) and `tools/design/MOD_AUDIT.md`. Background and every verdict: MOD_AUDIT.md §1, §6 and §9. Rule winners:
`tools/design/MOD_RULES.md`.

| File | What it is |
|---|---|
| `final_order.tsv` | all 311 modules in the order they must load: `pos`, module id, folder, batch, its place in the audit order, and `held` (why it is out of the batches for now) |
| `batch1.txt` .. `batch5.txt` | one `-ExtraModules` line each. Batch N holds batches 1..N, in final order, without the game's own modules, the held ones, and the ones to leave off |
| `clashes.tsv` | the 83 rule methods where two mods both end the call (neither calls down), so only the later one counts |

**Build CalradiaWorldEngine.Compat first.** Every batch carries it right after the `Bannerlord.*` libraries. It rewrites
Living Wanderers, Kingdom Politics Expanded and Promoted for 1.5.7 as they load (MOD_AUDIT.md §9; `CalradiaWorldEngine.Compat/README.md`).
Without it installed, the launcher drops the id and those three fail as before. Install it with
`dotnet build CalradiaWorldEngine.Compat -c Release` (not beside a running game).

**Using a batch with the runner** (our module is added last by the runner, `Bannerlord.*` libraries first):

```powershell
powershell -File tools/run_autotest.ps1 -Naval -Module CalradiaWorldEngineMiniHy -ExtraModules (Get-Content tools/mods/batch1.txt -Raw).Trim()
```

Try them in order, 1 to 5. After each: start a new campaign, play to the end of the first day, then save and load. If a batch
fails, halve the newly added part until one module is left. Mark that one in MOD_AUDIT.md, add it to `HELD` or `OFF` in
`order3.py`, then rerun:

```powershell
python -I tools/modcompat/order3.py "<game>/Modules" tools/design/MOD_AUDIT.md <all_dlls.tsv> <scan.tsv> tools/mods
```

(`all_dlls.tsv` comes from `list_mod_dlls.py`, and the scan from `modscan`. Both read the Modules folder and run nothing from it.)

**Installed but not in any batch.** Leave these off in the launcher:
- `BellumCivile.NavalDLCPatch` (the old standalone module): Bellum 1.5.5 ships and loads its own copy.
- `MBFastDialogue`: an alternative. It swaps the encounter menu that our world's hooks key on.
- The 5 held modules (`held` column): Fourberie 1.4.5.1 and FourberieNaval, Jack of All Trades, Workshops Advanced and Take
  Hideouts. Each breaks at load or start-up on 1.5.7. Fourberie needs the v1.5.7.2 download; the rest need an author update.
- Every mod marked skip or alternative in MOD_AUDIT.md.
- Arena Overhaul Redux, Choose Your Troops, Chivalric Combat Sounds, Useful Skips and Restart (Plus): each lost a `bool`-prefix
  fight (MOD_AUDIT.md §9) and is not in `final_order.tsv` at all.
