// Arms a Boot play test that STAYS in play mode (no profiler capture), so the navmesh-coverage probe can be
// queued against the live streamed NavMesh. 20 s settle lets the post-join bake burst finish.
// Passed to scripts\Run-UnityJob.ps1 -EvalFile. Follow with queue-coverage.cs, then abort.cs.
return Zombera.Editor.PlayTest.PlayTestHarness.Arm("navmesh-region", 20, false, false, false, true);
