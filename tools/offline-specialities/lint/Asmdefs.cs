using System.Text.Json;

namespace Lint;

internal static class Asmdefs
{
    public static List<Finding> Run(string root, IEnumerable<string> packageCaches,
        IReadOnlyCollection<string> changedRel, out int checkedAsmdefs)
    {
        var findings = new List<Finding>();
        checkedAsmdefs = 0;
        var changed = changedRel.Select(Corpus.Denorm).Where(p => p.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase)).ToList();
        if (changed.Count == 0) return findings;

        var names = KnownAsmdefNames(root, packageCaches);
        var existing = ExistingTestAsmdefs(root);

        foreach (var rel in changed)
        {
            var full = Path.Combine(root, rel.Replace('/', '\\'));
            var file = rel;
            if (!File.Exists(full))
            {
                findings.Add(new Finding { Severity = "NOTE", Rule = "asmdef", File = file, Line = 1, Symbol = rel, Evidence = "asmdef changed but missing on disk" });
                continue;
            }

            JsonDocument doc;
            try { doc = JsonDocument.Parse(File.ReadAllText(full)); }
            catch (Exception ex)
            {
                findings.Add(new Finding { Severity = "BUG", Rule = "asmdef-invalid-json", File = file, Line = 1, Symbol = rel, Evidence = ex.Message });
                continue;
            }

            using (doc)
            {
                var rootEl = doc.RootElement;
                string GetStr(string prop) => rootEl.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
                List<string> GetArr(string prop)
                {
                    if (!rootEl.TryGetProperty(prop, out var v) || v.ValueKind != JsonValueKind.Array) return new List<string>();
                    return v.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList();
                }

                var name = GetStr("name");
                bool isEditorTest = name.StartsWith("Zombera.Tests.", StringComparison.Ordinal);
                if (!isEditorTest) continue;
                checkedAsmdefs++;

                var include = GetArr("includePlatforms");
                if (include.Count == 0 || include.Any(p => p != "Editor"))
                {
                    findings.Add(F(file, 1, "asmdef-platform", name,
                        "includePlatforms = [" + string.Join(", ", include) + "]",
                        "EditMode test assembly must be Editor-only; otherwise it ships in the player build"));
                }

                if (!GetArr("defineConstraints").Contains("UNITY_INCLUDE_TESTS"))
                {
                    findings.Add(F(file, 1, "asmdef-define", name, "defineConstraints does not contain UNITY_INCLUDE_TESTS",
                        "test asmdef must be excluded unless the test framework is present"));
                }

                bool overrideRefs = rootEl.TryGetProperty("overrideReferences", out var or) && or.ValueKind == JsonValueKind.True;
                bool hasNunit = GetArr("precompiledReferences").Contains("nunit.framework.dll");
                bool optionalTests = GetArr("optionalUnityReferences").Contains("TestAssemblies");
                if (!((overrideRefs && hasNunit) || optionalTests))
                {
                    findings.Add(F(file, 1, "asmdef-nunit", name,
                        $"overrideReferences={overrideRefs}, precompiledReferences=[{string.Join(", ", GetArr("precompiledReferences"))}], optionalUnityReferences=[{string.Join(", ", GetArr("optionalUnityReferences"))}]",
                        "must reference nunit.framework.dll (overrideReferences) or TestAssemblies (optionalUnityReferences)"));
                }

                if (!GetArr("references").Contains("UnityEngine.TestRunner") ||
                    !GetArr("references").Contains("UnityEditor.TestRunner"))
                {
                    findings.Add(F(file, 1, "asmdef-testrunner", name,
                        "references = [" + string.Join(", ", GetArr("references")) + "]",
                        "EditMode tests need both UnityEngine.TestRunner and UnityEditor.TestRunner"));
                }

                var missing = GetArr("references").Where(r => !names.Contains(r)).ToList();
                foreach (var r in missing)
                {
                    findings.Add(F(file, 1, "asmdef-reference-missing", name, "references \"" + r + "\"",
                        "no asmdef with this name exists under Assets/, Packages/ or Library/PackageCache"));
                }

                if (existing.Count > 0)
                {
                    var template = existing[0];
                    foreach (var prop in new[] { "autoReferenced", "noEngineReferences", "allowUnsafeCode" })
                    {
                        var mine = rootEl.TryGetProperty(prop, out var m) ? m.GetRawText() : "(absent)";
                        var theirs = template.TryGetProperty(prop, out var t) ? t.GetRawText() : "(absent)";
                        if (mine != theirs)
                        {
                            findings.Add(new Finding
                            {
                                Severity = "NOTE", Rule = "asmdef-shape", File = file, Line = 1, Symbol = name,
                                Evidence = $"{prop}: ours={mine}, existing EditMode test asmdef={theirs}",
                                Why = "differs from every other EditMode test asmdef in the project"
                            });
                        }
                    }
                }
            }
        }

        return findings;
    }

    private static Finding F(string file, int line, string rule, string symbol, string evidence, string why) =>
        new() { Severity = "RISK", Rule = rule, File = file, Line = line, Symbol = symbol, Evidence = evidence, Why = why };

    private static HashSet<string> KnownAsmdefNames(string root, IEnumerable<string> packageCaches)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dir in new[] { "Assets", "Packages" })
        {
            var full = Path.Combine(root, dir);
            if (!Directory.Exists(full)) continue;
            foreach (var f in Directory.EnumerateFiles(full, "*.asmdef", SearchOption.AllDirectories)) AddName(f, names);
        }

        // Package-provided assemblies (UnityEngine.TestRunner, UnityEditor.TestRunner, …) live in the package cache.
        foreach (var cache in packageCaches.Where(Directory.Exists))
        {
            foreach (var pkg in Directory.EnumerateDirectories(cache))
            {
                foreach (var sub in Directory.EnumerateDirectories(pkg))
                {
                    if (Path.GetFileName(sub).EndsWith("~", StringComparison.Ordinal)) continue;
                    foreach (var f in Directory.EnumerateFiles(sub, "*.asmdef", SearchOption.AllDirectories)) AddName(f, names);
                }
            }
        }
        return names;
    }

    private static void AddName(string file, HashSet<string> names)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                names.Add(n.GetString()!);
        }
        catch { /* malformed asmdef is reported elsewhere */ }
    }

    private static List<JsonElement> ExistingTestAsmdefs(string root)
    {
        var list = new List<JsonElement>();
        var tests = Path.Combine(root, "Assets", "Tests");
        if (!Directory.Exists(tests)) return list;
        foreach (var f in Directory.EnumerateFiles(tests, "*.asmdef", SearchOption.AllDirectories))
        {
            if (f.Contains("EditMode\\Outbreak") || f.Contains("EditMode\\Traffic")) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(f));
                list.Add(doc.RootElement.Clone());
            }
            catch { }
        }
        return list;
    }
}

