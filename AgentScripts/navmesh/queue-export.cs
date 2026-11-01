// Queues the navmesh-export probe: the live streamed NavMesh as ZNM2 (navmesh.bin + export.json), for the
// offline pathing work. Play mode only - run it after arm-leaveinplay.cs has settled the streamed tiles.
// Passed to scripts\Run-UnityJob.ps1 -EvalFile, which is how a string literal reaches the C# compiler intact.
// Read artifacts/probes/navmesh-export.txt and artifacts/offline-world/navmesh/seed-<seed>/cache-v<N>/ after.
return Zombera.Editor.WorldProbeRunner.QueueProbe("navmesh-export");
