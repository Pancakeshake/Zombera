// Queue the in-scene verification of the arch kit AND a PNG capture of it.
//
// Passes capture: true, so the capture runs as the SECOND STEP OF THE SAME JOB.
// That is not a style choice. The obvious alternative - queue the assembly, then wait
// for the job's status file and capture in a separate call - deadlocks: EditorJobQueue
// drains on EditorApplication.update, so a caller blocking the main thread to wait for
// the queue has stopped the thing it is waiting for.
//
// Same eval_file rationale as the other AgentScripts entries: a file path carries no
// spaces or quotes, so it survives the CLI's argument parser, and it lives outside
// Assets/ so it does not trigger a recompile.
//
// The type is asked for on Zombera.Editor directly rather than by scanning every
// loaded assembly - scanning forced GetTypes() across the Editor's whole set and was
// itself killed at the pipeline's 5 second main-thread budget.

var asm = System.AppDomain.CurrentDomain.GetAssemblies()
    .FirstOrDefault(a => a.GetName().Name == "Zombera.Editor");
if (asm == null) return "MISSING assembly Zombera.Editor";

var t = asm.GetType("Zombera.Editor.ArchKitImporter");
if (t == null) return "MISSING type ArchKitImporter - run `unity recompile` first";

var m = t.GetMethod("QueueSceneVerify", System.Reflection.BindingFlags.Public
    | System.Reflection.BindingFlags.Static);
if (m == null) return "MISSING ArchKitImporter.QueueSceneVerify()";

return (string)m.Invoke(null, new object[] { true });
