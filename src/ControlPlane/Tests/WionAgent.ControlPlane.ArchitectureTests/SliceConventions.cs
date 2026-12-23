using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WionAgent.ControlPlane.ArchitectureTests;

internal sealed class SliceConventions(
    ControlPlaneStyleInspector inspector,
    string path,
    SemanticModel? semantic)
{
    internal void Inspect(SyntaxNode[] nodes)
    {
        var classes = nodes.OfType<ClassDeclarationSyntax>().ToArray();
        var feature = path.Replace('\\', '/').Contains("/Features/", StringComparison.Ordinal);
        var handlers = classes.Where(type => type.Identifier.ValueText.EndsWith("Handler", StringComparison.Ordinal))
            .ToArray();
        if (feature)
        {
            CheckSliceNames(nodes, classes, handlers);
            if (handlers.Length > 1)
            {
                inspector.Report("F08", handlers[1].SpanStart, "one handler implementation", "multiple handlers");
            }

            if (semantic is not null)
            {
                foreach (var node in nodes.Where(node =>
                             node is BaseObjectCreationExpressionSyntax or InvocationExpressionSyntax))
                {
                    CheckSql(node);
                }
            }
        }

        foreach (var type in classes)
        {
            var size = CountCodeLines(type);
            var largestHandler = type.Members.OfType<MethodDeclarationSyntax>()
                .Where(method => method.Identifier.ValueText == "HandleAsync")
                .Select(CountCodeLines)
                .DefaultIfEmpty()
                .Max();
            if (size > 200 || largestHandler > 60 || type.ParameterList?.Parameters.Count > 5)
            {
                inspector.Report("F12", type.Identifier.SpanStart, "a responsibility review",
                    $"{size} class lines and {largestHandler} handler lines", review: true);
            }
        }
    }

    private void CheckSliceNames(
        SyntaxNode[] nodes,
        ClassDeclarationSyntax[] classes,
        ClassDeclarationSyntax[] handlers)
    {
        var parts = Path.GetFileName(path).Split('.');
        if (parts.Length != 3 || parts[1] is not ("Handler" or "Endpoint" or "Validator" or "Mapping"))
        {
            if (handlers.Length > 0)
            {
                inspector.Report("F06", handlers[0].SpanStart, "a <UseCase>.Handler.cs file", Path.GetFileName(path));
            }

            return;
        }

        var useCase = parts[0];
        var folder = Path.GetFileName(Path.GetDirectoryName(path));
        var expected = parts[1] switch
        {
            "Validator" => useCase + "RequestValidator",
            "Mapping" => useCase + "MappingExtensions",
            _ => useCase + parts[1]
        };
        var matches = classes.Where(type => type.Identifier.ValueText == expected ||
            (parts[1] == "Endpoint" && type.Identifier.ValueText == useCase + "ApiEndpoint")).ToArray();
        var matching = matches.FirstOrDefault();
        var contract = nodes.OfType<InterfaceDeclarationSyntax>()
            .Count(type => type.Identifier.ValueText == "I" + expected &&
                type.BaseList?.Types.Any(baseType => baseType.Type.ToString() == "IHandler") == true &&
                type.Modifiers.Any(SyntaxKind.InternalKeyword));
        var validHandler = matching is not null && contract == 1 &&
            matching.Modifiers.Any(SyntaxKind.InternalKeyword) && matching.Modifiers.Any(SyntaxKind.SealedKeyword) &&
            matching.BaseList?.Types.Any(baseType => baseType.Type.ToString() == "I" + expected) == true;
        if (folder != useCase || matches.Length != 1 || (parts[1] == "Handler" && !validHandler))
        {
            inspector.Report("F06", matching?.SpanStart ?? 0,
                $"the {useCase} slice and {expected} declaration", Path.GetFileName(path));
        }
    }

    private void CheckSql(SyntaxNode node)
    {
        if (semantic!.GetSymbolInfo(node).Symbol is not IMethodSymbol method)
        {
            return;
        }

        var type = method.ContainingType.ToDisplayString();
        var ns = method.ContainingNamespace.ToDisplayString();
        if (type is "Npgsql.NpgsqlCommand" ||
            type == "Npgsql.NpgsqlConnection" && method.Name == "CreateCommand" ||
            (ns == "Microsoft.EntityFrameworkCore" && IsRawEfMethod(method.Name)))
        {
            inspector.Report("F14", node.SpanStart, "SQL in Infrastructure or shared Data",
                $"{type}.{method.Name}");
        }
    }

    private static bool IsRawEfMethod(string name) =>
        name.StartsWith("FromSql", StringComparison.Ordinal) ||
        name.StartsWith("ExecuteSql", StringComparison.Ordinal) ||
        name.StartsWith("SqlQuery", StringComparison.Ordinal);

    private static int CountCodeLines(SyntaxNode node) => node.DescendantTokens()
        .Select(token => token.GetLocation().GetLineSpan().StartLinePosition.Line)
        .Distinct()
        .Count();
}
