// Batch A (zombies): the ONE shared play session for every member's checks. A Boot play test that STAYS in play
// mode (no profiler capture); 20 s settle lets the post-join bake burst finish. Each member's probe only needs a
// joined, leave-in-play world (MeleePlayProbe and ArmStealthPlaySession both arm the same harness call with their
// own labels; labels are not read back by their Start/Run steps).
// Passed to scripts\Run-UnityJob.ps1 -EvalFile. End the run with abort.cs.
return Zombera.Editor.PlayTest.PlayTestHarness.Arm("batchA-zombies", 20, false, false, false, true);
