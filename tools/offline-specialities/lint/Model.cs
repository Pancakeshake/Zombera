using System.Text;

namespace Lint;

/// <summary>One reported rule violation. Evidence is the source lines, <= 3.</summary>
internal sealed class Finding
{
    public string Severity = "NOTE";   // BUG | RISK | NOTE | LEGACY
    public string Rule = "";
    public string File = "";
    public int Line;
    public string Symbol = "";
    public string Evidence = "";
    public string Why = "";

    public string Format()
    {
        var sb = new StringBuilder();
        sb.Append(Severity).Append(' ').Append(Rule).Append(" - ")
          .Append(File).Append(':').Append(Line).Append("  [").Append(Symbol).Append(']');
        if (Evidence.Length > 0) sb.Append("\n    | ").Append(Evidence);
        if (Why.Length > 0) sb.Append("\n    > ").Append(Why);
        return sb.ToString();
    }
}

internal static class Fmt
{
    /// <summary>First 3 non-blank source lines of a node, trimmed, joined with " / ".</summary>
    public static string Evidence(SyntaxNodeLike node)
    {
        var lines = node.Text
            .Replace("\r\n", "\n")
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .Take(3);
        var text = string.Join(" ", lines);
        return text.Length <= 220 ? text : text.Substring(0, 220) + "...";
    }
}

/// <summary>Minimal indirection so call sites can pass either a node or raw text.</summary>
internal sealed class SyntaxNodeLike
{
    public string Text = "";

    public static SyntaxNodeLike From(Microsoft.CodeAnalysis.SyntaxNode node) => new() { Text = node.ToString() };
    public static SyntaxNodeLike From(string text) => new() { Text = text };
}
