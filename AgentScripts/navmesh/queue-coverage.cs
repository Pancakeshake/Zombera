// Queues the navmesh-coverage probe: seam bands, the per-tile stale-cache height check, and the coverage maps.
// Passed to scripts\Run-UnityJob.ps1 -EvalFile, which is how a string literal reaches the C# compiler intact.
// See that script's header for why -Eval cannot carry quotes. Read artifacts/probes/navmesh-coverage.txt and
// artifacts/probes/navmesh-coverage/coverage.json afterwards.
return Zombera.Editor.WorldProbeRunner.QueueProbe("navmesh-coverage");
