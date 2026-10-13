// Queues the URP Ambient Occlusion setup job: adds a ScreenSpaceAmbientOcclusion renderer feature to
// every project-owned UniversalRendererData asset that lacks one, then saves.
// Passed to scripts\Run-UnityJob.ps1 -EvalFile. Keep this file OUTSIDE Assets/ (AGENTS.md section 8
// rule 2) so it does not trigger a project recompile.
return Zombera.Editor.AmbientOcclusionSetupTool.Queue();
