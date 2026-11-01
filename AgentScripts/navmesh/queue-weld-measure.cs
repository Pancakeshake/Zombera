// Queues the navmesh-weld-measure probe (brief 67): runs the live export's weld in measure-only mode,
// so the near-merge distance distribution can size the 0.1% budget. It never throws on the budget and
// writes no bin; the report lands at artifacts/probes/navmesh-weld-measure.txt. Play mode only - run it
// after arm-leaveinplay.cs has settled the streamed tiles.
// Passed to scripts\Run-UnityJob.ps1 -EvalFile, which is how a string literal reaches the C# compiler intact.
return Zombera.Editor.WorldProbeRunner.QueueProbe("navmesh-weld-measure");
