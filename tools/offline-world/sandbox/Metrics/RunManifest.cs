// RunManifest.cs — provenance for one run folder, kept beside metrics/summary/timings.
//
// Brief 49 prints SOURCE= (the code tree that was compiled) and BUILD= (the immutable build folder)
// before OUT=, but a caller that keeps only the folder needs the same facts later. They are written to
// run.json and deliberately NOT to summary.json: the frozen seed-1 golden hashes summary.json, so a
// machine-specific path there would change the golden. run.json is an extra file the golden check does
// not compare.
//
// The two values arrive as environment variables from Launcher\Program.cs; a direct product run (no
// launcher) simply records empty strings and still records the inputs root.

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using Zombera.Sandbox.Sim;

namespace Zombera.Sandbox
{
    internal static class RunManifest
    {
        // Must match the names Launcher\Program.cs sets on the child process.
        internal const string SourceVariable = "ZOMBERA_SANDBOX_SOURCE";
        internal const string BuildVariable = "ZOMBERA_SANDBOX_BUILD";

        internal static void Write(SandboxOptions options, string repoRoot)
        {
            if (string.IsNullOrEmpty(options.OutDir)) return;

            var manifest = new Manifest
            {
                SourceRoot = System.Environment.GetEnvironmentVariable(SourceVariable) ?? string.Empty,
                BuildFolder = System.Environment.GetEnvironmentVariable(BuildVariable) ?? string.Empty,
                InputsRoot = repoRoot,
                Seed = options.Seed,
                Days = options.Days
            };
            File.WriteAllText(Path.Combine(options.OutDir, "run.json"),
                JsonSerializer.Serialize(manifest, JsonOptions()) + "\n", new UTF8Encoding(false));
        }

        private static JsonSerializerOptions JsonOptions()
        {
            return new JsonSerializerOptions { WriteIndented = true, IncludeFields = true };
        }

        private sealed class Manifest
        {
            public string SourceRoot;
            public string BuildFolder;
            public string InputsRoot;
            public int Seed;
            public int Days;
        }
    }
}
