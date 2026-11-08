# Never Save Scene

Moved verbatim from `AGENTS.md` (token trim proposal, 2026-11-08). Nothing below was reworded.

#### Never let Unity prompt to save the scene

**This is how tests are made here — do not re-derive it.** The Test Runner will not start while any open scene is dirty, and offers to save it. Every world build leaves `World_Gen.unity` dirty, so the prompt appears after every build, and accepting it writes a **~1.7 GB** scene to disk that is fully regenerated anyway. It must never be saved.

The scene does **not** need to be opened, closed or saved. Clear the dirty flag in memory instead:

```csharp
Zombera.Editor.SceneDirtiness.ClearForTests("before river-water tests");  // before the run
Zombera.Editor.SceneDirtiness.ClearForTests("after river-water tests");   // and again in RunFinished
```

**Both ends, or it looks fixed and is not.** The tests dirty the scene they ran in, so clearing only before the run hands the *next* run the same prompt. `ClearForTests` logs one line with the count cleared; `-1` means the internal `EditorSceneManager.ClearSceneDirtiness` API is gone after a Unity upgrade, and then the prompt is unavoidable.

Already wired into `RiverWaterVerificationJob` (the queued suite — see the Machinery table). Any *other* entry point that starts a test run must call it too, before and after. Do not "fix" a dirty-scene refusal by saving, and do not swap in a new scene: swapping unloads the built world the tests are meant to measure.
