using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace SpawnGuardAudit;

/// <summary>Textual OutbreakGate dominance rules. No semantic model: everything here is syntax.</summary>
public static class GuardRules
{
    private static readonly Regex GateReference = new(
        @"^(?:global::)?(?:[A-Za-z_][A-Za-z0-9_]*\.)*OutbreakGate\.AllowsSpawning$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Compact(string text)
    {
        Span<char> buffer = text.Length <= 256 ? stackalloc char[text.Length] : new char[text.Length];
        var length = 0;
        foreach (var c in text)
            if (!char.IsWhiteSpace(c))
                buffer[length++] = c;
        return new string(buffer[..length]);
    }

    private static string StripOuterParentheses(string text)
    {
        while (text.Length > 2 && text[0] == '(' && text[^1] == ')')
        {
            var depth = 0;
            var balanced = true;
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '(') depth++;
                else if (text[i] == ')') depth--;
                if (depth == 0 && i < text.Length - 1)
                {
                    balanced = false;
                    break;
                }
            }

            if (!balanced) break;
            text = text[1..^1];
        }

        return text;
    }

    public static bool IsGateReference(string compacted) => GateReference.IsMatch(compacted);

    public static bool IsNegatedGate(ExpressionSyntax expression)
    {
        var text = StripOuterParentheses(Compact(expression.ToString()));
        if (!text.Contains("OutbreakGate.AllowsSpawning", StringComparison.Ordinal)) return false;

        if (text.StartsWith('!')) return IsGateReference(StripOuterParentheses(text[1..]));
        if (text.EndsWith("==false", StringComparison.Ordinal))
            return IsGateReference(StripOuterParentheses(text[..^7]));
        if (text.StartsWith("false==", StringComparison.Ordinal))
            return IsGateReference(StripOuterParentheses(text[7..]));
        if (text.EndsWith("!=true", StringComparison.Ordinal))
            return IsGateReference(StripOuterParentheses(text[..^6]));
        if (text.StartsWith("true!=", StringComparison.Ordinal))
            return IsGateReference(StripOuterParentheses(text[6..]));
        return false;
    }

    public static bool IsPositiveGate(ExpressionSyntax expression)
    {
        var text = StripOuterParentheses(Compact(expression.ToString()));
        if (IsGateReference(text)) return true;
        if (text.EndsWith("==true", StringComparison.Ordinal))
            return IsGateReference(StripOuterParentheses(text[..^6]));
        if (text.StartsWith("true==", StringComparison.Ordinal))
            return IsGateReference(StripOuterParentheses(text[6..]));
        return false;
    }

    public static bool AlwaysExits(StatementSyntax? statement) => statement switch
    {
        null => false,
        ReturnStatementSyntax => true,
        ThrowStatementSyntax => true,
        YieldStatementSyntax yieldStatement when yieldStatement.Kind() == SyntaxKind.YieldBreakStatement => true,
        BreakStatementSyntax => true,
        ContinueStatementSyntax => true,
        BlockSyntax block => block.Statements.Count > 0 && AlwaysExits(block.Statements[^1]),
        IfStatementSyntax conditional => conditional.Else != null &&
                                         AlwaysExits(conditional.Statement) &&
                                         AlwaysExits(conditional.Else.Statement),
        CheckedStatementSyntax checkedStatement => AlwaysExits(checkedStatement.Block),
        UnsafeStatementSyntax unsafeStatement => AlwaysExits(unsafeStatement.Block),
        _ => false
    };

    public static bool IsGateGuard(IfStatementSyntax conditional) =>
        IsNegatedGate(conditional.Condition) && AlwaysExits(conditional.Statement);

    public static bool IsDominatedByGate(SyntaxNode node, out string detail)
    {
        detail = "";
        var child = node;
        for (var parent = node.Parent; parent != null; child = parent, parent = parent.Parent)
        {
            if (parent is BlockSyntax block)
            {
                var index = child is StatementSyntax statement ? block.Statements.IndexOf(statement) : -1;
                for (var i = 0; i < index; i++)
                {
                    if (block.Statements[i] is IfStatementSyntax guard && IsGateGuard(guard))
                    {
                        detail = $"early exit at line {LineOf(guard)}";
                        return true;
                    }
                }
            }
            else if (parent is SwitchSectionSyntax section)
            {
                var index = child is StatementSyntax statement ? section.Statements.IndexOf(statement) : -1;
                for (var i = 0; i < index; i++)
                {
                    if (section.Statements[i] is IfStatementSyntax guard && IsGateGuard(guard))
                    {
                        detail = $"early exit at line {LineOf(guard)}";
                        return true;
                    }
                }
            }
            else if (parent is IfStatementSyntax conditional)
            {
                if (child == conditional.Statement && IsPositiveGate(conditional.Condition))
                {
                    detail = $"positive gate at line {LineOf(conditional)}";
                    return true;
                }

                if (child == conditional.Else && IsNegatedGate(conditional.Condition) &&
                    AlwaysExits(conditional.Statement))
                {
                    detail = $"negative gate with exiting then-branch at line {LineOf(conditional)}";
                    return true;
                }
            }
            else if (parent is ConditionalExpressionSyntax ternary && child == ternary.WhenTrue &&
                     IsPositiveGate(ternary.Condition))
            {
                detail = $"positive gate ternary at line {LineOf(ternary)}";
                return true;
            }

            if (parent is MethodDeclarationSyntax or LocalFunctionStatementSyntax or
                AnonymousFunctionExpressionSyntax)
                break;
        }

        return false;
    }

    public static bool IsGuardedEntry(MethodUnit unit)
    {
        if (unit.Kind is not ("method" or "local")) return false;
        if (unit.Body is not BlockSyntax block) return false;

        foreach (var statement in block.Statements)
        {
            if (statement is IfStatementSyntax conditional && IsGateGuard(conditional)) return true;

            var allowedPrefix = statement is LocalDeclarationStatementSyntax ||
                                (statement is IfStatementSyntax prefix && AlwaysExits(prefix.Statement)) ||
                                statement is EmptyStatementSyntax;
            if (!allowedPrefix) return false;
        }

        return false;
    }

    private static int LineOf(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
}
