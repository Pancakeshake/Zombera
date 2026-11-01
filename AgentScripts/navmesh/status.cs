// Read-only: harness status plus the streamed NavMesh readiness, to decide when to queue the coverage probe.
var svc = Zombera.World.StreamingNavMeshTileService.ResolveRuntimeAuthority();
var nav = svc == null ? "service=none" : "ready=" + Zombera.World.StreamingNavMeshTileService.RuntimeNavMeshReady + " pending=" + svc.PendingTileBakeCount;
return Zombera.Editor.PlayTest.PlayTestHarness.Status() + " | playing=" + UnityEditor.EditorApplication.isPlaying + " | " + nav;
