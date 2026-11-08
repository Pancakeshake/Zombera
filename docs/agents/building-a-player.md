# Building A Player

Moved verbatim from `AGENTS.md` (token trim proposal, 2026-11-08). Nothing below was reworded.

### Building a player

```powershell
# Queue it (returns immediately; the build runs as an EditorJobQueue job, never inside a tool call).
unity command eval "return Zombera.Editor.Build.DevelopmentBuild.Queue();" --project-path A:\Zombera
# Then wait on the FILESYSTEM: artifacts/jobs/last-job.txt until running=false,
# then read artifacts/build/last-build.txt for result= / buildSeconds= / totalSizeMB=.
```

**Measured 137–212 s and ~5.1 GB, so treat "does it build?" as a routine check, not a ceremony.**
Four things that each cost a build here:

- **The output path is STABLE** (`artifacts/build/player`) and that is load-bearing — Windows Defender
  decides per full executable path, so a new folder per build means a new firewall prompt every time, and
  a stable path keeps the shader cache warm (which is what removes the "discard the first player run after
  a build" hazard). Use `Queue(false)` only when two builds must coexist.
- **Never edit a `.cs` file while a build is running.** Measured: it makes `BuildPlayer` return a default
  summary and the job fails in ~1.5 s with `build result=Unknown` — which reads like a mysterious build
  failure rather than self-inflicted.
- **`BuildOptions.Development` alone is NOT enough for `com.unity.pipeline`.** The package decides whether
  to bake its runtime settings by reading **`EditorUserBuildSettings.development`** — the Build Settings
  *checkbox*. With it off, the package's preprocess early-returns and the player ships with **no runtime
  Pipeline server**, silently: the build succeeds and the only symptom is a descriptor file that never
  appears. `DevelopmentBuild.Run` now sets the flag for you; the build console must show both
  `Pipeline: push-signing key ...` and `Pipeline: Runtime server ENABLED in build.`
- **The build never saves a scene** — it clears dirty flags in memory. Do not "help" by saving.

`totalErrors=` in `last-build.txt` is **not** zero on a healthy build: ~20 pre-existing EasyRoads/UMA
shader errors are expected. Compare the count against the previous build rather than against zero.
