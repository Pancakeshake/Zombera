# Unity CLI + Pipeline — setup record

Installed 2026-10-10 for `A:\Zombera` (Unity **6000.3.10f1**).

The Unity CLI turns a *running* Editor into a local server. Commands round-trip against the
already-loaded Editor in roughly **200–600 ms with no recompile and no domain reload**, which is the
whole point: no batch-mode launch, no asset import cycle, no reload.

## 1. What is installed

| Piece | Detail |
|---|---|
| `unity` binary | `%LOCALAPPDATA%\Unity\bin\unity.exe`, version **1.0.0-beta.13** (win32-x64) |
| PATH | installed into the **user** PATH — open a new terminal, or call the full path |
| Project package | `com.unity.pipeline` **0.8.0-exp.1**, now in `Packages/manifest.json` |
| Resolved to | `Library/PackageCache/com.unity.pipeline@62c08c808737` |
| Server | Editor-side Pipeline server, **port 7800** (auto-starts with the Editor) |

Reinstall / update:

```powershell
irm https://unity.com/install.ps1 | iex     # install or repair
unity self-update --check --format json     # is a newer CLI out?
unity pipeline install --project-path A:\Zombera --force
```

## 2. The one real gotcha on first install

Installing the package while the Editor is **already open** does *not* load it. `unity status`
reports this exactly:

```
STATUS_PIPELINE_LOAD_PENDING
```

The Editor reads `Packages/manifest.json` when it next refreshes, normally when its window regains
focus. **Bringing the Unity window to the foreground is the fix** — no restart, and no save prompt:

```powershell
(New-Object -ComObject WScript.Shell).AppActivate(36712)   # PID of the Zombera Editor
unity status --format json                                 # -> state "ready"
```

Do **not** restart Unity for this. `CityJunctionTest` is routinely dirty, a graceful close raises a
save prompt, and this project has lost a scene to that before.

## 3. Verify the setup

```powershell
unity status --project-path A:\Zombera --format json   # expect state "ready", port 7800
unity list   --project-path A:\Zombera --format json   # 160 built-in tools + the 5 below
unity command eval "return UnityEngine.Application.unityVersion;" --project-path A:\Zombera
```

`unity command` with **no** name prints a tag index, not the command list. Use `unity list` for the
catalog.

## 4. Custom project commands

`Assets/Editor/Pipeline/ZomberaPipelineCommands.cs` — registered and verified end to end:

| Command | Does |
|---|---|
| `zombera_playtest_status` | armed / playing / compiling / jobRunning + last completed run |
| `zombera_playtest_selfcheck` | pure-logic harness checks; never enters play mode |
| `zombera_playtest_arm --mode baseline\|perftrace\|deepcapture` | arms a run (refuses unless the active scene is `Boot`) |
| `zombera_playtest_abort` | ends an armed or leave-in-play run |
| `zombera_job_last` | raw text of `artifacts/jobs/last-job.txt` |

These are thin pass-throughs to `PlayTestHarness` / `EditorJobQueue`; they add no logic and save no
scene. They exist so the documented play-test loop is one CLI call instead of an MCP
`script-execute`.

### Adding another one

Two rules, both easy to get wrong:

1. **Reference `Unity.Pipeline.Attributes`, not `Unity.Pipeline`.** The attributes carry no define
   constraints, so they are inert-but-valid in every build; `Unity.Pipeline` only compiles under
   `UNITY_EDITOR || DEVELOPMENT_BUILD || ENABLE_RUNTIME_PIPELINE`. Added to
   `Assets/Editor/Zombera.Editor.asmdef` references for this file.
2. **The method must be `static`.** Accessibility is irrelevant — a `private static` handler
   registers and runs exactly like a `public` one.

```csharp
using Unity.Pipeline.Commands;

[CliCommand("my_command", "What it does", Tags = new[] { "zombera" })]
public static string MyCommand(
    [CliArg("mode", "baseline | perftrace. Default: baseline.")] string mode = "baseline")
{
    return "result goes in response.result";
}
```

`MainThreadRequired` defaults to `true` — correct for anything touching the scene or assets; set it
`false` only for pure, thread-safe reads. Commands are discovered by `TypeCache` and cached until
the next domain reload, so **a new command appears after the next recompile**:

```powershell
unity recompile --project-path A:\Zombera --timeout 240 --focus
```

Full authoring reference ships with the package:
`Library/PackageCache/com.unity.pipeline@*/Documentation~/creating-commands.md`.

## 5. Driving a built player (runtime server)

No GameObject or component is needed — `RuntimePipelineBootstrap` creates the driver itself at
`BeforeSceneLoad`. Two things must **both** be true:

1. **Project Settings → Pipeline → Runtime → `enableInBuilds`** — off by default for safety. Stored
   in `ProjectSettings/Packages/com.unity.pipeline/RuntimePipelineConfig.json`.
2. **A standalone Development build.** The runtime assemblies carry the define constraint
   `UNITY_EDITOR || ENABLE_PROFILER || ENABLE_RUNTIME_PIPELINE`, and eval/code-reload additionally
   require `DEBUG`.

```powershell
unity command get_runtime_pipeline_settings --project-path A:\Zombera
unity command set_runtime_pipeline_settings --project-path A:\Zombera `
  -- --settings '{"enableInBuilds":true}' --confirm true     # add --dry_run true to preview
```

### The trap that cost this project a build

`DevelopmentBuild` passes `BuildOptions.Development` to `BuildPlayer`, but `com.unity.pipeline`
decides whether to bake its runtime settings by reading **`EditorUserBuildSettings.development`** —
the Build Settings *checkbox* — or its own build command's options, and nothing else. That checkbox
was off here, so the package's preprocess step early-returned and the player shipped with **no
runtime server at all**. It fails silently: the build succeeds, `Unity.Pipeline.dll` is still
packaged, and the only symptom is a descriptor file that never appears.

`DevelopmentBuild.Run` now sets that flag before building (idempotent, logged only when it flips).
Building some other way, set it yourself:

```powershell
unity command eval "UnityEditor.EditorUserBuildSettings.development = true;" --project-path A:\Zombera
```

Confirm the bake from the build's console — both lines must be present:

```
Pipeline: push-signing key GENERATED (fingerprint ...). This build only accepts pushes signed with it.
Pipeline: Runtime server ENABLED in build.
```

### Launch and drive

```powershell
powershell -File scripts\Run-BuiltPlayer.ps1 -BuildDir A:\Zombera\artifacts\build\player -RunSeconds 420
```

On boot the player writes `.unity-pipeline-runtime-port` **beside the executable** and binds the
first free port in **7900–7949**. Target it by **directory** — `--runtime-path` takes the folder that
*contains* the descriptor, not the file itself:

```powershell
unity command runtime_status --runtime-path A:\Zombera\artifacts\build\player
unity command eval "return UnityEngine.Application.unityVersion;" --runtime-path <dir>
unity command quit --runtime-path <dir>          # graceful; descriptor is removed on shutdown
```

Measured against build `20261010-102041`:

```
runtime_status -> IsPlaying=true, LoadedLevelName="World", FrameCount=55,
                  PipelineDriver{IsServerRunning=true, ActualPort=7900, EnableInBuilds=true}
eval           -> "6000.3.10f1A:/Zombera/artifacts/build/player/Zombera_Data"
timeScale 0.25f -> confirmed 0.25 in a separate call -> restored to 1
quit           -> "Application quit scheduled with exit code 0"; process gone; descriptor removed
```

The player exposes **17** commands, not the editor's 160 (`unity list --runtime-path <dir>`):
`eval`, `eval_file`, `reload_file`, `reload_file_editor_interpreter`, `cleanup_codereload`,
`codereload_status`, `runtime_status`, `set_timescale`, `set_target_framerate`, `simulate_key`,
`simulate_pointer`, `log`, `console`, `console_status`, `clear_console`, `report_evals`, `quit`.

`simulate_key` / `simulate_pointer` are the interesting pair: the runtime server can **drive the
running game** with synthetic input, so an agent can play it rather than only inspect it.

`--runtime <pattern>` also works but matches on **process name**, and the build folder also contains
`UnityCrashHandler64.exe` — which matches `Zombera` too and makes the CLI fail `AMBIGUOUS_EDITOR`.
Prefer `--runtime-path`.

**Not yet exercised:** live method reload (`reload_file`) needs a method tagged `[CodeReload]` /
`[MethodReload]` compiled *before* the player starts, so it needs its own build cycle. The receiver
is confirmed up — the player logs `PlayerConnection code-reload receiver ready`.

## 6. Recipes

**Edit → compile → test, without leaving the terminal**

```powershell
unity recompile --project-path A:\Zombera --focus      # triggers, polls, reports errors (exit 6 on failure)
unity command run_tests --project-path A:\Zombera -- --mode editor --filter MyFixture.MyTest
```

**Play mode, proven live before you trust a screenshot.** Entering play mode is setup, not proof —
an unfocused Editor can freeze at frame 1 while `unity status` still says it is playing, and a
screenshot will happily render that frozen frame.

```powershell
unity command editor_play
unity status --until-ready --project-path A:\Zombera
unity command wait_for -- --condition '{"member":"UnityEngine.Time.frameCount","op":"changed"}' --timeout_s 10
unity command capture_game_view -- --source screen --save_path Screenshots/playtest.png
unity command console -- --tail 50 --level error
unity command editor_stop
```

**Bulk work belongs in a file, not in `eval`.** `eval` is for one-liners; for anything longer write a
script *outside* `Assets/` (so the write triggers no import) and run a named static entry point —
in-memory compile, under ~2 s, no domain reload:

```powershell
unity command run_script --file AgentScripts/Build.cs --entry Build.All
unity command run_script --file AgentScripts/Build.cs --dry_run true    # compile-only check
```

## 7. Traps

- **Flags after `--` belong to the package, not the CLI.** `unity command --timeout` takes **seconds** and
  is a **global option — it must appear BEFORE the command name**. Put it after `--` and the CLI does not
  see it, hands it to the package, and the package rejects it: `eval has no parameter --project-path`.
  The package's *own* `eval` flag of the same name takes **milliseconds**, so the two spellings of one
  word mean different units, fenced apart by `--`:

  ```powershell
  unity command run_script --project-path A:\Zombera --file AgentScripts/X.cs --entry X.Run   # right
  unity command run_script --file AgentScripts/X.cs --entry X.Run --project-path A:\Zombera   # WRONG
  unity command eval -- --code '...' --timeout 15000                                          # ms, package flag
  ```
- **Compile errors are fatal to the connection.** A project that boots with C# errors starts in
  **Safe Mode**, where packages do not load at all, so `unity status` / `command` / `list` simply
  cannot connect. `unity pipeline list` names Safe Mode explicitly; fix the errors and restart.
  `scripts\Restart-Unity.ps1 -Status` still works, because it reads the process table and the lockfile
  rather than the pipeline. See §7.1 for the full recovery order.
- **More than one Editor open → always pass `--project-path`.** Without it the CLI targets whichever
  project contains the shell's cwd, and fails `AMBIGUOUS_EDITOR` when that is unclear.
- **`unity command` output is tab-separated, not JSON.** For scripted use add
  `--format json` (`--json`) on the CLI's own commands, or read `artifacts/unity-cli/command-list.json`.
- **A command that hangs may be a modal dialog**, not a dead Editor — `unity command editor_status`
  answers instantly and reports `blocked_by_dialog`.
- **Never edit a `.cs` file while a build is running** (already true for the MCP path; the same
  applies here).

### 7.1 Recovering a project whose script pipeline has gone stale

Measured on 2026-10-10, and the `unity recompile` route does **not** work for any of it. Three failures
compound, and each one produced a *plausible-looking lie* rather than an error:

| Symptom | What is actually true |
|---|---|
| `unity recompile` → `Pipeline command 'recompile' timed out after 30000ms` | The compile **does** run. A domain reload tears down the pipeline's own in-flight request, so the verdict can never be delivered. The CLI flag cannot extend it. |
| `console_status` → `compilationFailed: true`, error counts that do not move | A **stale** snapshot. It kept reporting an error on line 69 of a file that had been 68 lines for several minutes. |
| `Library/ScriptAssemblies/*.dll` timestamps advance | **Misleading.** Two editors were contending for the project, so the DLLs belonged to a different point in time than the loaded domain. |

**The only channel that stayed truthful was `%LOCALAPPDATA%\Unity\Editor\Editor.log`:**

```powershell
Select-String -Path "$env:LOCALAPPDATA\Unity\Editor\Editor.log" -Pattern "error CS" |
  Select-Object -Last 20 | ForEach-Object { $_.Line }
```

To ask the **loaded domain** what it really holds — the check that actually cracked the case — write a
probe outside `Assets/` and run it. DLL timestamps cannot answer this; the domain can:

```csharp
// AgentScripts/ProbeTypes.cs — a type present at a DIFFERENT time than its neighbour is the tell
foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
    { var t = asm.GetType("Zombera.BuildingSystem.BreakableWindow"); ... }
```

```powershell
unity command run_script --project-path A:\Zombera --file AgentScripts/ProbeTypes.cs --entry AgentScripts.ProbeTypes.Run
```

Recovery order, cheapest first:

1. `powershell -File scripts\check-compile.ps1 -Project Zombera.Gameplay` — real Roslyn diagnostics,
   **no Editor needed**. Use it to prove a *leaf* assembly compiles before blaming the pipeline.
   It is **not** valid for an assembly with Zombera dependencies: it adds both
   `Library/ScriptAssemblies/X.dll` and `tmp/compile-X.dll` when both exist and reports hundreds of
   bogus `CS0433: exists in both` errors. Clear `tmp\compile-*` between runs for that reason.
2. Fix what the log says, then force one refresh from inside the editor — this is what finally
   advanced the pipeline after edits stopped being noticed:
   `AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate)` via `run_script`.
3. `powershell -File scripts\Restart-Unity.ps1`. It restarts into **Safe Mode** when C# errors are
   still present, and Safe Mode kills the pipeline entirely — which is correct behaviour, and it does
   surface the real compiler errors in the log where steps 1–2 could not.

### 7.2 Where CLI-only C# scripts live

`AgentScripts/` at the **project root** — a sibling of `Assets/`, *not* under `scripts/`.

```powershell
unity command run_script --file AgentScripts/Build.cs --entry Build.All
unity command run_script --file AgentScripts/Build.cs --dry_run true    # compile-only check
```

A `.cs` file under `Assets/` is imported as project source and triggers a real recompile and domain
reload, which is the exact cost `run_script` exists to avoid. `scripts/` is the other half of the
convention and holds the PowerShell tooling (`check-compile.ps1`, `Restart-Unity.ps1`,
`Wait-PlayTestRun.ps1`), which is not run by `run_script` at all.


## 8. Local artifacts

| Path | What |
|---|---|
| `artifacts/unity-cli/commands.json` | tag index returned by `unity command` |
| `artifacts/unity-cli/command-list.json` | the full 160-tool editor catalog with parameter schemas |
| `artifacts/unity-cli/runtime-command-list.json` | the 17-tool catalog a running Player exposes |
| `artifacts/unity-cli/install.ps1` | the installer as downloaded, for reference |
