using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace WionAgent.ControlPlane.ArchitectureTests;

internal sealed record StyleFinding(
    string Id,
    string Path,
    int Line,
    int Column,
    string Expected,
    string Actual,
    bool Review = false)
{
    public override string ToString() => $"{Path}({Line},{Column}) {Id}: expected {Expected}, found {Actual}";
}

internal sealed class ControlPlaneStyleInspector(
    SyntaxTree tree,
    SemanticModel? semantic = null)
{
    private readonly SourceText text = tree.GetText();

    private readonly List<StyleFinding> findings = [];

    internal IReadOnlyList<StyleFinding> Inspect()
    {
        var root = tree.GetRoot();
        var nodes = root.DescendantNodes().ToArray();
        var trivia = root.DescendantTrivia(descendIntoTrivia: true).ToArray();

        InspectLines(root);
        InspectComments(trivia);
        new StyleLayout(this, text).Inspect(nodes);
        new SliceConventions(this, tree.FilePath, semantic).Inspect(nodes);

        return findings.OrderBy(finding => finding.Line)
            .ThenBy(finding => finding.Column)
            .ThenBy(finding => finding.Id, StringComparer.Ordinal)
            .ToArray();
    }

    internal void Report(
        string id,
        int offset,
        string expected,
        string actual,
        bool review = false)
    {
        var position = text.Lines.GetLinePosition(offset);
        findings.Add(new StyleFinding(id, tree.FilePath, position.Line + 1, position.Character + 1,
            expected, actual, review));
    }

    private void InspectLines(SyntaxNode root)
    {
        var literals = root.DescendantTokens().Where(token => token.Kind() is
            SyntaxKind.StringLiteralToken or SyntaxKind.Utf8StringLiteralToken or
            SyntaxKind.SingleLineRawStringLiteralToken or SyntaxKind.MultiLineRawStringLiteralToken or
            SyntaxKind.Utf8SingleLineRawStringLiteralToken or SyntaxKind.Utf8MultiLineRawStringLiteralToken or
            SyntaxKind.InterpolatedStringTextToken)
            .ToLookup(token => text.Lines.GetLineFromPosition(token.SpanStart).LineNumber);
        var multiline = literals.SelectMany(group => group)
            .Where(token => text.Lines.GetLineFromPosition(token.Span.End - 1).LineNumber >
                text.Lines.GetLineFromPosition(token.SpanStart).LineNumber)
            .ToArray();

        foreach (var line in text.Lines)
        {
            var content = line.ToString();
            var indent = content.Length - content.TrimStart().Length;
            if (content.AsSpan(0, indent).Contains('\t'))
            {
                Report("F07", line.Start, "indentation with spaces", "an indentation tab");
            }

            var trimmed = content.TrimEnd();
            if (trimmed.Length != content.Length)
            {
                Report("F07", line.Start + trimmed.Length, "a clean line ending", "trailing whitespace");
            }

            if (content.Length > 120 && !literals[line.LineNumber].Concat(multiline)
                .Any(token => OwnsLongLiteral(token, line)))
            {
                Report("F11", line.Start + 120, "at most 120 columns", $"{content.Length} columns");
            }
        }

        if (text.Length > 0 && text[^1] != '\n')
        {
            Report("F07", text.Length, "a final newline", "end of file without newline");
        }
    }

    private static bool OwnsLongLiteral(
        SyntaxToken token,
        TextLine line)
    {
        var overlap = token.Span.Intersection(line.Span);
        return overlap is { Length: > 0 } part &&
            part.End - line.Start > 120 &&
            line.Span.Length - part.Length <= 120;
    }

    private void InspectComments(IEnumerable<SyntaxTrivia> trivia)
    {
        foreach (var item in trivia.Where(item => item.Kind() is
                     SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia or
                     SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia))
        {
            var first = text.Lines.GetLineFromPosition(item.SpanStart).LineNumber;
            var last = text.Lines.GetLineFromPosition(item.Span.End - 1).LineNumber;
            for (var number = first; number <= last; number++)
            {
                var line = text.Lines[number];
                var length = Math.Min(item.Span.End, line.End) - line.Start;
                if (length > 100)
                {
                    Report("F02", line.Start + 100, "comment within 100 columns", $"{length} columns");
                }
            }

            if (item.GetStructure() is DocumentationCommentTriviaSyntax xml)
            {
                InspectSummary(xml);
            }
        }
    }

    private void InspectSummary(DocumentationCommentTriviaSyntax comment)
    {
        foreach (var summary in comment.DescendantNodes().OfType<XmlElementSyntax>()
                     .Where(element => element.StartTag.Name.LocalName.ValueText == "summary"))
        {
            var open = text.Lines.GetLineFromPosition(summary.StartTag.Span.End - 1);
            var close = text.Lines.GetLineFromPosition(summary.EndTag.SpanStart);
            var afterOpen = text.ToString(TextSpan.FromBounds(summary.StartTag.Span.End, open.End));
            var beforeClose = text.ToString(TextSpan.FromBounds(close.Start, summary.EndTag.SpanStart))
                .TrimStart().TrimStart('/', '*');
            if (open.LineNumber == close.LineNumber || !string.IsNullOrWhiteSpace(afterOpen) ||
                !string.IsNullOrWhiteSpace(beforeClose))
            {
                Report("F01", summary.StartTag.SpanStart,
                    "summary tags and description on separate lines", "inline summary");
            }
        }
    }
}
