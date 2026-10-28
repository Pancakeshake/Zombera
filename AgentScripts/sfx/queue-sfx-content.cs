// Queues the SFX v1 content build + [GameManager] prefab wiring as ONE EditorJobQueue job (AGENTS.md §9: the
// copy/import of ~85 clips is real work and must not run inside a tool call). Pass to scripts\Run-UnityJob.ps1 -EvalFile.
// Results: artifacts/jobs/last-job.txt, artifacts/sfx/content-build.txt, artifacts/sfx/prefab-wire.txt.
string error;
var queued = Zombera.Editor.EditorJobQueue.TryBegin("sfx-content", () =>
    Zombera.Editor.EditorJobResult.Success(Zombera.Editor.Audio.SfxSlot.RunAll()), out error);
return queued ? "queued sfx-content" : "refused: " + error;
