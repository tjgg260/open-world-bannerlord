# S6 things to do: the prepared runs (2026-10-22)

Branch claude/s6-things-to-do-ad9c1b = main 023e774 + claude/alive-roadside (436a4ed) + claude/alive-wave2 (67f9486).
Compile-checked with `-p:ModuleName=CalradiaWorldEngineS6` into a scratch dir (0 errors). Nothing has run in game yet.

Every feature stays off by default: the play: tests switch their own battle_settings key on with
`BattleSettings.Override` and back off at the end, so no run file is needed for switches.

Command shape (one game at a time, only with the coordinator's slot; each run is under 15 minutes):

```
powershell -ExecutionPolicy Bypass -File <main checkout>\tools\run_autotest.ps1 -Mode "livingnew town_EN1 1 <features>" -Naval -Module CalradiaWorldEngineS6 -Project "<this worktree>\CalradiaWorldEngine\CalradiaWorldEngine.csproj" -RunFiles "crash_probe.txt=1" -TimeoutSeconds 900
```

| # | Feature | `<features>` | Switch (battle_settings) | Test file | State |
|---|---|---|---|---|---|
| 1 | Roadside happenings, native incidents on the road | `play:roadside,incidents` | alive_encounters (0/1/2), alive_incidents | Tests/AutoTestAliveRoadside.cs, AutoTestAlive.cs | merged; standalone run passed on 6bae5b1 |
| 2 | Jobs, notice boards, brawls, discoverable places | `play:jobs,brawl,discover` | alive_jobs, alive_places | Tests/AutoTestAlive2.cs | merged; never run |
| 3 | Fishing and "Send men fishing" | `play:fishing` | alive_fishing | AutoTestAliveRoadside.cs | merged with 1 |
| 4 | Tavern music and native board games (already wired in Alive/TavernLife.cs, scoped to the pocket's entities) | `play:tavern` | alive_tavern | AutoTestAliveRoadside.cs | merged with 1 |
| 5 | Wildlife native tier | `play:wildlife` | wildlife, wildlife_max | Tests/AutoTestWildlife.cs | on main, off |
| 6 | Hideouts occupied by the campaign | `play:hideout,hideoutorders,hideoutboss` | hideouts (on by default) | Hideouts/AutoTestHideout.cs | on main |
| 7 | Festival contests, market and feast days | `play:contests,festival` | alive_contests | AutoTestAlive2.cs, AutoTestPlay Festival | contests merged with 2 |

Suggested bundles (each under 15 minutes): A = 1, B = 2, C = 3 + 4, D = 5, E = 6, F = 7.
