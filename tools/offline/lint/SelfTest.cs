using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Lint;

internal static class SelfTest
{
    /// <summary>Five hand-scored methods. Expected values are the SonarSource score computed by hand (see report).</summary>
    public const string Samples = """
        using System;
        class Samples
        {
            int Sample1(bool b)
            {
                if (b) { return 1; }
                else { return 2; }
            }

            void Sample2(int[] xs, bool b, bool c)
            {
                foreach (var x in xs)
                {
                    if (b && c)
                    {
                        if (x > 0) { return; }
                    }
                }
            }

            int Sample3(int v)
            {
                try
                {
                    switch (v)
                    {
                        case 1:
                            return v > 0 ? 1 : 2;
                        default:
                            return 0;
                    }
                }
                catch (Exception)
                {
                    return -1;
                }
            }

            bool Sample4(bool a, bool b, bool c, bool d)
            {
                return (a && b) || (c && d);
            }

            int Sample5(int n, bool b)
            {
                for (int i = 0; i < n; i++)
                {
                    if (b)
                    {
                        if (n > 10) { goto done; }
                        else if (n > 5) { break; }
                    }
                }
            done:
                return Sample5(n - 1, b);
            }
        }
        """;

    public static readonly (string Name, int Expected)[] Expected =
    {
        ("Sample1", 2),   // if 1 + else 1
        ("Sample2", 7),   // loop 1; if&& (1+1) + sequence 1; nested if (1+2)
        ("Sample3", 4),   // switch 1; ternary (1+1); catch (1+0)
        ("Sample4", 3),   // sequences && , || , &&  -> 3
        ("Sample5", 9)    // loop 1; if 2; if 3; goto 1; else-if 1; recursion 1
    };

    public static List<(string Name, int Expected, int Actual)> Run()
    {
        var tree = CSharpSyntaxTree.ParseText(Samples, Corpus.Options, "selftest-samples.cs");
        var methods = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .ToDictionary(m => m.Identifier.ValueText, m => m);
        var results = new List<(string, int, int)>();
        foreach (var (name, expected) in Expected)
        {
            int actual = methods.TryGetValue(name, out var m) ? Cognitive.Score(m, name) : -1;
            results.Add((name, expected, actual));
        }
        return results;
    }

    /// <summary>
    /// Positive control for serialized-field preservation: one field removed and one field retyped from HEAD to
    /// worktree must produce exactly those two findings, so a real 0 on the change set means "checked and clean".
    /// </summary>
    public static bool FieldPreservationControl()
    {
        const string head = """
            using UnityEngine;
            namespace N
            {
                public class C : MonoBehaviour
                {
                    [SerializeField] private int a;
                    [SerializeField] private string b;
                }
            }
            """;
        const string ours = """
            using UnityEngine;
            namespace N
            {
                public class C : MonoBehaviour
                {
                    [SerializeField] private int b;
                }
            }
            """;
        var rel = "Assets/Work.cs";
        var wt = new Corpus();
        wt.Index(CSharpSyntaxTree.ParseText(ours, Corpus.Options, rel));
        var headIndex = HeadIndex.Build(wt, new[] { rel }, _ => head);
        var findings = SerializedFields.Run(wt, new[] { rel }, headIndex, out _, out _);
        return findings.Any(f => f.Rule == "serialized-field-removed" && f.Symbol == "N.C.a") &&
               findings.Any(f => f.Rule == "serialized-field-type-changed" && f.Symbol == "N.C.b") &&
               findings.Count == 2;
    }
}
