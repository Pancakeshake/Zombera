# LiveGate — compile-all on a snapshot of the live Unity tree

Generic offline gate for a diff targeting the **live** Unity project (`-LiveRoot`, default
`A:\Zombera`). It mirrors only what compilation needs, applies the diffs to the mirror, and
compiles every first-party csproj twice (base vs patched), reporting new errors only.

**It never writes into the live tree.** The only git calls against `-LiveRoot` are
`git apply --check` (check-only) and `git apply --directory=<this folder>/mirror/...`, which
writes into this folder's mirror. No Unity, no Editor, no `--index`, no commit.

## Usage

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline\driving\livegate\Run-LiveGate.ps1 `
  -Diffs artifacts\agent-bridge\vehicle-driving\apply\driving-p1p2.diff `
  -NegativeTarget Zombera.Gameplay `
  -NegativeFile Assets/01_Game/03_Characters/Stats/UnitStats.Activities.cs `
  -NegativeFrom "AddExperienceInternal(UnitStatKey.Driving, xp);" `
  -NegativeTo   "AddExperienceInternalX(UnitStatKey.Driving, xp);"
```

Parameters:

| Parameter | Meaning |
|---|---|
| `-LiveRoot` | live Unity project to mirror (default `A:\Zombera`) |
| `-Diffs` | diff paths, applied in order (relative paths resolve from the current dir, then the worktree root) |
| `-NegativeTarget` | assembly name that must gain errors (control) |
| `-NegativeFile` | repo-relative file in a diff that carries the replacement |
| `-NegativeFrom` / `-NegativeTo` | replacement that must ADD at least one error to the target |

## Checks (one line each)

1. `apply-check <diff>` (one per diff) and `apply-check all` — `git -C <LiveRoot> apply --check`.
2. `compile-all` — base (live snapshot) vs patched (snapshot + diffs) for every first-party
   csproj (`Zombera.*` + `Assembly-CSharp`, `-Editor`, `.Player`), in project-reference order,
   against a private `Library\ScriptAssemblies` snapshot. 0 new errors; prints per-project
   OK/FAIL and `N/N projects, M new errors`.
3. `negative-control` — the replacement in the patched mirror adds >= 1 error to the target
   assembly (compared with the same patched target, patched dependencies).
4. `lint-lines` — every `.cs` touched by the diffs is < 500 lines in the patched mirror.
5. `new-assemblies` — every asmdef the diffs ADD (e.g. `Zombera.Tests.Driving`) is compiled
   from its asmdef using the borrowed `Zombera.Tests.Skills.csproj` template, and is included
   in the compile-all totals.

## Layout (all git-ignored except this file, the scripts and `.gitignore`)

```
livegate/
  Run-LiveGate.ps1        runner + checks
  LiveGate.Common.ps1     guardrails, project inventory, mirror, extras
  LiveGate.Build.ps1      generated csproj, dotnet build, error multisets
  mirror/base             live snapshot (.cs/.asmdef/.asmref/.rsp/.csproj only)
  mirror/patched          base + diffs
  mirror/negative         patched + the negative-control break
  mirror/dll-snapshot     private copy of Library\ScriptAssemblies
  mirror/gen, mirror/build  generated projects and their outputs
  out/                    gate.log and per-check logs
```

Exit 0 only when every check passes.
