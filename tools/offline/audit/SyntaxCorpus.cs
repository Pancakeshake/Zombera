using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace SpawnGuardAudit;

/// <summary>Syntax-only view of the audited tree: files, methods, locals, fields and call resolution.</summary>
public sealed class SyntaxCorpus
{
    public List<SourceFile> Files { get; } = new();
    public List<MethodUnit> Units { get; } = new();
    public Dictionary<SyntaxNode, MethodUnit> BodyToUnit { get; } = new();
    public List<CallSite> AmbiguousCallSites { get; } = new();

    private readonly Dictionary<string, List<MethodUnit>> _defsByTypeName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<MethodUnit>> _defsByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, string>> _fieldsByType = new(StringComparer.Ordinal);
    private readonly Dictionary<MethodUnit, Dictionary<string, ExpressionSyntax>> _localInitializers = new();

    public static SyntaxCorpus Load(string root)
    {
        var corpus = new SyntaxCorpus();
        var options = new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.None,
            SourceCodeKind.Regular, new[] { "UNITY_EDITOR", "UNITY_STANDALONE" });

        foreach (var baseDir in new[] { "Assets/01_Game", "Assets/Editor" })
        {
            var directory = Path.Combine(root, baseDir.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(directory)) continue;

            foreach (var path in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) continue;
                if (path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;

                var text = File.ReadAllText(path);
                var tree = CSharpSyntaxTree.ParseText(text, options, path);
                var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
                var file = new SourceFile
                {
                    FullPath = path,
                    RelativePath = rel,
                    Text = text,
                    Tree = tree,
                    EditorOnly = rel.StartsWith("Assets/Editor/", StringComparison.OrdinalIgnoreCase),
                    DevOrTest = LooksDevOrTest(rel),
                    HasEditorDirective = HasEditorDirective(text),
                    Aliases = ReadAliases((CompilationUnitSyntax)tree.GetRoot())
                };
                corpus.Files.Add(file);
            }
        }

        corpus.BuildUnits();
        corpus.BuildFields();
        corpus.BuildLocals();
        corpus.BuildDefinitionIndex();
        return corpus;
    }

    private static bool LooksDevOrTest(string rel)
    {
        var lower = rel.ToLowerInvariant();
        if (lower.Contains("/tests/") || lower.Contains("/testing/") || lower.Contains("/debugging/") ||
            lower.Contains("/debugtools/") || lower.Contains("/debugstresstests/") || lower.Contains("/playtest/"))
            return true;

        var rawStem = Path.GetFileNameWithoutExtension(rel);
        var stem = rawStem.ToLowerInvariant();
        return stem.StartsWith("test") || stem.StartsWith("debug") || stem.Contains("stresstest") ||
               stem.Contains("populationbootstrap") || rawStem.Contains("Test");
    }

    private static bool HasEditorDirective(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("#if", StringComparison.Ordinal) && trimmed.Contains("UNITY_EDITOR"))
                return true;
        }

        return false;
    }

    private static Dictionary<string, string> ReadAliases(CompilationUnitSyntax root)
    {
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var directive in root.Usings)
        {
            if (directive.Alias == null || directive.Name == null) continue;
            aliases[directive.Alias.Name.Identifier.Text] = SimpleType(directive.Name.ToString());
        }

        return aliases;
    }

    private void BuildUnits()
    {
        foreach (var file in Files)
        {
            var root = file.Tree.GetRoot();
            foreach (var declaration in root.DescendantNodes())
            {
                if (declaration is not (MethodDeclarationSyntax or LocalFunctionStatementSyntax or
                    AnonymousFunctionExpressionSyntax))
                    continue;

                var body = BodyOf(declaration);
                if (body == null) continue;

                var unit = new MethodUnit
                {
                    Name = NameOf(declaration),
                    DeclaringType = DeclaringTypeOf(declaration),
                    File = file.RelativePath,
                    Line = declaration.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                    Kind = KindOf(declaration),
                    ReturnType = ReturnTypeOf(declaration),
                    Declaration = declaration,
                    Body = body,
                    Source = file,
                    Arity = ArityOf(declaration)
                };

                foreach (var parameter in ParametersOf(declaration))
                {
                    if (parameter.Identifier.Text.Length == 0) continue;
                    unit.ParameterTypes[parameter.Identifier.Text] = parameter.Type?.ToString() ?? "";
                }

                Units.Add(unit);
                BodyToUnit[body] = unit;
            }
        }

        var byDeclaration = Units.ToDictionary(u => u.Declaration, u => u);
        foreach (var unit in Units)
        {
            unit.Parent = unit.Declaration.Ancestors().FirstOrDefault(byDeclaration.ContainsKey) is { } parent
                ? byDeclaration[parent]
                : null;
        }
    }

    private void BuildFields()
    {
        foreach (var file in Files)
        {
            foreach (var field in file.Tree.GetRoot().DescendantNodes().OfType<FieldDeclarationSyntax>())
            {
                var type = field.Parent is TypeDeclarationSyntax typeDecl ? typeDecl.Identifier.Text : "";
                if (type.Length == 0) continue;
                if (!_fieldsByType.TryGetValue(type, out var fields))
                {
                    fields = new Dictionary<string, string>(StringComparer.Ordinal);
                    _fieldsByType[type] = fields;
                }

                foreach (var variable in field.Declaration.Variables)
                    fields[variable.Identifier.Text] = field.Declaration.Type.ToString();
            }
        }
    }

    private void BuildLocals()
    {
        var nestedBodies = new HashSet<SyntaxNode>(BodyToUnit.Keys);
        foreach (var unit in Units)
        {
            var initializers = new Dictionary<string, ExpressionSyntax>(StringComparer.Ordinal);
            foreach (var node in unit.Body.DescendantNodes(n =>
                         n == unit.Body || !nestedBodies.Contains(n)))
            {
                if (node is not VariableDeclarationSyntax declaration) continue;
                foreach (var variable in declaration.Variables)
                {
                    unit.LocalTypes[variable.Identifier.Text] = declaration.Type.ToString();
                    if (variable.Initializer != null)
                        initializers[variable.Identifier.Text] = variable.Initializer.Value;
                }
            }

            if (initializers.Count > 0) _localInitializers[unit] = initializers;
        }
    }

    private void BuildDefinitionIndex()
    {
        foreach (var unit in Units)
        {
            if (unit.Kind != "method") continue;
            Add(_defsByTypeName, Key(unit.DeclaringType, unit.Name), unit);
            Add(_defsByName, unit.Name, unit);
        }
    }

    private static void Add(Dictionary<string, List<MethodUnit>> map, string key, MethodUnit unit)
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = new List<MethodUnit>();
            map[key] = list;
        }

        list.Add(unit);
    }

    private static string Key(string type, string name) => type + "\u0000" + name;

    public TargetResolution ResolveTarget(InvocationExpressionSyntax invocation, MethodUnit? unit)
    {
        var (name, receiver) = SplitInvocation(invocation);
        if (name == null) return TargetResolution.None("unrecognised invocation form");

        var arity = invocation.ArgumentList?.Arguments.Count ?? 0;
        var receiverType = receiver == null ? unit?.DeclaringType : ResolveReceiverType(receiver, unit);

        List<MethodUnit> candidates;
        if (receiverType != null)
        {
            _defsByTypeName.TryGetValue(Key(receiverType, name), out candidates);
            candidates ??= new List<MethodUnit>();
            if (candidates.Count == 0)
                return TargetResolution.None($"no method '{name}' on '{receiverType}' in corpus");
        }
        else
        {
            _defsByName.TryGetValue(name, out candidates);
            candidates ??= new List<MethodUnit>();
            if (candidates.Count == 0) return TargetResolution.None($"no method '{name}' in corpus");
        }

        var exact = candidates.Where(c => c.Arity == arity).ToList();
        if (exact.Count == 1) return TargetResolution.Resolved(exact[0], receiverType ?? exact[0].DeclaringType);

        var pool = exact.Count > 0 ? exact : candidates;
        if (pool.Count == 1) return TargetResolution.Resolved(pool[0], receiverType ?? pool[0].DeclaringType);

        var types = pool.Select(c => c.DeclaringType).Distinct().ToList();
        var reason = types.Count > 1
            ? $"ambiguous: '{name}/{arity}' could be {string.Join(", ", types)}"
            : $"ambiguous: {pool.Count} overloads of '{name}/{arity}' on {types[0]}";
        return TargetResolution.Ambiguous(pool, reason);
    }

    public static string? InvocationName(InvocationExpressionSyntax invocation)
    {
        return invocation.Expression switch
        {
            IdentifierNameSyntax id => id.Identifier.Text,
            GenericNameSyntax generic => generic.Identifier.Text,
            MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.Text,
            _ => null
        };
    }

    private static (string? Name, ExpressionSyntax? Receiver) SplitInvocation(InvocationExpressionSyntax invocation)
    {
        var name = InvocationName(invocation);
        if (name == null) return (null, null);

        if (invocation.Expression is MemberAccessExpressionSyntax access) return (name, access.Expression);
        if (invocation.Expression is MemberBindingExpressionSyntax)
        {
            var conditional = invocation.Parent as ConditionalAccessExpressionSyntax;
            return (name, conditional?.Expression);
        }

        return (name, null);
    }

    private string? ResolveReceiverType(ExpressionSyntax receiver, MethodUnit? unit)
    {
        switch (receiver)
        {
            case ThisExpressionSyntax:
            case BaseExpressionSyntax:
                return unit?.DeclaringType;
            case ParenthesizedExpressionSyntax parenthesized:
                return ResolveReceiverType(parenthesized.Expression, unit);
            case IdentifierNameSyntax identifier:
                var instanceType = ResolveIdentifierType(identifier.Identifier.Text, unit);
                if (instanceType != null) return instanceType;
                var name = identifier.Identifier.Text;
                // An unresolved PascalCase receiver is a static type name (ScriptableObject.CreateInstance),
                // not an instance whose type we failed to infer.
                return name.Length > 0 && char.IsUpper(name[0]) ? SimpleType(name) : null;
            case GenericNameSyntax generic:
                return generic.Identifier.Text;
            case MemberAccessExpressionSyntax access:
                return access.Name.Identifier.Text;
            default:
                return null;
        }
    }

    private string? ResolveIdentifierType(string name, MethodUnit? unit)
    {
        for (var cursor = unit; cursor != null; cursor = cursor.Parent)
        {
            if (cursor.ParameterTypes.TryGetValue(name, out var parameterType))
                return Normalize(parameterType, cursor.Source);

            if (cursor.LocalTypes.TryGetValue(name, out var localType))
            {
                if (localType.Trim() != "var") return Normalize(localType, cursor.Source);
                if (_localInitializers.TryGetValue(cursor, out var initializers) &&
                    initializers.TryGetValue(name, out var initializer))
                    return ResolveExpressionType(initializer, cursor);
            }
        }

        for (var cursor = unit; cursor != null; cursor = cursor.Parent)
        {
            if (_fieldsByType.TryGetValue(cursor.DeclaringType, out var fields) &&
                fields.TryGetValue(name, out var fieldType))
                return Normalize(fieldType, cursor.Source);
        }

        return null;
    }

    private string? ResolveExpressionType(ExpressionSyntax expression, MethodUnit? unit)
    {
        switch (expression)
        {
            case InvocationExpressionSyntax invocation:
                var resolution = ResolveTarget(invocation, unit);
                return resolution.IsResolved ? Normalize(resolution.Candidates[0].ReturnType, unit?.Source) : null;
            case ObjectCreationExpressionSyntax creation:
                return Normalize(creation.Type.ToString(), unit?.Source);
            case CastExpressionSyntax cast:
                return Normalize(cast.Type.ToString(), unit?.Source);
            case ConditionalExpressionSyntax conditional:
                return ResolveExpressionType(conditional.WhenTrue, unit);
            case IdentifierNameSyntax identifier:
                return ResolveIdentifierType(identifier.Identifier.Text, unit);
            default:
                return null;
        }
    }

    public string? TypeOfIdentifier(string name, MethodUnit? unit) => ResolveIdentifierType(name, unit);

    public static string Normalize(string? typeText, SourceFile? file)
    {
        var simple = SimpleType(typeText);
        if (file != null && file.Aliases.TryGetValue(simple, out var alias)) return alias;
        return simple;
    }

    public static string SimpleType(string? typeText)
    {
        if (string.IsNullOrWhiteSpace(typeText)) return "";
        var text = typeText.Trim().Replace("global::", "");
        var generic = text.IndexOf('<');
        if (generic > 0) text = text[..generic];
        var nullable = text.IndexOf('?');
        if (nullable > 0) text = text[..nullable];
        var array = text.IndexOf('[');
        if (array > 0) text = text[..array];
        var dot = text.LastIndexOf('.');
        if (dot >= 0) text = text[(dot + 1)..];
        return text.Trim();
    }

    private static SyntaxNode? BodyOf(SyntaxNode declaration) => declaration switch
    {
        MethodDeclarationSyntax method => (SyntaxNode?)method.Body ?? method.ExpressionBody?.Expression,
        LocalFunctionStatementSyntax local => (SyntaxNode?)local.Body ?? local.ExpressionBody?.Expression,
        AnonymousFunctionExpressionSyntax anonymous => anonymous.Body,
        _ => null
    };

    private static string NameOf(SyntaxNode declaration) => declaration switch
    {
        MethodDeclarationSyntax method => method.Identifier.Text,
        LocalFunctionStatementSyntax local => local.Identifier.Text,
        _ => "<lambda>"
    };

    private static string KindOf(SyntaxNode declaration) => declaration switch
    {
        MethodDeclarationSyntax => "method",
        LocalFunctionStatementSyntax => "local",
        _ => "lambda"
    };

    private static string ReturnTypeOf(SyntaxNode declaration) => declaration switch
    {
        MethodDeclarationSyntax method => method.ReturnType.ToString(),
        LocalFunctionStatementSyntax local => local.ReturnType.ToString(),
        _ => ""
    };

    private static int ArityOf(SyntaxNode declaration) => declaration switch
    {
        MethodDeclarationSyntax method => method.ParameterList.Parameters.Count,
        LocalFunctionStatementSyntax local => local.ParameterList.Parameters.Count,
        ParenthesizedLambdaExpressionSyntax lambda => lambda.ParameterList.Parameters.Count,
        SimpleLambdaExpressionSyntax => 1,
        _ => 0
    };

    private static IEnumerable<ParameterSyntax> ParametersOf(SyntaxNode declaration) => declaration switch
    {
        MethodDeclarationSyntax method => method.ParameterList.Parameters,
        LocalFunctionStatementSyntax local => local.ParameterList.Parameters,
        ParenthesizedLambdaExpressionSyntax lambda => lambda.ParameterList.Parameters,
        SimpleLambdaExpressionSyntax simple => new[] { simple.Parameter },
        _ => Array.Empty<ParameterSyntax>()
    };

    private static string DeclaringTypeOf(SyntaxNode declaration) =>
        declaration.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text ?? "";
}

public sealed class TargetResolution
{
    public List<MethodUnit> Candidates { get; } = new();
    public string Reason { get; init; } = "";
    public bool IsResolved => Candidates.Count == 1;
    public bool IsAmbiguous { get; init; }

    public static TargetResolution Resolved(MethodUnit unit, string reason)
    {
        var result = new TargetResolution { Reason = reason };
        result.Candidates.Add(unit);
        return result;
    }

    public static TargetResolution Ambiguous(List<MethodUnit> units, string reason)
    {
        var result = new TargetResolution { Reason = reason, IsAmbiguous = true };
        result.Candidates.AddRange(units);
        return result;
    }

    public static TargetResolution None(string reason) => new() { Reason = reason };
}
