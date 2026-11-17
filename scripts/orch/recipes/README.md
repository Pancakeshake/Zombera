# Orch job recipes

The single fixed recipe catalogue for `scripts/orch/Invoke-OrchRecipe.ps1`. It is declarative:
`catalog.json` has no executable, script, argument or code field. Each allowlisted operation maps
to fixed argv in code (`OrchRecipeCatalog.ps1` and the add-only `OrchRecipeOps.ps1`), parameters are
bounded, and unknown recipes, keys or fields fail. `List`/`Plan` start no process; `Run` is gated
on the current slot holder.

## Commands

```powershell
# List: no process, no editor, no booking.
powershell -File scripts\orch\Invoke-OrchRecipe.ps1 List -LabRoot $lab

# Plan is the default whenever -Recipe is supplied. No process is started.
powershell -File scripts\orch\Invoke-OrchRecipe.ps1 Plan -LabRoot $lab -Recipe unity.status
powershell -File scripts\orch\Invoke-OrchRecipe.ps1 Plan -LabRoot $lab -Recipe blender.fbx-audit `
  -InputDir $lab\test-state\my-fbx

# Run is explicit and gated.
powershell -File scripts\orch\Invoke-OrchRecipe.ps1 Run -LabRoot $lab -Recipe unity.status `
  -Slot <current-editor-holder>
powershell -File scripts\orch\Invoke-OrchRecipe.ps1 Run -LabRoot $lab -Recipe blender.startup-ping `
  -Slot <current-blender-holder>
```

Parameterised recipes (`unity.editmode-tests`, the screenshots, `tool.image-diff`) are invoked by the
chain runner or by calling the public functions with the resolved parameter dictionary. Parameters are
still validated by the catalogue bounds before any process starts.

## Recipes

| id | What runs | Validation / output |
|---|---|---|
| `unity.editor-version` | `unity command eval "return UnityEngine.Application.unityVersion;" --project-path A:\Zombera` | plausible version |
| `unity.harness-status` | `unity command zombera_playtest_status --project-path A:\Zombera` | required boolean `key=value` fields |
| `unity.harness-selfcheck` | `unity command zombera_playtest_selfcheck --project-path A:\Zombera` | one `SelfCheck failures=0` marker + fresh known artifact |
| `blender.fbx-audit` | Blender 5.1 headless audit adapter | structured JSON: verts, bones, weights, binding, UV, base colour |
| `unity.status` | `unity status --project-path A:\Zombera` | project path, plausible editor version, and `state=ready` when reported |
| `unity.eval-ping` | `unity command eval "return 1;"` | result is exactly `1` |
| `unity.editor-state` | one-line `eval` | `isCompiling`/`isPlaying`/`isPaused` + `dirtyOpenScenes` key=value |
| `unity.compile-check` | `run_script --file recipes\unity\RecipeNoop.cs --dry_run true` | no diagnostics, no `error/warning CS` lines |
| `unity.console-delta` | `command console ... --since <persisted cursor>` | errors/warnings counts + lines in `console-delta.json`/`.txt` |
| `unity.editmode-tests` | `command run_tests --timeout <limits.timeoutSeconds> -- --mode editor --filter <bounded>` | `passed`/`failed`/`skipped` in `editmode-tests.json`; `ClearForTests` before and after |
| `unity.dev-build` | queue `Zombera.Editor.Build.DevelopmentBuild.Queue()`, wait on `artifacts\jobs\last-job.txt` by filesystem poll | `dev-build.json`; build report, pipeline-server line and errors-vs-previous checked |
| `unity.playtest-baseline` | scene check, `zombera_playtest_arm -- --mode baseline`, then `Wait-PlayTestRun.ps1` | `playtest.json`; outcome, join time, frame rate and main-thread counters |
| `world.offline-lab` | mirror three source trees, `Build-Offline.ps1 -SourceRoot`, stage four DLLs, `Run-Tests.ps1 -SkipCompile` | `offline-lab.json`, `compile.txt`, `tests.txt`; compile errors, all four DLLs and TRX counts |
| `tool.player-drive` | launch `artifacts\build\player` via explorer, then `command runtime_status`, `eval` game state and `quit` over the runtime server | `player-drive.json`, `commands.txt`; pid, path and start time verified before any stop |
| `unity.screenshot-camera` | `run_script` of `recipes\unity\RecipeCameraShot.cs` | PNG in the private run dir; marker, byte count and IHDR dimensions checked |
| `unity.screenshot-sceneview` | same with `RecipeSceneViewShot.cs` | PNG in the run dir; clear `RECIPE_BLOCKED` reason when no active Scene View |
| `blender.startup-ping` | `--background --factory-startup --disable-autoexec --python-expr "import sys; print('RECIPE_OK')"` | exactly one `RECIPE_OK` line |
| `tool.image-diff` | no process; pure `System.Drawing` in `OrchRecipeImageDiff.ps1` | `changedPixelPercent`, `maxDelta`, bbox, red-on-dim `image-diff.png`; size mismatch fails |

`blender.render-preview` is intentionally not added: every existing `scripts/blender/preview_*.py`
takes `--kit`/`--out` and imports FBX files; none accepts a `<file.blend>` to open. Adding one would
have meant inventing a preview script rather than reusing an existing one.

## Gates and parameters

- `List` and `Plan` never start a process and never require a booking.
- Run Unity recipes only with the current `kind=editor` holder; `bridge-launch` and `editor` holds
  refuse. Run Blender recipes only with the current `kind=blender` holder. A refusal is exit **6**.
- `tool.image-diff` needs no slot and starts no process; it reads only PNGs inside the lab and writes
  only inside the recipe run directory.
- `tool.player-drive` needs no slot; it stops only the pid it launched and verified.
- `unity.editmode-tests.filter` is required and must match `^[A-Za-z0-9_.]{1,120}$`.
- `unity.dev-build` needs the editor holder; a `last-job.txt` with `running=true` blocks with exit **6** (`job-running`), and `REFUSED:` from the queue blocks with `queue-refused`.
- `unity.playtest-baseline` needs the editor holder and the active scene must be exactly `Boot`; otherwise it fails `scene-not-boot` before any arm.
- `world.offline-lab` needs no slot; it mirrors into the fixed offline-world tree, refuses a tree under `A:\Zombera`, and fails `dll-missing` when any of the four DLLs is absent.
- `world.offline-lab` runs must not overlap: they share the fixed offline-world tree and its Run-Tests output folders, so run one at a time.
- Screenshot `width`/`height` are bounded 64..2048; a named camera is bounded and optional. Any
  `output` must be an absolute `.png` inside the private run directory; `A:\Zombera\Assets` is refused.
- A test-state store is fail-closed: it requires an explicit `-TestExecutorPath` inside the same
  lab test-state, and that path is used for every process recipe kind.

## Outputs and timing

Each Run gets a new UUID directory under `<LabRoot>\artifacts\orch-recipes\<uuid>\` containing
`plan.json`, `result.json`, `stdout.txt`, `stderr.txt` and `streams.json`. Recipes declare their extra
run-directory outputs in `catalog.json` (`outputs`); validation writes and checks those files.
`result.json` records start/end, durations, process exit, status (`planned` / `blocked` / `failed` /
`passed` / `timed-out`), checks, gate rule and absolute artifact locations. It never claims MCP
tokens, costs or timings.

The `.cs` files under `recipes\unity\` are compiled in memory by `run_script` and live outside
`Assets/` on purpose. They never call `AssetDatabase`, never call `EditorSceneManager.Save*` and never
enter play mode. Screenshots create only a temporary RenderTexture/Texture2D and destroy both.

## Limitations

- Fake-only tests cover argv, gates, validation, output paths and the image diff. No real Unity or
  Blender run is evidence from this suite.
- `unity.console-delta` reads from a persisted cursor; the first run without one starts at `0` and can
  return retained history.
- `unity.status` is an observation, not proof that the editor is usable for work.
