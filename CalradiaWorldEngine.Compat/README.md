# CalradiaWorldEngine.Compat

A small module that loads right after the `Bannerlord.*` libraries. As the game loads each allowlisted mod DLL, it hands
the game a version rewritten for Bannerlord 1.5.7. It never writes to the mod's own files.

- **What it fixes:**
  - **Removed calls** go to a shim with the same stack shape (`src/Shims.cs`).
  - **Missing 1.5.7 abstract members** are added as overrides. Each forwards to the model under it (`BaseModel`), or
    returns the default value when there is none.
- **Which mods:** only the DLLs in `Allowlist.Targets` (`src/RewriteRules.cs`), each pinned by file name and SHA-256.
  Today that's Living Wanderers 2.1.15, Kingdom Politics Expanded 1.3.0.0 and Promoted 1.1.7. Other DLLs aren't hashed.
  A listed name with a new hash stands down and loads the original.
- **Cache:** the rewrite is saved as `<name>.cwe157.dll` beside the original, with a `.stamp` of the rules it was made
  with. Stale siblings are deleted.
- **Fail safe:** any failure loads the original and logs one `[CWE compat]` line to the rgl log.
- **Off switch:** `compat_rewriter=0` in `Modules/CalradiaWorldEngine/battle_settings.txt`, or leave this module out of
  the launch list.

## Release gate

This is personal-use interop on the user's own machine. It goes into **no release package** until the relay has checked
each listed mod's licence or permission (tools/design/MOD_AUDIT.md §9).

## Build

```powershell
dotnet build CalradiaWorldEngine.Compat -c Release
```

This installs to `Modules/CalradiaWorldEngine.Compat`. For a scratch build, add `-p:ModuleName=<scratch module>`. Never
build beside a running game.

## Adding a mod

1. Find what breaks with harmonycheck (`--foreign`) or the metadata scan: a removed method, or an abstract member a
   model class lacks.
2. Add a `RewriteTarget` to `Allowlist.Targets` with the DLL name, its SHA-256 and the author. Use a `CallRedirect` with
   the Cecil `FullName` of the old call plus a shim in `Shims.cs`, or an `AbstractForward` with the root model type.
3. Dry run it offline on a copy, then run harmonycheck on the rewrite: no TypeLoad, and no missing ref on a live path.
4. Update the pinned test in `CompatRewriterTests` and the licence log in MOD_AUDIT.md §9.

Tests: `dotnet test tools/tests/CalradiaWorldEngine.Tests` (`CompatRewriterTests`).
