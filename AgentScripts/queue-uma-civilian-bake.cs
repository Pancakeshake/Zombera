// Queues the UMA civilian bake (Zombera.Editor.UmaCivilianBaker) as an EditorJobQueue job.
// Passed to scripts\Run-UnityJob.ps1 -EvalFile, which is how a string-literal-free expression reaches
// the CLI. The bake MUST be a queued job, not a tool call: measured, the synchronous version exceeded
// the pipeline server's 30 s main-thread limit (PNG-encoding three 2048x2048 atlas channels).
return Zombera.Editor.UmaCivilianBaker.QueueBake();
