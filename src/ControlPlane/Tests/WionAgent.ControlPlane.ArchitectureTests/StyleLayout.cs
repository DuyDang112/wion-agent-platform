using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace WionAgent.ControlPlane.ArchitectureTests;

internal sealed class StyleLayout(
    ControlPlaneStyleInspector inspector,
    SourceText text)
{
    internal void Inspect(IEnumerable<SyntaxNode> nodes)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case IfStatementSyntax conditional:
                    CheckBody(conditional.Statement, conditional.CloseParenToken);
                    CheckGuard(conditional);
                    break;
                case ElseClauseSyntax alternative when alternative.Statement is not IfStatementSyntax:
                    CheckBody(alternative.Statement, alternative.ElseKeyword);
                    break;
                case ForStatementSyntax loop:
                    CheckBody(loop.Statement, loop.CloseParenToken);
                    break;
                case CommonForEachStatementSyntax loop:
                    CheckBody(loop.Statement, loop.CloseParenToken);
                    break;
                case WhileStatementSyntax loop:
                    CheckBody(loop.Statement, loop.CloseParenToken);
                    break;
                case DoStatementSyntax loop:
                    CheckBody(loop.Statement, loop.DoKeyword);
                    break;
                case UsingStatementSyntax resource when resource.Statement is not UsingStatementSyntax:
                    CheckBody(resource.Statement, resource.CloseParenToken);
                    break;
                case LockStatementSyntax gate:
                    CheckBody(gate.Statement, gate.CloseParenToken);
                    break;
                case ParameterListSyntax parameters when parameters.Parent is
                    BaseMethodDeclarationSyntax or TypeDeclarationSyntax or DelegateDeclarationSyntax:
                    CheckParameters(parameters);
                    break;
                case TypeDeclarationSyntax type:
                    CheckMembers(type.Members);
                    break;
                case BaseNamespaceDeclarationSyntax scope:
                    CheckMembers(scope.Members);
                    break;
            }
        }
    }

    private int Line(int position) => text.Lines.GetLineFromPosition(position).LineNumber;

    private int BlankLines(
        int first,
        int last) => Enumerable.Range(first + 1, Math.Max(0, last - first - 1))
        .Count(index => string.IsNullOrWhiteSpace(text.Lines[index].ToString()));

    private void CheckBody(
        StatementSyntax statement,
        SyntaxToken header)
    {
        if (statement is not BlockSyntax body)
        {
            inspector.Report("F03", statement.SpanStart, "a braced control-flow body", "an unbraced statement");
            return;
        }

        if (Line(body.OpenBraceToken.SpanStart) == Line(header.SpanStart) ||
            Line(body.CloseBraceToken.SpanStart) == Line(body.OpenBraceToken.SpanStart))
        {
            inspector.Report("F03", body.OpenBraceToken.SpanStart, "Allman braces", "same-line braces");
        }
    }

    private void CheckGuard(IfStatementSyntax conditional)
    {
        if (conditional.Else is not null || conditional.Parent is not BlockSyntax outer ||
            !IsGuardExit(conditional.Statement))
        {
            return;
        }

        var next = outer.Statements.IndexOf(conditional) + 1;
        if (next < outer.Statements.Count &&
            BlankLines(Line(conditional.Span.End - 1), Line(outer.Statements[next].SpanStart)) != 1)
        {
            inspector.Report("F04", outer.Statements[next].SpanStart,
                "one blank line after a guard", "different guard spacing");
        }
    }

    private static bool IsGuardExit(StatementSyntax body)
    {
        if (body is BlockSyntax { Statements.Count: 1 } block)
        {
            body = block.Statements[0];
        }

        return body is ReturnStatementSyntax or ThrowStatementSyntax or ContinueStatementSyntax or BreakStatementSyntax;
    }

    private void CheckParameters(ParameterListSyntax list)
    {
        if (list.Parameters.Count < 2)
        {
            return;
        }

        var previous = Line(list.OpenParenToken.SpanStart);
        foreach (var parameter in list.Parameters)
        {
            if (Line(parameter.SpanStart) <= previous)
            {
                inspector.Report("F05", parameter.SpanStart,
                    "one declared parameter per line following the opening parenthesis", "a shared parameter line");
            }

            previous = Line(parameter.Span.End - 1);
        }
    }

    private void CheckMembers(SyntaxList<MemberDeclarationSyntax> members)
    {
        for (var index = 1; index < members.Count; index++)
        {
            var member = members[index];
            var docs = member.GetLeadingTrivia().FirstOrDefault(trivia => trivia.Kind() is
                SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia);
            var start = docs.RawKind == 0 ? member.SpanStart : docs.FullSpan.Start;
            var blanks = BlankLines(Line(members[index - 1].Span.End - 1), Line(start));
            if (blanks != 1)
            {
                inspector.Report("F13", start, "one blank line between members", $"{blanks} blank lines");
            }
        }
    }
}
