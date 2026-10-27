using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Lint;

/// <summary>Type/field index as it was at HEAD: untouched files come from the worktree, changed files from `git show`.</summary>
internal static class HeadIndex
{
    public static Dictionary<string, TypeInfo> Build(Corpus wt, IReadOnlyCollection<string> changedRel,
        Func<string, string?> headText)
    {
        var changed = new HashSet<string>(changedRel.Select(Corpus.Norm), StringComparer.OrdinalIgnoreCase);
        var head = new Dictionary<string, TypeInfo>(StringComparer.Ordinal);
        foreach (var t in wt.Types.Values)
        {
            var clone = new TypeInfo
            {
                Key = t.Key, Name = t.Name, Namespace = t.Namespace, IsStruct = t.IsStruct, Line = t.Line
            };
            clone.BaseNames.AddRange(t.BaseNames);
            foreach (var f in t.Fields)
                if (!changed.Contains(Corpus.Norm(f.File))) clone.Fields.Add(f);
            clone.Files.AddRange(t.Files.Where(f => !changed.Contains(Corpus.Norm(f))));
            head[t.Key] = clone;
        }

        foreach (var rel in changedRel)
        {
            var text = headText(rel);
            if (text == null) continue;
            var tree = CSharpSyntaxTree.ParseText(text, Corpus.Options, rel);
            var temp = new Corpus();
            temp.Index(tree);
            foreach (var ht in temp.Types.Values)
            {
                if (!head.TryGetValue(ht.Key, out var target))
                {
                    target = new TypeInfo { Key = ht.Key, Name = ht.Name, Namespace = ht.Namespace, IsStruct = ht.IsStruct };
                    head[ht.Key] = target;
                }
                target.Fields.AddRange(ht.Fields);
                target.Files.Add(rel);
                foreach (var b in ht.BaseNames)
                    if (!target.BaseNames.Contains(b)) target.BaseNames.Add(b);
            }
        }

        return head;
    }
}

internal static class SerializedFields
{
    private static readonly string[] SerializedBases = { "MonoBehaviour", "ScriptableObject" };

    public static List<Finding> Run(Corpus wt, IReadOnlyCollection<string> changedRel,
        Dictionary<string, TypeInfo> head, out int typesChecked, out int fieldsChecked)
    {
        var findings = new List<Finding>();
        typesChecked = 0;
        fieldsChecked = 0;
        var changed = new HashSet<string>(changedRel.Select(Corpus.Norm), StringComparer.OrdinalIgnoreCase);
        var wtDeclared = new HashSet<string>(wt.TypesDeclaredIn(changedRel).Select(t => t.Key), StringComparer.Ordinal);
        var headDeclared = new HashSet<string>(
            head.Values.Where(t => t.Files.Any(f => changed.Contains(Corpus.Norm(f)))).Select(t => t.Key),
            StringComparer.Ordinal);

        var keys = new HashSet<string>(wtDeclared, StringComparer.Ordinal);
        keys.UnionWith(headDeclared);

        foreach (var key in keys)
        {
            wt.Types.TryGetValue(key, out var current);
            head.TryGetValue(key, out var before);
            var wtSerialized = current?.Fields.Where(f => f.Serialized).ToList() ?? new List<FieldInfo>();
            var headSerialized = before?.Fields.Where(f => f.Serialized).ToList() ?? new List<FieldInfo>();

            if (wtSerialized.Count == 0 && headSerialized.Count == 0) continue;
            var probe = current ?? before!;
            if (!wt.DerivesFrom(probe, SerializedBases) && !DerivesIn(head, probe)) continue;
            typesChecked++;
            fieldsChecked += wtSerialized.Count;

            if (current == null)
            {
                findings.Add(new Finding
                {
                    Severity = "RISK", Rule = "serialized-type-removed",
                    File = Corpus.Denorm(headSerialized[0].File), Line = headSerialized[0].Line,
                    Symbol = key,
                    Evidence = $"type '{key}' declared in HEAD, absent from worktree",
                    Why = $"type with {headSerialized.Count} serialized field(s) removed; serialized data for it is orphaned"
                });
                continue;
            }

            var now = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
            foreach (var f in wtSerialized) now[f.Name] = f;
            var prev = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
            foreach (var f in headSerialized) prev[f.Name] = f;

            foreach (var p in prev.Values)
            {
                if (!now.TryGetValue(p.Name, out var n))
                {
                    var sameTypeNew = now.Values
                        .Where(x => !prev.ContainsKey(x.Name) && x.Type == p.Type)
                        .Select(x => x.Name).FirstOrDefault();
                    findings.Add(new Finding
                    {
                        Severity = "BUG", Rule = "serialized-field-removed",
                        File = Corpus.Denorm(p.File), Line = p.Line, Symbol = $"{key}.{p.Name}",
                        Evidence = $"[SerializeField] {p.Type} {p.Name}",
                        Why = sameTypeNew == null
                            ? "serialized field removed - existing scenes/prefabs lose the value"
                            : $"serialized field removed; also added '{sameTypeNew}' of the same type - possible rename (INFERRED)"
                    });
                }
                else if (n.Type != p.Type)
                {
                    findings.Add(new Finding
                    {
                        Severity = "BUG", Rule = "serialized-field-type-changed",
                        File = Corpus.Denorm(n.File), Line = n.Line, Symbol = $"{key}.{p.Name}",
                        Evidence = $"HEAD: {p.Type} {p.Name} | OURS: {n.Type} {n.Name}",
                        Why = "serialized field type changed - Unity drops/reinterprets the stored value"
                    });
                }
            }
        }

        return findings;
    }

    private static bool DerivesIn(Dictionary<string, TypeInfo> map, TypeInfo type)
    {
        var queue = new Queue<TypeInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { type.Key };
        queue.Enqueue(type);
        while (queue.Count > 0)
        {
            var t = queue.Dequeue();
            foreach (var b in t.BaseNames)
            {
                if (SerializedBases.Contains(b)) return true;
                if (!map.TryGetValue(b, out var direct))
                {
                    // base may be namespace-qualified
                    direct = map.Values.FirstOrDefault(x => x.Key.EndsWith("." + b, StringComparison.Ordinal));
                }
                if (direct != null && seen.Add(direct.Key)) queue.Enqueue(direct);
            }
        }
        return false;
    }
}



