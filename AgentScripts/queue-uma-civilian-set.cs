// Queues the crowd SET (Zombera.Editor.UmaCivilianBaker.QueueSet) through EditorJobQueue's one-job gate.
// Passed to scripts\Run-UnityJob.ps1 -EvalFile, which is how a string-literal-free expression reaches the CLI.
// The job arms a stepped driver: one seed per EditorApplication.update tick, one line per seed in
// artifacts/uma-civilian/set.txt. Do not queue another civilian bake until that file ends with set-complete.
return Zombera.Editor.UmaCivilianBaker.QueueSet(8, 8, 20260201, 1024);
