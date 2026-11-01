// Ends the leave-in-play run and drops resident profiler frames, as the Unity queue owner requires before "done".
// Passed to scripts\Run-UnityJob.ps1 -EvalFile.
UnityEditorInternal.ProfilerDriver.ClearAllFrames();
return Zombera.Editor.PlayTest.PlayTestHarness.Abort() + " | profiler frames cleared";
