using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Lint;

internal sealed class FieldInfo
{
    public string File = "";
    public string Type = "";
    public string Name = "";
    public int Line;
    public bool Serialized;
    public bool Private;
    public bool IsConst;
    public bool StaticReadOnly;
}

internal sealed class TypeInfo
{
    public string Key = "";
    public string Name = "";
    public string Namespace = "";
    public bool IsStruct;
    public int Line;
    public readonly List<string> BaseNames = new();
    public readonly List<FieldInfo> Fields = new();
    public readonly List<string> Files = new();
}

/// <summary>Parsed syntax of every first-party .cs file, plus the type/field index built from it.</summary>
internal sealed class Corpus
{
    public readonly Dictionary<string, SyntaxTree> Trees = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, TypeInfo> Types = new(StringComparer.Ordinal);
    public readonly Dictionary<string, List<TypeInfo>> BySimpleName = new(StringComparer.Ordinal);
    public readonly HashSet<string> StructNames = new(StringComparer.Ordinal);
    public readonly HashSet<string> TypeParameterNames = new(StringComparer.Ordinal);

    public static readonly CSharpParseOptions Options =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);

    public static string Norm(string rel) => rel.Replace('/', '\\');

    public static string Denorm(string rel) => rel.Replace('\\', '/');

    public static Corpus Load(string root, IEnumerable<string> extraFiles)
    {
        var corpus = new Corpus();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<string>();
        foreach (var dir in new[] { "Assets", "AgentScripts" })
        {
            var full = Path.Combine(root, dir);
            if (!Directory.Exists(full)) continue;
            files.AddRange(Directory.EnumerateFiles(full, "*.cs", SearchOption.AllDirectories));
        }
        foreach (var extra in extraFiles) files.Add(Path.Combine(root, extra));

        foreach (var full in files)
        {
            string rel;
            try { rel = Norm(Path.GetRelativePath(root, full)); }
            catch { continue; }
            if (!seen.Add(rel)) continue;
            string text;
            try { text = File.ReadAllText(full); }
            catch (IOException) { continue; }
            var tree = CSharpSyntaxTree.ParseText(SourceText.From(text), Options, rel);
            corpus.Trees[rel] = tree;
        }

        foreach (var tree in corpus.Trees.Values) corpus.Index(tree);
        return corpus;
    }

    public void Index(SyntaxTree tree)
    {
        var root = tree.GetRoot();
        foreach (var node in root.DescendantNodes())
        {
            if (node is TypeParameterListSyntax tpl)
            {
                foreach (var tp in tpl.Parameters) TypeParameterNames.Add(tp.Identifier.ValueText);
                continue;
            }

            if (node is not (ClassDeclarationSyntax or StructDeclarationSyntax or RecordDeclarationSyntax)) continue;
            if (node is RecordDeclarationSyntax rd &&
                rd.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) == false) { /* record class */ }

            var name = node switch
            {
                BaseTypeDeclarationSyntax b => b.Identifier.ValueText,
                _ => ""
            };
            if (name.Length == 0) continue;

            var ns = "";
            foreach (var a in node.Ancestors())
            {
                if (a is BaseNamespaceDeclarationSyntax nd) { ns = nd.Name.ToString(); break; }
            }
            var key = ns.Length > 0 ? ns + "." + name : name;
            if (!Types.TryGetValue(key, out var info))
            {
                info = new TypeInfo { Key = key, Name = name, Namespace = ns };
                Types[key] = info;
                if (!BySimpleName.TryGetValue(name, out var list))
                {
                    list = new List<TypeInfo>();
                    BySimpleName[name] = list;
                }
                list.Add(info);
            }

            info.IsStruct = node is StructDeclarationSyntax ||
                            (node is RecordDeclarationSyntax r && r.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword));
            if (info.Line == 0) info.Line = ((BaseTypeDeclarationSyntax)node).Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            info.Files.Add(tree.FilePath);
            if (info.IsStruct) StructNames.Add(name);

            var baseList = (node as BaseTypeDeclarationSyntax)?.BaseList;
            if (baseList != null)
            {
                foreach (var bt in baseList.Types)
                {
                    var simple = bt.Type switch
                    {
                        QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                        SimpleNameSyntax s => s.Identifier.ValueText,
                        _ => bt.Type.ToString()
                    };
                    if (!info.BaseNames.Contains(simple)) info.BaseNames.Add(simple);
                    if (!info.BaseNames.Contains(bt.Type.ToString())) info.BaseNames.Add(bt.Type.ToString());
                }
            }

            var file = tree.FilePath;
            foreach (var member in node.ChildNodes().OfType<FieldDeclarationSyntax>())
            {
                var mods = member.Modifiers;
                bool isStatic = mods.Any(SyntaxKind.StaticKeyword);
                bool isConst = mods.Any(SyntaxKind.ConstKeyword);
                bool isReadOnly = mods.Any(SyntaxKind.ReadOnlyKeyword);
                bool isPublic = mods.Any(SyntaxKind.PublicKeyword);
                bool isPrivate = mods.Any(SyntaxKind.PrivateKeyword) ||
                                 (!isPublic && !mods.Any(SyntaxKind.ProtectedKeyword) &&
                                  !mods.Any(SyntaxKind.InternalKeyword));

                bool serializeAttr = false, nonSerialized = false;
                foreach (var attrs in member.AttributeLists)
                {
                    foreach (var attr in attrs.Attributes)
                    {
                        var an = attr.Name.ToString();
                        if (an.EndsWith("SerializeField", StringComparison.Ordinal) ||
                            an.EndsWith("SerializeReference", StringComparison.Ordinal)) serializeAttr = true;
                        if (an.EndsWith("NonSerialized", StringComparison.Ordinal)) nonSerialized = true;
                    }
                }

                var declaredType = member.Declaration.Type;
                var typeText = Normalize(declaredType.ToString());
                bool serialized = !isStatic && !isConst && !isReadOnly && !nonSerialized &&
                                  (isPublic || serializeAttr);
                foreach (var v in member.Declaration.Variables)
                {
                    info.Fields.Add(new FieldInfo
                    {
                        File = file,
                        Type = typeText,
                        Name = v.Identifier.ValueText,
                        Line = v.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                        Serialized = serialized,
                        Private = isPrivate && !isPublic && !mods.Any(SyntaxKind.ProtectedKeyword) &&
                                  !mods.Any(SyntaxKind.InternalKeyword),
                        IsConst = isConst,
                        StaticReadOnly = isStatic && isReadOnly
                    });
                }
            }
        }
    }

    public static string Normalize(string typeText)
    {
        var sb = new System.Text.StringBuilder(typeText.Length);
        bool space = false;
        foreach (var c in typeText)
        {
            if (char.IsWhiteSpace(c)) { space = true; continue; }
            if (space && sb.Length > 0) sb.Append(' ');
            space = false;
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>True when the type (transitively) derives from one of the given simple base names.</summary>
    public bool DerivesFrom(TypeInfo type, params string[] baseNames)
    {
        var wanted = new HashSet<string>(baseNames, StringComparer.Ordinal);
        var queue = new Queue<TypeInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { type.Key };
        queue.Enqueue(type);
        var byName = new HashSet<string>(wanted, StringComparer.Ordinal);
        while (queue.Count > 0)
        {
            var t = queue.Dequeue();
            foreach (var b in t.BaseNames)
            {
                if (byName.Contains(b)) return true;
                if (!BySimpleName.TryGetValue(b, out var next)) continue;
                foreach (var nt in next)
                {
                    if (seen.Add(nt.Key)) queue.Enqueue(nt);
                }
            }
        }
        return false;
    }

    public IEnumerable<TypeInfo> TypesDeclaredIn(IEnumerable<string> files)
    {
        var set = new HashSet<string>(files.Select(Norm), StringComparer.OrdinalIgnoreCase);
        return Types.Values.Where(t => t.Files.Any(f => set.Contains(Norm(f))));
    }
}

