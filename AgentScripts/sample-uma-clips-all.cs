// Queues sampling of the full 12-clip group (UmaClipSampler.DefaultClips) as one EditorJobQueue job.
// Passed to scripts\Run-UnityJob.ps1 -EvalFile; kept outside Assets/ so it compiles in memory only.
return Zombera.Editor.Anim.UmaClipSampler.QueueDefault();
