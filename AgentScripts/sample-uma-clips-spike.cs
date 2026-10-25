// Queues the UMA clip sampler for ONE clip (the spike), so the Unity -> JSON -> Blender path can be
// proven before the group is attempted. Passed to scripts\Run-UnityJob.ps1 -EvalFile; kept outside
// Assets/ so it is compiled in memory and triggers no project recompile.
return Zombera.Editor.Anim.UmaClipSampler.QueueSpike();
