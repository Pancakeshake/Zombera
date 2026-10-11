// Queue the arch kit import through the Editor job queue.
//
// WHY A FILE AND NOT `eval`: eval's code argument is split on spaces by the CLI's
// argument parser, so any expression longer than a couple of tokens arrives as
// separate positional values ("eval takes 2 positional values but got 7"). A file
// path has neither spaces nor quotes, so eval_file sidesteps the problem entirely.
//
// OUTSIDE Assets/ ON PURPOSE: a file under Assets/ is imported as project source and
// triggers a real domain reload, which is the cost this route exists to avoid.
//
// WHY IT ASKS THE EDITOR ASSEMBLY DIRECTLY. The first version scanned every type in
// every loaded assembly with GetTypes() to find the importer by name, and the
// pipeline server killed the call: "Main thread operation timed out after 5000ms".
// Assemblies().GetTypes() forces reflection over every type in the Editor's whole
// loaded set, which is far too much work to do on the main thread inside a 5 second
// budget. The importer lives in Zombera.Editor, so that one assembly is asked.
//
// The job queue is the project's own rule for anything long-running - importing
// inside a direct tool call is what AGENTS.md forbids, because a slow call is
// re-queued and re-executed by the client.

var asm = System.AppDomain.CurrentDomain.GetAssemblies()
    .FirstOrDefault(a => a.GetName().Name == "Zombera.Editor");

if (asm == null)
    return "MISSING assembly Zombera.Editor";

var t = asm.GetType("Zombera.Editor.ArchKitImporter");
if (t == null)
    return "MISSING type Zombera.Editor.ArchKitImporter - run `unity recompile` first";

var queue = t.GetMethod("Queue", System.Reflection.BindingFlags.Public
    | System.Reflection.BindingFlags.Static);
if (queue == null)
    return "MISSING ArchKitImporter.Queue()";

return (string)queue.Invoke(null, null);
