// Dry-run the prop cull-LOD authoring pass: reports what would change and writes nothing.
// Passed to scripts\Run-UnityJob.ps1 -EvalFile so the string literals survive the shell boundary.
Zombera.Editor.PropLodAuthoringTool.Queue(null, true);
return "queued dry run";
