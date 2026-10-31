using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Lint;

internal static class Program
{
    private static string _root = "";

    private static int Main(string[] args)
    {
        _root = Path.GetFullPath(args.Length > 0 ? args[0] : Directory.GetCurrentDirectory());
        // Local copy: write under this lab, never the original tools\offline\lint\out.
        var outDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "out");
        Directory.CreateDirectory(outDir);
        Console.WriteLine("LINT  root=" + _root);
        Console.WriteLine("      HEAD=" + Git("rev-parse", "--short", "HEAD").Trim());

        // ---- self-test -------------------------------------------------
        var selfTest = SelfTest.Run();
        Console.WriteLine();
        Console.WriteLine("SELF-TEST  cognitive complexity, 5 hand-scored methods");
        bool selfOk = true;
        foreach (var (name, expected, actual) in selfTest)
        {
            bool ok = expected == actual;
            selfOk &= ok;
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {name,-8} expected={expected,2}  actual={actual,2}");
        }

        bool fieldControl = SelfTest.FieldPreservationControl();
        Console.WriteLine($"  {(fieldControl ? "PASS" : "FAIL")}  serialized-field control (1 removed + 1 retyped -> 2 findings)");

        // ---- changed files ---------------------------------------------
        var status = GitNameStatus();
        foreach (var u in Git("ls-files", "--others", "--exclude-standard", "--", "Assets")
                     .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                     .Select(l => l.Trim().Replace('/', '\\'))
                     .Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
            status[u] = 'A';

        var changedCs = status.Keys
            .Where(k => k.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var corpus = Corpus.Load(_root, changedCs);
        var headTexts = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var rel in changedCs)
            headTexts[rel] = status[rel] == 'A' ? null : GitShow(Corpus.Denorm(rel));
        var head = HeadIndex.Build(corpus, changedCs, rel => headTexts.TryGetValue(rel, out var t) ? t : null);

        var findings = new List<Finding>();
        int hotScanned = 0;
        var fileRows = new List<(string File, int Lines, int HeadLines, bool InHead)>();

        Console.WriteLine();
        Console.WriteLine($"CHANGED .cs FILES  ({changedCs.Count})");
        foreach (var rel in changedCs)
        {
            if (!corpus.Trees.TryGetValue(rel, out var tree))
            {
                Console.WriteLine($"  MISSING  {rel}");
                continue;
            }

            var text = tree.GetText().ToString();
            int lines = LineCount(text);
            string? headText = headTexts.TryGetValue(rel, out var ht) ? ht : null;
            bool inHead = headText != null;
            int headLines = inHead ? LineCount(headText!) : 0;
            fileRows.Add((Corpus.Denorm(rel), lines, headLines, inHead));
            Console.WriteLine($"  {lines,5} lines  (HEAD {(inHead ? headLines.ToString() : "new"),5})  {Corpus.Denorm(rel)}");

            findings.AddRange(Rules.FileLength(rel, lines, headLines, inHead));
            findings.AddRange(Rules.CognitiveComplexity(corpus, rel, name =>
            {
                if (!inHead) return null;
                var scores = HeadScores(headText!, rel);
                return scores.TryGetValue(name, out var s) ? s : (int?)null;
            }));
            hotScanned += Rules.CountHotMethods(corpus, rel);
            findings.AddRange(Rules.HotMethodRules(corpus, rel));
            findings.AddRange(Rules.PrivateFieldNames(corpus, rel, (type, field) =>
                head.TryGetValue(type.Key, out var typeAtHead) &&
                typeAtHead.Fields.Any(f => f.Name == field)));
        }

        // ---- serialized-field preservation ------------------------------
        var serialized = SerializedFields.Run(corpus, changedCs, head, out int typesChecked, out int fieldsChecked);
        findings.AddRange(serialized);

        // ---- test asmdefs ----------------------------------------------
        var changedAll = changedCs
            .Concat(status.Keys.Where(k => k.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var asmdefs = Asmdefs.Run(_root, PackageCaches(), changedAll, out int asmdefsChecked);
        findings.AddRange(asmdefs);

        // ---- output -----------------------------------------------------
        var order = new Dictionary<string, int> { ["BUG"] = 0, ["RISK"] = 1, ["NOTE"] = 2, ["LEGACY"] = 3 };
        Console.WriteLine();
        Console.WriteLine("CHECKS WITH NO FINDINGS");
        Console.WriteLine($"  serialized fields : {typesChecked} MonoBehaviour/ScriptableObject type(s), {fieldsChecked} serialized field(s) - {serialized.Count} finding(s)");
        Console.WriteLine($"  test asmdefs      : {asmdefsChecked} new/changed asmdef(s) compared to existing EditMode ones - {asmdefs.Count} finding(s)");
        Console.WriteLine($"  hot methods       : {hotScanned} Update/LateUpdate/FixedUpdate/*Tick* method(s) scanned for LINQ / new / concat / Find - {findings.Count(f => f.Rule.EndsWith("in-hot-method", StringComparison.Ordinal))} finding(s)");

        Console.WriteLine();
        Console.WriteLine("FINDINGS");
        foreach (var group in findings.GroupBy(f => f.Rule)
                     .OrderBy(g => g.Min(f => order.TryGetValue(f.Severity, out var i) ? i : 9))
                     .ThenBy(g => g.Key, StringComparer.Ordinal))
        {
            var list = group.OrderBy(x => x.File, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Line).ToList();
            int legacy = list.Count(f => f.Severity == "LEGACY");
            Console.WriteLine();
            Console.WriteLine($"  [{group.Key}]  {list.Count} finding(s){(legacy > 0 ? $", {legacy} LEGACY" : "")}");
            foreach (var f in list)
            {
                if (f.Severity == "LEGACY" && group.Key == "private-field-naming") continue; // summarised below
                Console.WriteLine("  " + f.Format().Replace("\n", "\n  "));
            }
            if (legacy > 0 && group.Key == "private-field-naming")
                Console.WriteLine($"  ... {legacy} pre-existing private-field names in HEAD omitted (see lint.json)");
        }

        Console.WriteLine();
        Console.WriteLine("SUMMARY");
        foreach (var sev in new[] { "BUG", "RISK", "NOTE", "LEGACY" })
            Console.WriteLine($"  {sev,-6} {findings.Count(f => f.Severity == sev)}");
        Console.WriteLine($"  self-test {(selfOk && fieldControl ? "PASS" : "FAIL")} (cognitive 5/5, serialized control {(fieldControl ? "PASS" : "FAIL")})");

        var json = JsonSerializer.Serialize(new
        {
            root = _root,
            head = Git("rev-parse", "HEAD").Trim(),
            selfTestOk = selfOk,
            fieldControlOk = fieldControl,
            selfTest = selfTest.Select(t => new { t.Name, t.Expected, t.Actual }),
            files = fileRows.Select(f => new { f.File, f.Lines, f.HeadLines, f.InHead }),
            checks = new { serializedTypes = typesChecked, serializedFields = fieldsChecked, asmdefs = asmdefsChecked, hotMethods = hotScanned },
            findings = findings.Select(f => new { f.Severity, f.Rule, f.File, f.Line, f.Symbol, f.Evidence, f.Why }),
            counts = new[] { "BUG", "RISK", "NOTE", "LEGACY" }.ToDictionary(s => s, s => findings.Count(f => f.Severity == s))
        }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(outDir, "lint.json"), json, new UTF8Encoding(false));
        Console.WriteLine();
        Console.WriteLine("  json -> " + Path.Combine(outDir, "lint.json"));
        return selfOk && fieldControl ? 0 : 3;
    }

    /// <summary>Physical lines: a trailing newline does not add an empty line.</summary>
    public static int LineCount(string text)
    {
        if (text.Length == 0) return 0;
        int n = 0;
        foreach (var c in text) if (c == '\n') n++;
        if (text[text.Length - 1] != '\n') n++;
        return n;
    }

    private static Dictionary<string, int> HeadScores(string text, string rel)
    {
        var tree = CSharpSyntaxTree.ParseText(text, Corpus.Options, rel);
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var node in Rules.MethodNodes(tree))
        {
            var name = Cognitive.NameOf(node);
            map[name] = Cognitive.Score(node, name);
        }
        return map;
    }

    private static IEnumerable<string> PackageCaches()
    {
        var list = new List<string>();
        var local = Path.Combine(_root, "Library", "PackageCache");
        if (Directory.Exists(local)) list.Add(local);

        // The worktree has no Library/; the main project does. Derive it from the git common dir.
        var (code, common) = GitRaw("rev-parse", "--git-common-dir");
        if (code == 0)
        {
            var trimmed = common.Trim();
            var gitDir = Path.GetFullPath(Path.Combine(_root, trimmed));
            var repo = Directory.Exists(gitDir) ? Path.GetDirectoryName(gitDir) ?? "" : Path.GetDirectoryName(gitDir) ?? "";
            if (repo.Length > 0)
            {
                var cache = Path.Combine(repo, "Library", "PackageCache");
                if (Directory.Exists(cache) && !list.Contains(cache, StringComparer.OrdinalIgnoreCase)) list.Add(cache);
            }
        }
        return list;
    }

    private static Dictionary<string, char> GitNameStatus()
    {
        var map = new Dictionary<string, char>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in Git("diff", "--name-status", "HEAD").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Trim().Split('\t');
            if (parts.Length < 2) continue;
            var status = parts[0].Length > 0 ? parts[0][0] : 'M';
            var path = parts[parts.Length - 1].Trim().Replace('/', '\\');
            map[path] = status;
        }
        return map;
    }

    private static string? GitShow(string rel)
    {
        var (code, output) = GitRaw("show", "HEAD:" + rel);
        return code == 0 ? output : null;
    }

    private static string Git(params string[] args) => GitRaw(args).Output;

    private static (int Code, string Output) GitRaw(params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, stdout);
    }
}


