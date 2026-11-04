// Queues the house-prefab stamp job in SAVE mode (saves only prefabs whose tag/behaviour signature changed).
// Run twice: the second run must save 0. For scripts\Run-UnityJob.ps1 -EvalFile.
return Zombera.Editor.HousePrefabStampJob.Queue();
