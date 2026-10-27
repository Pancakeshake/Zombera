using System.Text.Json;

namespace SpawnGuardAudit;

internal static class Program
{
    private static int Main(string[] args)
    {
        var root = Argument(args, "--root") ?? Directory.GetCurrentDirectory();
        var label = Argument(args, "--label") ?? "live";
        var jsonPath = Argument(args, "--json");
        if (!Directory.Exists(Path.Combine(root, "Assets")))
        {
            Console.Error.WriteLine($"error: no Assets folder under '{root}'");
            return 2;
        }

        var corpus = SyntaxCorpus.Load(root);
        var result = Audit.Run(corpus, root);

        PrintSummary(result, label);
        PrintRows(result);
        PrintNullCascades(result);

        if (jsonPath != null)
        {
            var dto = new
            {
                root = result.Root,
                label,
                generatedUtc = result.GeneratedUtc.ToString("O"),
                files = result.FileCount,
                units = result.UnitCount,
                counts = new
                {
                    guarded = result.Count(SinkClass.Guarded),
                    covered = result.Count(SinkClass.Covered),
                    unguarded = result.Count(SinkClass.Unguarded),
                    unsure = result.Count(SinkClass.Unsure),
                    sinks = result.Sinks.Count
                },
                sinks = result.Sinks.Select(s => new
                {
                    sink = s.SinkName,
                    kind = s.Kind,
                    file = s.File,
                    line = s.Line,
                    method = s.EnclosingMethod,
                    type = s.EnclosingType,
                    runtime = s.RuntimeClass,
                    classification = s.Classification.ToString().ToUpperInvariant(),
                    reason = s.Reason,
                    nullCascade = s.NullCascade,
                    callee = s.CalleeState,
                    editorDirectiveNearby = s.EditorDirectiveNearby
                })
            };

            File.WriteAllText(jsonPath,
                JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"json: {jsonPath}");
        }

        return 0;
    }

    private static void PrintSummary(AuditResult result, string label)
    {
        Console.WriteLine($"== SpawnGuardAudit {label} ==");
        Console.WriteLine($"root={result.Root}");
        Console.WriteLine($"files={result.FileCount} units={result.UnitCount} sinks={result.Sinks.Count}");
        Console.WriteLine($"GUARDED={result.Count(SinkClass.Guarded)} COVERED={result.Count(SinkClass.Covered)} " +
                          $"UNGUARDED={result.Count(SinkClass.Unguarded)} UNSURE={result.Count(SinkClass.Unsure)}");
    }

    private static void PrintRows(AuditResult result)
    {
        Console.WriteLine();
        Console.WriteLine("sink | file:line | enclosing method | class | runtime/editor/dev | reason");
        foreach (var sink in result.Sinks
                     .Where(s => s.Classification is SinkClass.Unguarded or SinkClass.Unsure)
                     .OrderBy(s => s.RuntimeClass == "runtime" ? 0 : 1)
                     .ThenBy(s => s.File, StringComparer.Ordinal)
                     .ThenBy(s => s.Line))
        {
            var cls = sink.Classification.ToString().ToUpperInvariant();
            var cascade = sink.NullCascade ? " [NULL-CASCADE]" : "";
            Console.WriteLine(
                $"{sink.SinkName}{cascade} | {sink.File}:{sink.Line} | {sink.EnclosingMethod} | " +
                $"{sink.EnclosingType} | {sink.RuntimeClass} | {cls}: {sink.Reason}");
        }
    }

    private static void PrintNullCascades(AuditResult result)
    {
        Console.WriteLine();
        Console.WriteLine("null-cascade Instantiate sinks:");
        foreach (var sink in result.Sinks.Where(s => s.NullCascade)
                     .OrderBy(s => s.File, StringComparer.Ordinal).ThenBy(s => s.Line))
        {
            Console.WriteLine(
                $"{sink.File}:{sink.Line} {sink.EnclosingType}.{sink.EnclosingMethod} " +
                $"=> {sink.Classification.ToString().ToUpperInvariant()}");
        }
    }

    private static string? Argument(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (args[i] == name)
                return args[i + 1];
        return null;
    }
}
