// Queues the Stage 0 validation of the vendored UnityMeshSimplifier.
//
// WHY THIS IS A JOB AND NOT AN eval: decimating a 6336-vertex mesh with MaxIterationCount=100 and
// Agressiveness=7 is not a millisecond operation, and eval carries a 5 s main-thread default.
// EditorJobQueue runs on EditorApplication.update with no tool call in flight (AGENTS.md section 9).
//
// WHY IT MUST LIVE IN Zombera.Editor AND NOT IN AgentScripts: run_script compiles its own in-memory
// assembly, which references the project's assemblies but NOT their transitive package references.
// Whinarn.UnityMeshSimplifier.Runtime is only reachable through Zombera.Editor.asmdef, so a script that
// names the type directly fails with CS0246 no matter how the package is installed. Measured.
return Zombera.Editor.CivilianSimplifierStage0.Queue();
