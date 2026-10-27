using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Lint;

/// <summary>
/// SonarSource cognitive complexity for one method / accessor / local function.
/// Increments: if/else-if/else/ternary/switch/loop/catch/goto/labelled break-continue (+1 each),
/// +1 per nesting level for those structures, +1 per sequence of like logical operators,
/// +1 once when the method recurses. Parentheses do not break an operator sequence.
/// </summary>
internal sealed class Cognitive
{
    private int _score;
    private readonly string _methodName;

    private Cognitive(string methodName) => _methodName = methodName;

    public static int Score(SyntaxNode node, string methodName)
    {
        var walker = new Cognitive(methodName);
        switch (node)
        {
            case BaseMethodDeclarationSyntax m:
                walker.Visit(m.Body, 0);
                if (m.ExpressionBody != null) walker.Visit(m.ExpressionBody.Expression, 0);
                break;
            case AccessorDeclarationSyntax a:
                walker.Visit(a.Body, 0);
                if (a.ExpressionBody != null) walker.Visit(a.ExpressionBody.Expression, 0);
                break;
            case LocalFunctionStatementSyntax lf:
                walker.Visit(lf.Body, 0);
                if (lf.ExpressionBody != null) walker.Visit(lf.ExpressionBody.Expression, 0);
                break;
            case ArrowExpressionClauseSyntax arrow:
                walker.Visit(arrow.Expression, 0);
                break;
            default:
                walker.Visit(node, 0);
                break;
        }
        if (walker.Recurses(node)) walker._score += 1;
        return walker._score;
    }

    public static string NameOf(SyntaxNode node) => node switch
    {
        MethodDeclarationSyntax m => m.Identifier.ValueText,
        ConstructorDeclarationSyntax c => ".ctor",
        DestructorDeclarationSyntax d => "~" + d.Identifier.ValueText,
        OperatorDeclarationSyntax o => "operator" + o.OperatorToken.ValueText,
        ConversionOperatorDeclarationSyntax co => "operator" + co.Type,
        LocalFunctionStatementSyntax lf => lf.Identifier.ValueText,
        AccessorDeclarationSyntax a => a.Keyword.ValueText,
        _ => node.Kind().ToString()
    };

    private bool Recurses(SyntaxNode node)
    {
        if (_methodName.Length == 0 || _methodName.StartsWith(".", StringComparison.Ordinal)) return false;
        foreach (var inv in node.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (inv.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == _methodName) return true;
            if (inv.Expression is MemberAccessExpressionSyntax ma &&
                ma.Expression is ThisExpressionSyntax &&
                ma.Name.Identifier.ValueText == _methodName) return true;
        }
        return false;
    }

    private void Visit(SyntaxNode? node, int nesting)
    {
        if (node == null) return;
        switch (node)
        {
            case BaseMethodDeclarationSyntax:
            case LocalFunctionStatementSyntax:
                return; // nested functions are scored on their own

            case AnonymousFunctionExpressionSyntax af:
                Visit(af.Body, nesting);
                return;

            case IfStatementSyntax s:
                VisitIf(s, nesting);
                return;

            case ElseClauseSyntax s:
                Visit(s.Statement, nesting + 1);
                return;

            case ForStatementSyntax s:
                _score += 1 + nesting;
                VisitExpr(s.Declaration, nesting);
                VisitExpr(s.Condition, nesting);
                foreach (var inc in s.Incrementors) VisitExpr(inc, nesting);
                Visit(s.Statement, nesting + 1);
                return;

            case CommonForEachStatementSyntax s:
                _score += 1 + nesting;
                VisitExpr(s.Expression, nesting);
                Visit(s.Statement, nesting + 1);
                return;

            case WhileStatementSyntax s:
                _score += 1 + nesting;
                VisitExpr(s.Condition, nesting);
                Visit(s.Statement, nesting + 1);
                return;

            case DoStatementSyntax s:
                _score += 1 + nesting;
                VisitExpr(s.Condition, nesting);
                Visit(s.Statement, nesting + 1);
                return;

            case SwitchStatementSyntax s:
                _score += 1 + nesting;
                VisitExpr(s.Expression, nesting);
                foreach (var section in s.Sections) Visit(section, nesting + 1);
                return;

            case SwitchExpressionSyntax s:
                _score += 1 + nesting;
                VisitExpr(s.GoverningExpression, nesting);
                foreach (var arm in s.Arms) Visit(arm, nesting + 1);
                return;

            case CatchClauseSyntax s:
                _score += 1 + nesting;
                VisitExpr(s.Filter, nesting);
                Visit(s.Block, nesting + 1);
                return;

            case ConditionalExpressionSyntax s:
                _score += 1 + nesting;
                VisitExpr(s.Condition, nesting);
                VisitExpr(s.WhenTrue, nesting + 1);
                VisitExpr(s.WhenFalse, nesting + 1);
                return;

            case BinaryExpressionSyntax b when IsLogical(b):
                AddLogical(b, nesting);
                return;

            case GotoStatementSyntax:
                _score += 1;
                break; // visits the optional case/expression as a normal child

            // C# has no labelled break/continue (only goto), so neither is a linear-flow break.
            case BreakStatementSyntax:
            case ContinueStatementSyntax:
                return;

            case LabeledStatementSyntax s:
                Visit(s.Statement, nesting);
                return;
        }

        foreach (var child in node.ChildNodes()) Visit(child, nesting);
    }

    private void VisitIf(IfStatementSyntax s, int nesting)
    {
        bool isElseIf = s.Parent is ElseClauseSyntax;
        _score += isElseIf ? 1 : 1 + nesting;
        VisitExpr(s.Condition, nesting);
        Visit(s.Statement, nesting + 1);

        if (s.Else == null) return;
        if (s.Else.Statement is IfStatementSyntax next) VisitIf(next, nesting); // else-if: flat +1
        else
        {
            _score += 1;
            Visit(s.Else.Statement, nesting + 1);
        }
    }

    private static bool IsLogical(BinaryExpressionSyntax b) =>
        b.IsKind(SyntaxKind.LogicalAndExpression) || b.IsKind(SyntaxKind.LogicalOrExpression);

    private void AddLogical(BinaryExpressionSyntax binary, int nesting)
    {
        var ops = new List<SyntaxKind>();
        FlattenLogical(binary, ops);
        SyntaxKind prev = SyntaxKind.None;
        foreach (var op in ops)
        {
            if (op != prev) _score += 1;
            prev = op;
        }
        VisitLogicalLeaves(binary, nesting);
    }

    private static void FlattenLogical(ExpressionSyntax? expression, List<SyntaxKind> ops)
    {
        switch (expression)
        {
            case ParenthesizedExpressionSyntax p:
                FlattenLogical(p.Expression, ops);
                return;
            case BinaryExpressionSyntax b when IsLogical(b):
                FlattenLogical(b.Left, ops);
                ops.Add(b.Kind());
                FlattenLogical(b.Right, ops);
                return;
        }
    }

    private void VisitLogicalLeaves(ExpressionSyntax? expression, int nesting)
    {
        switch (expression)
        {
            case ParenthesizedExpressionSyntax p when HasLogical(p.Expression):
                VisitLogicalLeaves(p.Expression, nesting);
                return;
            case BinaryExpressionSyntax b when IsLogical(b):
                VisitLogicalLeaves(b.Left, nesting);
                VisitLogicalLeaves(b.Right, nesting);
                return;
            case null:
                return;
            default:
                Visit(expression, nesting);
                return;
        }
    }

    private static bool HasLogical(ExpressionSyntax? expression) => expression is BinaryExpressionSyntax b && IsLogical(b);

    private void VisitExpr(SyntaxNode? node, int nesting)
    {
        if (node == null) return;
        Visit(node, nesting);
    }
}



