# Open World Bannerlord

**Unmaintained. Shared as-is, December 2026. Issues and pull requests will not be answered; fork it freely.**

An unofficial mod for Mount & Blade II: Bannerlord (1.5.6 / 1.5.7) with the War Sails DLC that replaces the campaign map
with one seamless, walkable world: you ride out of a town gate and the countryside, villages, roads, rivers, parties
and battles are all around you at full scale, with no map screen in between. Released as 0.1 alpha (2026-11-12) and 0.2
alpha. Not made, endorsed or supported by TaleWorlds.

## What is in here

| Path | What |
|---|---|
| `CalradiaWorldEngine/` | The mod (C#, .NET Framework 4.7.2): Harmony patches, in-memory engine patches (each checks the exact game build first and stays off on any other), and the open-world systems. `src/BattleSettings.cs` + `battle_settings.shipping.txt` list every switch. |
| `CalradiaWorldEngine.AII/` | An optional bridge to AI Influence through its public modding API. |
| `tools/world/` | The Python world builder: makes the seamless world from the game's own campaign map and scenes. |
| `tools/tests/` | xUnit tests that run without the game (`dotnet test tools/tests/CalradiaWorldEngine.Tests`). |
| `tools/run_autotest.ps1`, `tools/explore.ps1` | Unattended game test runs, and the play launcher. |
| `tools/design/`, `NATIVE_FINDINGS.md` | Design docs and notes on the engine. |
| `CLAUDE.md`, `REQUESTS.md` | How the project was run (many parallel AI coding sessions on one machine) and the request log. |

Most of this project was written by Claude (Anthropic's AI) working under the direction of one person.

## Building and playing

You need the game and War Sails, Windows, the .NET SDK, Python 3.11+, and Bannerlord.Harmony.

1. `dotnet build CalradiaWorldEngine/CalradiaWorldEngine.csproj -c Release -p:BannerlordDir="<your game folder>"`.
2. Build a world with `tools/world/` (see the docs there; a whole-map build needs a lot of disk and RAM: 32 GB RAM is
   tight).
3. `tools/explore.ps1 -New -Naval -QuickStart -Start town_V1 -Module <your module folder>`.

Paths in the scripts point at the original developer's machine (`C:\Users\...`); change them to yours.

## Known issues at the time it stopped

- **Whole-map load never finishes** with the shipped profile: set `season_thin_fast=2` in the module's
  `battle_settings.txt` (the game's own load-time tree thinning is far too slow for 3.6 M trees; ours is used instead).
- The whole map uses ~26 GB of RAM; a small native leak (~35 MB per 6 km lap) was left unfixed.
- Starting a game with more than ~210 other mods fails: the game's command line gets too long.
- `CalradiaWorldEngine/AssetPackages/pack0.tpac` (the packed assets: new animation clips, building and rock models,
  and Artem's animals) is not included, because part of it is other people's work; the clips and models that use it
  will be missing until it is rebuilt from the Modding Kit editor. Persistent Bannerlord's siege-works layouts
  (`companion/CalradiaWorldEnginePB`) are also left out: they were used with their authors' permission and are not ours
  to relicense.

## Credits

See `tools/package/alpha/CREDITS.txt`: TaleWorlds (the game), Artem (animals, used with permission, not included),
FrannCC (Nuntius letters idea), the Persistent Bannerlord team, Bloc (ProceduralScenes idea), BUTR / Harmony, VoxCPM2
and Rhubarb Lip Sync (synthetic voices; no real person's voice was recorded or cloned).

## Licence

MIT for this project's own work; see `LICENSE` for its scope.

The MIT licence covers this project's own code, tools, data and documents only: not Bannerlord, War Sails or anything of
TaleWorlds', and not the works of the other mod authors named in the credits (their files are not included).
