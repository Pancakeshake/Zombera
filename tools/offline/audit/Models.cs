namespace SpawnGuardAudit;

public enum SinkClass
{
    Guarded,
    Covered,
    Unguarded,
    Unsure
}

public sealed class SourceFile
{
    public required string FullPath { get; init; }
    public required string RelativePath { get; init; }
    public required string Text { get; init; }
    public required Microsoft.CodeAnalysis.SyntaxTree Tree { get; init; }
    public required bool EditorOnly { get; init; }
    public required bool DevOrTest { get; init; }
    public required bool HasEditorDirective { get; init; }
    public required Dictionary<string, string> Aliases { get; init; }
}

public sealed class MethodUnit
{
    public required string Name { get; init; }
    public required string DeclaringType { get; init; }
    public required string File { get; init; }
    public required int Line { get; init; }
    public required string Kind { get; init; }
    public required string ReturnType { get; init; }
    public required Microsoft.CodeAnalysis.SyntaxNode Declaration { get; init; }
    public required Microsoft.CodeAnalysis.SyntaxNode Body { get; init; }
    public required SourceFile Source { get; init; }
    public MethodUnit? Parent { get; set; }
    public bool EditorOnly => Source.EditorOnly;
    public bool DevOrTest => Source.DevOrTest;
    public bool IsGuardedEntry { get; set; }
    public int Arity { get; set; }
    public Dictionary<string, string> ParameterTypes { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> LocalTypes { get; } = new(StringComparer.Ordinal);
    public List<CallSite> CallSites { get; } = new();
    public string DisplayName => Kind == "lambda" ? "<lambda>" : Name;
    public string StableId => $"{DeclaringType}.{DisplayName}/{Arity}";
    public override string ToString() => $"{DeclaringType}.{DisplayName} ({File}:{Line})";
}

public sealed class CallSite
{
    public required string TargetName { get; init; }
    public required int Arity { get; init; }
    public required MethodUnit? Enclosing { get; init; }
    public required string File { get; init; }
    public required int Line { get; init; }
    public required Microsoft.CodeAnalysis.SyntaxNode Node { get; init; }
    public required bool Guarded { get; init; }
}

public sealed class Sink
{
    public required string SinkName { get; init; }
    public required string Kind { get; init; }
    public required string File { get; init; }
    public required int Line { get; init; }
    public required MethodUnit? Enclosing { get; init; }
    public required string EnclosingMethod { get; init; }
    public required string EnclosingType { get; init; }
    public required string RuntimeClass { get; init; }
    public bool EditorDirectiveNearby { get; init; }
    public required SinkClass Classification { get; set; }
    public string Reason { get; set; } = "";
    public bool NullCascade { get; set; }
    public string CalleeState { get; set; } = "";
    public Microsoft.CodeAnalysis.SyntaxNode Node { get; init; } = null!;
}

public sealed class AuditResult
{
    public required string Root { get; init; }
    public required int FileCount { get; init; }
    public required int UnitCount { get; init; }
    public required List<Sink> Sinks { get; init; }
    public required DateTime GeneratedUtc { get; init; }

    public int Count(SinkClass c) => Sinks.Count(s => s.Classification == c);
}
