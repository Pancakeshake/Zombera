// Queue the garage fill import through the Editor job queue.
//
// Same eval_file rationale as the arch kit's trigger: eval splits its code argument on
// spaces, and a file path has neither spaces nor quotes. Outside Assets/ so it does
// not trigger a recompile.
//
// The type is asked for on Zombera.Editor directly rather than by scanning every
// loaded assembly - scanning forces GetTypes() across the Editor's whole set and was
// itself killed at the pipeline's 5 second main-thread budget.

var asm = System.AppDomain.CurrentDomain.GetAssemblies()
    .FirstOrDefault(a => a.GetName().Name == "Zombera.Editor");
if (asm == null) return "MISSING assembly Zombera.Editor";

var t = asm.GetType("Zombera.Editor.GarageKitImporter");
if (t == null) return "MISSING type GarageKitImporter - run `unity recompile` first";

var queue = t.GetMethod("Queue", System.Reflection.BindingFlags.Public
    | System.Reflection.BindingFlags.Static);
if (queue == null) return "MISSING GarageKitImporter.Queue()";

return (string)queue.Invoke(null, null);
