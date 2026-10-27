using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace SpawnGuardAudit;

public static class Audit
{
    private static readonly HashSet<string> SinkNames = new(StringComparer.Ordinal)
    {
        "SpawnZombie",
        "SpawnZombieWave",
        "SpawnZombieHorde",
        "SpawnForRegion",
        "SpawnZombieOfType",
        "TrySpawnValidationZombieNearPlayer",
        "PrewarmPoolStep"
    };

    private sealed class PendingSink
    {
        public required InvocationExpressionSyntax Invocation { get; init; }
        public required string Name { get; init; }
        public required string Kind { get; init; }
        public required MethodUnit? Unit { get; init; }
    }

    public static AuditResult Run(SyntaxCorpus corpus, string root)
    {
        foreach (var unit in corpus.Units) unit.IsGuardedEntry = GuardRules.IsGuardedEntry(unit);

        var pending = new List<PendingSink>();
        foreach (var file in corpus.Files)
        {
            foreach (var invocation in file.Tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var name = SyntaxCorpus.InvocationName(invocation);
                if (name == null) continue;

                var unit = FindUnit(corpus, invocation);
                var site = MakeCallSite(corpus, invocation, name, unit);
                var resolution = corpus.ResolveTarget(invocation, unit);
                if (resolution.IsResolved) resolution.Candidates[0].CallSites.Add(site);
                else if (resolution.IsAmbiguous) corpus.AmbiguousCallSites.Add(site);

                if (SinkNames.Contains(name))
                {
                    if (name == "SpawnForRegion" && IsSurvivorForRegion(corpus, invocation, unit, resolution))
                        continue;

                    pending.Add(new PendingSink
                    {
                        Invocation = invocation,
                        Name = name,
                        Kind = "call",
                        Unit = unit
                    });
                }
                else if (name == "Instantiate" && IsZombieInstantiate(corpus, invocation, unit))
                {
                    pending.Add(new PendingSink
                    {
                        Invocation = invocation,
                        Name = "Instantiate",
                        Kind = "instantiate",
                        Unit = unit
                    });
                }
                else if (name == "AddComponent" && IsZombieAddComponent(invocation))
                {
                    pending.Add(new PendingSink
                    {
                        Invocation = invocation,
                        Name = "AddComponent<ZombieController>",
                        Kind = "call",
                        Unit = unit
                    });
                }
            }
        }

        var sinks = pending.Select(p => Classify(corpus, p)).ToList();
        return new AuditResult
        {
            Root = root,
            FileCount = corpus.Files.Count,
            UnitCount = corpus.Units.Count,
            Sinks = sinks,
            GeneratedUtc = DateTime.UtcNow
        };
    }

    private static CallSite MakeCallSite(SyntaxCorpus corpus, InvocationExpressionSyntax invocation, string name,
        MethodUnit? unit)
    {
        var guarded = GuardRules.IsDominatedByGate(invocation, out _);
        var line = invocation.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        return new CallSite
        {
            TargetName = name,
            Arity = invocation.ArgumentList?.Arguments.Count ?? 0,
            Enclosing = unit,
            File = unit?.File ?? "",
            Line = line,
            Node = invocation,
            Guarded = guarded
        };
    }

    private static bool IsSurvivorForRegion(SyntaxCorpus corpus, InvocationExpressionSyntax invocation,
        MethodUnit? unit, TargetResolution resolution)
    {
        if (resolution.IsResolved &&
            resolution.Candidates[0].DeclaringType.Contains("Survivor", StringComparison.OrdinalIgnoreCase))
            return true;

        if (invocation.Expression is MemberAccessExpressionSyntax access)
        {
            var receiver = access.Expression.ToString();
            if (receiver.Contains("survivor", StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private static bool IsZombieAddComponent(InvocationExpressionSyntax invocation)
    {
        return invocation.Expression.ToString().Contains("ZombieController", StringComparison.Ordinal) &&
               SyntaxCorpus.InvocationName(invocation) == "AddComponent";
    }

    private static bool IsZombieInstantiate(SyntaxCorpus corpus, InvocationExpressionSyntax invocation,
        MethodUnit? unit)
    {
        if (invocation.ArgumentList.Arguments.Any(a =>
                a.ToString().Contains("zombie", StringComparison.OrdinalIgnoreCase)))
            return true;

        var target = InstantiateTarget(invocation);
        if (target.DeclaredType != null && target.DeclaredType.Contains("ZombieController", StringComparison.Ordinal))
            return true;

        if (target.VariableName != null)
        {
            if (target.VariableName.Contains("zombie", StringComparison.OrdinalIgnoreCase)) return true;
            var existing = corpus.TypeOfIdentifier(target.VariableName, unit);
            if (existing != null && existing.Contains("ZombieController", StringComparison.Ordinal)) return true;
        }

        foreach (var argument in invocation.ArgumentList.Arguments)
        {
            if (argument.Expression is not IdentifierNameSyntax identifier) continue;
            var type = corpus.TypeOfIdentifier(identifier.Identifier.Text, unit);
            if (type != null && type.Contains("ZombieController", StringComparison.Ordinal)) return true;
        }

        if (unit?.ReturnType.Contains("ZombieController", StringComparison.Ordinal) == true &&
            invocation.Ancestors().TakeWhile(a => a != unit.Body).OfType<ReturnStatementSyntax>().Any())
            return true;

        return false;
    }

    private static (string? DeclaredType, string? VariableName) InstantiateTarget(InvocationExpressionSyntax invocation)
    {
        SyntaxNode current = invocation;
        while (current.Parent is ParenthesizedExpressionSyntax or ConditionalExpressionSyntax or
               CastExpressionSyntax or BinaryExpressionSyntax)
            current = current.Parent;

        if (current.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator } &&
            declarator.Parent is VariableDeclarationSyntax declaration)
            return (declaration.Type.ToString(), declarator.Identifier.Text);

        if (current.Parent is AssignmentExpressionSyntax assignment &&
            assignment.Right == current &&
            assignment.Left is IdentifierNameSyntax left)
            return (null, left.Identifier.Text);

        return (null, null);
    }

    private static MethodUnit? FindUnit(SyntaxCorpus corpus, SyntaxNode node)
    {
        for (var parent = node.Parent; parent != null; parent = parent.Parent)
            if (corpus.BodyToUnit.TryGetValue(parent, out var unit))
                return unit;
        return null;
    }

    private static Sink Classify(SyntaxCorpus corpus, PendingSink pending)
    {
        var invocation = pending.Invocation;
        var unit = pending.Unit;
        var line = invocation.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        var source = corpus.Files.FirstOrDefault(f =>
            invocation.SyntaxTree == f.Tree);
        var runtimeClass = source?.EditorOnly == true ? "editor"
            : source?.DevOrTest == true ? "dev/test"
            : "runtime";

        var sink = new Sink
        {
            SinkName = pending.Name,
            Kind = pending.Kind,
            File = source?.RelativePath ?? unit?.File ?? "",
            Line = line,
            Enclosing = unit,
            EnclosingMethod = unit?.DisplayName ?? "<field/initializer>",
            EnclosingType = unit?.DeclaringType ?? NearestType(invocation),
            RuntimeClass = runtimeClass,
            Classification = SinkClass.Unsure,
            Reason = "",
            EditorDirectiveNearby = source?.HasEditorDirective == true,
            Node = invocation
        };

        var direct = GuardRules.IsDominatedByGate(invocation, out var detail);
        var nullCascade = pending.Kind == "instantiate" && DetectNullCascade(corpus, pending);
        sink.NullCascade = nullCascade;

        if (direct)
        {
            sink.Classification = SinkClass.Guarded;
            sink.Reason = detail;
            return sink;
        }

        if (nullCascade)
        {
            sink.Classification = SinkClass.Unguarded;
            sink.Reason = "Instantiate on a spawn-returned-null path, not directly gated";
            return sink;
        }

        if (pending.Kind == "call")
        {
            var resolution = corpus.ResolveTarget(invocation, unit);
            sink.CalleeState = resolution.Reason;
            if (resolution.IsAmbiguous)
            {
                sink.Classification = SinkClass.Unsure;
                sink.Reason = resolution.Reason;
                return sink;
            }

            if (resolution.IsResolved && resolution.Candidates[0].IsGuardedEntry)
            {
                sink.Classification = SinkClass.Guarded;
                sink.Reason = $"callee {resolution.Candidates[0].StableId} is a guarded entry";
                return sink;
            }
        }

        ClassifyByCoverage(corpus, sink, unit);
        return sink;
    }

    private static void ClassifyByCoverage(SyntaxCorpus corpus, Sink sink, MethodUnit? unit)
    {
        if (unit == null)
        {
            sink.Classification = SinkClass.Unsure;
            sink.Reason = "no enclosing method unit (field/initializer)";
            return;
        }

        if (unit.Kind != "method")
        {
            sink.Classification = SinkClass.Unguarded;
            sink.Reason = $"{unit.Kind} body has no resolvable call graph";
            return;
        }

        if (unit.CallSites.Count == 0)
        {
            sink.Classification = SinkClass.Unsure;
            sink.Reason = $"no call site of {unit.StableId} in corpus (external / Unity message?)";
            return;
        }

        var ambiguous = corpus.AmbiguousCallSites
            .Where(c => c.TargetName == unit.Name && c.Arity == unit.Arity)
            .ToList();
        if (ambiguous.Count > 0)
        {
            sink.Classification = SinkClass.Unsure;
            sink.Reason = $"{ambiguous.Count} ambiguous caller(s) of '{unit.Name}/{unit.Arity}'";
            return;
        }

        var unguarded = unit.CallSites.Where(c => !c.Guarded).ToList();
        if (unguarded.Count == 0)
        {
            sink.Classification = SinkClass.Covered;
            sink.Reason = $"all {unit.CallSites.Count} caller(s) gated";
            return;
        }

        sink.Classification = SinkClass.Unguarded;
        sink.Reason = $"{unguarded.Count}/{unit.CallSites.Count} caller(s) not gated";
    }

    private static bool DetectNullCascade(SyntaxCorpus corpus, PendingSink pending)
    {
        var unit = pending.Unit;
        if (unit == null) return false;

        var instantiateStart = pending.Invocation.SpanStart;
        var spawns = unit.Body.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.SpanStart < instantiateStart)
            .Where(i => SinkNames.Contains(SyntaxCorpus.InvocationName(i) ?? ""))
            .ToList();
        if (spawns.Count == 0) return false;

        var resultNames = spawns.Select(ResultVariable).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var windowStart = spawns.Max(s => s.Span.End);

        if (resultNames.Count > 0)
        {
            foreach (var binary in unit.Body.DescendantNodes().OfType<BinaryExpressionSyntax>())
            {
                if (binary.SpanStart < windowStart || binary.Span.End > instantiateStart) continue;
                if (!IsNullComparison(binary)) continue;
                if (MentionsName(binary, resultNames)) return true;
            }
        }

        foreach (var pattern in unit.Body.DescendantNodes().OfType<IsPatternExpressionSyntax>())
        {
            if (pattern.SpanStart < windowStart || pattern.Span.End > instantiateStart) continue;
            if (pattern.Pattern is ConstantPatternSyntax { Expression: LiteralExpressionSyntax literal } &&
                literal.IsKind(SyntaxKind.NullLiteralExpression))
                return true;
        }

        return false;
    }

    private static string? ResultVariable(InvocationExpressionSyntax invocation)
    {
        SyntaxNode current = invocation;
        while (current.Parent is ParenthesizedExpressionSyntax or ConditionalExpressionSyntax or
               CastExpressionSyntax)
            current = current.Parent;

        if (current.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator })
            return declarator.Identifier.Text;
        if (current.Parent is AssignmentExpressionSyntax assignment &&
            assignment.Right == current &&
            assignment.Left is IdentifierNameSyntax left)
            return left.Identifier.Text;
        return null;
    }

    private static bool IsNullComparison(BinaryExpressionSyntax binary)
    {
        if (!binary.IsKind(SyntaxKind.EqualsExpression) && !binary.IsKind(SyntaxKind.NotEqualsExpression))
            return false;
        return IsNullLiteral(binary.Left) || IsNullLiteral(binary.Right);
    }

    private static bool IsNullLiteral(ExpressionSyntax expression) =>
        expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.NullLiteralExpression);

    private static bool MentionsName(ExpressionSyntax expression, HashSet<string> names) =>
        expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
            .Any(i => names.Contains(i.Identifier.Text));

    private static string NearestType(SyntaxNode node) =>
        node.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text ?? "";
}
