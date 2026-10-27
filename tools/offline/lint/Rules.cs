using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Lint;

internal static class Rules
{
    public const int MaxFileLines = 500;
    public const int MaxCognitive = 15;

    // Names that are LINQ extension methods in System.Linq and practically nowhere else.
    public static readonly HashSet<string> LinqNames = new(StringComparer.Ordinal)
    {
        "Where", "Select", "SelectMany", "ToList", "ToArray", "ToDictionary", "ToLookup", "ToHashSet",
        "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "GroupBy", "Aggregate",
        "Any", "All", "First", "FirstOrDefault", "Single", "SingleOrDefault", "Last", "LastOrDefault",
        "Sum", "Min", "Max", "Average", "Distinct", "Union", "Intersect", "Except", "Skip", "Take",
        "SkipWhile", "TakeWhile", "Zip", "Concat", "OfType", "Cast", "AsEnumerable", "SequenceEqual",
        "ElementAt", "ElementAtOrDefault", "DefaultIfEmpty", "Reverse", "Append", "Prepend"
    };

    // Static utility types whose Max/Min/Any/… members are NOT LINQ.
    public static readonly HashSet<string> NonLinqContainers = new(StringComparer.Ordinal)
    {
        "Mathf", "Math", "Time", "Random", "Debug", "Vector2", "Vector3", "Vector4", "Quaternion",
        "Color", "Color32", "Physics", "Physics2D", "Array", "File", "Path", "Directory", "Convert",
        "Enum", "String", "string", "Input", "Screen", "Resources", "AssetDatabase", "EditorUtility"
    };

    public static readonly HashSet<string> FindNames = new(StringComparer.Ordinal)
    {
        "FindObjectsByType", "FindFirstObjectByType", "FindAnyObjectByType",
        "FindObjectsOfType", "FindFirstObjectOfType", "FindAnyObjectOfType",
        "FindObjectsOfTypeAll", "FindObjectOfType"
    };

    // Unity/BCL value types that are safe to construct in a hot path (no managed heap allocation).
    public static readonly HashSet<string> KnownValueTypes = new(StringComparer.Ordinal)
    {
        "Vector2", "Vector3", "Vector4", "Vector2Int", "Vector3Int", "Quaternion", "Color", "Color32",
        "Rect", "RectInt", "Bounds", "BoundsInt", "Matrix4x4", "Ray", "Ray2D", "Plane", "Pose",
        "LayerMask", "Keyframe", "RangeInt", "SphericalHarmonicsL2", "Collision", "ContactPoint",
        "RaycastHit", "RaycastHit2D", "Touch", "DateTime", "TimeSpan", "Guid", "decimal",
        "KeyValuePair", "Nullable", "Half", "IntPtr", "UIntPtr", "Index", "Range"
    };

    public static readonly HashSet<string> PredefinedValueKeywords = new(StringComparer.Ordinal)
    {
        "int", "uint", "long", "ulong", "short", "ushort", "byte", "sbyte", "float", "double",
        "decimal", "bool", "char", "nint", "nuint"
    };

    public static IEnumerable<Finding> FileLength(string rel, int lines, int headLines, bool existsInHead)
    {
        if (lines < MaxFileLines) yield break;

        bool legacy = existsInHead && headLines >= MaxFileLines;
        yield return new Finding
        {
            Severity = legacy ? "LEGACY" : "BUG",
            Rule = "file-length",
            File = Corpus.Denorm(rel),
            Line = MaxFileLines,
            Symbol = $"{lines} lines",
            Evidence = $"file has {lines} lines; HEAD had {(existsInHead ? headLines.ToString() : "n/a")}",
            Why = legacy
                ? $"already {headLines} lines before this change - pre-existing, not a new violation"
                : "new/changed .cs file must stay below 500 lines"
        };
    }

    public static IEnumerable<Finding> CognitiveComplexity(Corpus corpus, string rel, Func<string, int?> headScore)
    {
        foreach (var node in MethodNodes(corpus.Trees[rel]))
        {
            var name = Cognitive.NameOf(node);
            int score = Cognitive.Score(node, name);
            if (score < MaxCognitive) continue;
            var start = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            int? before = headScore(name);
            bool legacy = before.HasValue && before.Value >= MaxCognitive;
            yield return new Finding
            {
                Severity = legacy ? "LEGACY" : "BUG",
                Rule = "cognitive-complexity",
                File = Corpus.Denorm(rel),
                Line = start,
                Symbol = $"{name} = {score}",
                Evidence = $"HEAD {(before.HasValue ? before.Value.ToString() : "n/a")} -> now {score}: " +
                           Fmt.Evidence(SyntaxNodeLike.From(node)),
                Why = legacy
                    ? $"already at/over {MaxCognitive} before this change - pre-existing, not a new violation"
                    : $"method cognitive complexity {score} must be below {MaxCognitive}"
            };
        }
    }

    public static IEnumerable<SyntaxNode> MethodNodes(SyntaxTree tree)
    {
        foreach (var node in tree.GetRoot().DescendantNodes())
        {
            switch (node)
            {
                case MethodDeclarationSyntax:
                case ConstructorDeclarationSyntax:
                case DestructorDeclarationSyntax:
                case OperatorDeclarationSyntax:
                case ConversionOperatorDeclarationSyntax:
                case LocalFunctionStatementSyntax:
                case AccessorDeclarationSyntax:
                    if (node is AccessorDeclarationSyntax a && a.Body == null && a.ExpressionBody == null) continue;
                    yield return node;
                    break;
            }
        }
    }

    public static bool IsHotMethod(SyntaxNode node)
    {
        string name = node switch
        {
            MethodDeclarationSyntax m => m.Identifier.ValueText,
            LocalFunctionStatementSyntax lf => lf.Identifier.ValueText,
            _ => ""
        };
        if (name.Length == 0) return false;
        if (name is "Update" or "LateUpdate" or "FixedUpdate") return true;
        return name.IndexOf("Tick", StringComparison.Ordinal) >= 0;
    }

    public static int CountHotMethods(Corpus corpus, string rel) =>
        corpus.Trees[rel].GetRoot().DescendantNodes()
            .Count(n => n is MethodDeclarationSyntax or LocalFunctionStatementSyntax && IsHotMethod(n));

    public static IEnumerable<Finding> HotMethodRules(Corpus corpus, string rel)
    {
        var tree = corpus.Trees[rel];
        foreach (var node in tree.GetRoot().DescendantNodes())
        {
            if (node is not (MethodDeclarationSyntax or LocalFunctionStatementSyntax)) continue;
            if (!IsHotMethod(node)) continue;
            string name = node is MethodDeclarationSyntax m ? m.Identifier.ValueText : ((LocalFunctionStatementSyntax)node).Identifier.ValueText;

            foreach (var f in HotChecks(node, corpus, rel, name)) yield return f;
        }
    }

    private static IEnumerable<Finding> HotChecks(SyntaxNode method, Corpus corpus, string rel, string methodName)
    {
        int methodLine = method.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

        foreach (var q in method.DescendantNodes().OfType<QueryExpressionSyntax>())
        {
            yield return Finding("BUG", "linq-in-hot-method", rel, q.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                methodName, Fmt.Evidence(SyntaxNodeLike.From(q)), "LINQ query expression allocates on every call");
        }

        foreach (var inv in method.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var called = inv.Expression switch
            {
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                IdentifierNameSyntax id => id.Identifier.ValueText,
                GenericNameSyntax g => g.Identifier.ValueText,
                _ => ""
            };
            if (called.Length == 0) continue;

            if (LinqNames.Contains(called) && !IsNonLinqCall(inv))
            {
                yield return Finding("BUG", "linq-in-hot-method", rel,
                    inv.GetLocation().GetLineSpan().StartLinePosition.Line + 1, methodName,
                    Fmt.Evidence(SyntaxNodeLike.From(inv)),
                    $"LINQ call '{called}' in a per-frame/per-tick method (syntactic match)");
            }

            if (FindNames.Contains(called))
            {
                yield return Finding("BUG", "scene-find-in-hot-method", rel,
                    inv.GetLocation().GetLineSpan().StartLinePosition.Line + 1, methodName,
                    Fmt.Evidence(SyntaxNodeLike.From(inv)),
                    $"{called} in a per-frame/per-tick method scans the scene");
            }
        }

        foreach (var oc in method.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
        {
            var typeName = SimpleTypeName(oc.Type);
            if (typeName.Length == 0) continue;
            if (IsValueType(typeName, corpus)) continue;
            if (corpus.TypeParameterNames.Contains(typeName)) continue;
            yield return Finding("BUG", "new-ref-in-hot-method", rel,
                oc.GetLocation().GetLineSpan().StartLinePosition.Line + 1, methodName,
                Fmt.Evidence(SyntaxNodeLike.From(oc)),
                $"constructs reference type '{typeName}' in a per-frame/per-tick method (syntactic)");
        }

        foreach (var ac in method.DescendantNodes().OfType<ArrayCreationExpressionSyntax>())
        {
            yield return Finding("BUG", "new-ref-in-hot-method", rel,
                ac.GetLocation().GetLineSpan().StartLinePosition.Line + 1, methodName,
                Fmt.Evidence(SyntaxNodeLike.From(ac)),
                "array allocation in a per-frame/per-tick method");
        }
        foreach (var ac in method.DescendantNodes().OfType<ImplicitArrayCreationExpressionSyntax>())
        {
            yield return Finding("BUG", "new-ref-in-hot-method", rel,
                ac.GetLocation().GetLineSpan().StartLinePosition.Line + 1, methodName,
                Fmt.Evidence(SyntaxNodeLike.From(ac)),
                "array allocation in a per-frame/per-tick method");
        }
        foreach (var an in method.DescendantNodes().OfType<AnonymousObjectCreationExpressionSyntax>())
        {
            yield return Finding("BUG", "new-ref-in-hot-method", rel,
                an.GetLocation().GetLineSpan().StartLinePosition.Line + 1, methodName,
                Fmt.Evidence(SyntaxNodeLike.From(an)),
                "anonymous object allocation in a per-frame/per-tick method");
        }

        foreach (var b in method.DescendantNodes().OfType<BinaryExpressionSyntax>())
        {
            if (!b.IsKind(SyntaxKind.AddExpression)) continue;
            if (!IsStringish(b.Left) && !IsStringish(b.Right)) continue;
            yield return Finding("BUG", "string-concat-in-hot-method", rel,
                b.GetLocation().GetLineSpan().StartLinePosition.Line + 1, methodName,
                Fmt.Evidence(SyntaxNodeLike.From(b)),
                "string concatenation in a per-frame/per-tick method (syntactic: string literal / ToString / interpolation)");
        }
        foreach (var b in method.DescendantNodes().OfType<AssignmentExpressionSyntax>())
        {
            if (!b.IsKind(SyntaxKind.AddAssignmentExpression)) continue;
            if (!IsStringish(b.Right)) continue;
            yield return Finding("BUG", "string-concat-in-hot-method", rel,
                b.GetLocation().GetLineSpan().StartLinePosition.Line + 1, methodName,
                Fmt.Evidence(SyntaxNodeLike.From(b)),
                "string += in a per-frame/per-tick method (syntactic)");
        }

        _ = methodLine;
    }

    private static Finding Finding(string severity, string rule, string rel, int line, string symbol, string evidence, string why) =>
        new() { Severity = severity, Rule = rule, File = Corpus.Denorm(rel), Line = line, Symbol = symbol, Evidence = evidence, Why = why };

    private static bool IsNonLinqCall(InvocationExpressionSyntax inv)
    {
        if (inv.Expression is not MemberAccessExpressionSyntax ma) return false;
        var receiver = ma.Expression.ToString();
        int dot = receiver.IndexOf('.');
        var head = dot >= 0 ? receiver.Substring(0, dot) : receiver;
        return NonLinqContainers.Contains(head);
    }

    private static bool IsStringish(ExpressionSyntax e)
    {
        switch (e)
        {
            case LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.StringLiteralExpression):
            case InterpolatedStringExpressionSyntax:
                return true;
            case InvocationExpressionSyntax inv when inv.Expression is MemberAccessExpressionSyntax ma &&
                                                     ma.Name.Identifier.ValueText == "ToString":
                return true;
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression):
                return IsStringish(b.Left) || IsStringish(b.Right);
            case ParenthesizedExpressionSyntax p:
                return IsStringish(p.Expression);
            default:
                return false;
        }
    }

    public static string SimpleTypeName(TypeSyntax type) => type switch
    {
        IdentifierNameSyntax id => id.Identifier.ValueText,
        GenericNameSyntax g => g.Identifier.ValueText,
        QualifiedNameSyntax q => SimpleTypeName(q.Right),
        AliasQualifiedNameSyntax a => SimpleTypeName(a.Name),
        NullableTypeSyntax n => "Nullable",
        PredefinedTypeSyntax p => p.Keyword.ValueText,
        _ => ""
    };

    public static bool IsValueType(string simpleName, Corpus corpus) =>
        PredefinedValueKeywords.Contains(simpleName) ||
        KnownValueTypes.Contains(simpleName) ||
        corpus.StructNames.Contains(simpleName);

    public static IEnumerable<Finding> PrivateFieldNames(Corpus corpus, string rel,
        Func<TypeInfo, string, bool> existedInHead)
    {
        var norm = Corpus.Norm(rel);
        foreach (var type in corpus.TypesDeclaredIn(new[] { rel }))
        {
            foreach (var field in type.Fields)
            {
                if (!field.Private) continue;
                if (!string.Equals(Corpus.Norm(field.File), norm, StringComparison.OrdinalIgnoreCase)) continue;
                if (IsCamel(field.Name)) continue;
                if (field.IsConst) continue; // compile-time constant, PascalCase by .NET convention
                bool legacy = existedInHead(type, field.Name);
                yield return new Finding
                {
                    Severity = legacy ? "LEGACY" : field.StaticReadOnly ? "NOTE" : "BUG",
                    Rule = "private-field-naming",
                    File = Corpus.Denorm(rel),
                    Line = field.Line,
                    Symbol = $"{type.Name}.{field.Name}",
                    Evidence = $"private field '{field.Name}'",
                    Why = field.StaticReadOnly
                        ? "private static readonly, used as a constant - strict reading of AGENTS.md says _camelCase; constant-like naming is the repo-wide convention"
                        : "private fields must be _camelCase"
                };
            }
        }
    }

    private static bool IsCamel(string name)
    {
        if (name.Length < 2 || name[0] != '_') return false;
        if (!char.IsLower(name[1])) return false;
        foreach (var c in name)
        {
            if (!char.IsLetterOrDigit(c) && c != '_') return false;
        }
        return true;
    }
}




