// Assemble the 9 m arch run in the active scene from the imported prefabs.
//
// Same eval_file rationale as queue-arch-kit-import.cs: a file path carries no
// spaces or quotes, so it survives the CLI's argument parser, and it lives outside
// Assets/ so it does not trigger a recompile.
//
// QUEUED, NOT RUN INLINE. Assembling the run touches the import pipeline and the
// material upgrader per prefab, and the pipeline server kills a main-thread call that
// overruns its 5000 ms budget - measured twice as "Main thread operation timed out
// after 5000ms". The job queue runs the same work with no request in flight.
//
// The type is asked for on Zombera.Editor directly rather than by scanning every
// loaded assembly - scanning forced GetTypes() across the Editor's whole set and was
// itself killed at the same 5 second budget.

var asm = System.AppDomain.CurrentDomain.GetAssemblies()
    .FirstOrDefault(a => a.GetName().Name == "Zombera.Editor");
if (asm == null) return "MISSING assembly Zombera.Editor";

var t = asm.GetType("Zombera.Editor.ArchKitImporter");
if (t == null) return "MISSING type ArchKitImporter - run `unity recompile` first";

var m = t.GetMethod("QueueSceneVerify", System.Reflection.BindingFlags.Public
    | System.Reflection.BindingFlags.Static);
if (m == null) return "MISSING ArchKitImporter.QueueSceneVerify()";

return (string)m.Invoke(null, null);
