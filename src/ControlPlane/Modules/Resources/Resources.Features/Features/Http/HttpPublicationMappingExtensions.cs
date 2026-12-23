using System.Text;
using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.ControlPlane.Resources.Infrastructure;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Tasks;

namespace WionAgent.ControlPlane.Resources.Features;

internal static class HttpPublicationMappingExtensions
{
    internal static readonly string[] UniqueConstraints =
    [
        "http_connections_pkey",
        "http_connections_org_project_name_key",
        "http_connection_versions_pkey",
        "http_connection_versions_org_project_connection_id_version_key",
        "http_connection_versions_org_project_connection_id_version__key",
        "http_operation_versions_pkey",
        "http_operation_versions_org_project_connection_version_name_version_key",
        "http_operation_versions_org_project_connection_version_vers_key"
    ];

    internal static Error MissingVersion
    {
        get;
    } = new(
        "resource_missing_without_problem",
        "Connection version not found.",
        ErrorKind.NotFound);

    internal static Result<HttpConnectionVersionsRow> PreparePublication(
        this HttpConnectionDefinition request,
        ProjectScope scope)
    {
        try
        {
            _ = HttpConnectionRules.Validate(request);
        }
        catch (DefinitionException error)
        {
            return Result<HttpConnectionVersionsRow>.Failure(ResourceErrors.DefinitionRejected(error.Message));
        }

        if (!HttpTaskTrust.Allows(request))
        {
            return Result<HttpConnectionVersionsRow>.Failure(ResourceErrors.HttpOriginDenied);
        }

        var raw = DefinitionContent.Encode(request with
        {
            Operations = []
        });
        if (Encoding.UTF8.GetByteCount(raw) > 16_384)
        {
            return Result<HttpConnectionVersionsRow>.Failure(ResourceErrors.Invalid);
        }

        return Result<HttpConnectionVersionsRow>.Success(new HttpConnectionVersionsRow
        {
            Org = scope.OrganizationId,
            Project = scope.ProjectId,
            ConnectionId = ExecutionIdentity.Derive(scope.ProjectId, "http-connection:" + request.Name),
            VersionId = DefinitionContent.Id(raw),
            Version = request.Version,
            Digest = DefinitionContent.Digest(raw),
            CanonicalJson = raw
        });
    }

    internal static async Task<HttpConnectionDefinition?> ReadHttpVersionAsync(
        this ResourcesDbContext context,
        Guid id,
        Guid version,
        CancellationToken cancellationToken)
    {
        var snapshot = await context.Set<HttpConnectionVersionsRow>()
            .AsNoTracking()
            .Where(row => row.ConnectionId == id && row.VersionId == version)
            .Select(row => new { row.Digest, row.CanonicalJson })
            .SingleOrDefaultAsync(cancellationToken);

        return snapshot is null
            ? null
            : DeclarativeTaskStore.DecodeConnection(version, snapshot.Digest, snapshot.CanonicalJson);
    }

    internal static async Task<Result<HttpOperationPublication[]>> StageOperationsAsync(
        this ResourcesDbContext context,
        Guid versionId,
        string connectionReference,
        HttpOperationDefinition[] requests,
        string actor,
        CancellationToken cancellationToken)
    {
        var publications = requests.OrderBy(operation => operation.Name, StringComparer.Ordinal)
            .ThenBy(operation => operation.Version)
            .Select(operation => ToRow(context.Scope, versionId, connectionReference, operation))
            .ToArray();
        if (publications.Length == 0)
        {
            return Result<HttpOperationPublication[]>.Success([]);
        }

        if (publications.Any(row => Encoding.UTF8.GetByteCount(row.CanonicalJson) > 65_536))
        {
            return Result<HttpOperationPublication[]>.Failure(ResourceRevision.Conflict);
        }

        var ids = publications.Select(row => row.VersionId).ToArray();
        var names = publications.Select(row => row.Name).Distinct(StringComparer.Ordinal).ToArray();
        var versions = publications.Select(row => row.Version).Distinct().ToArray();
        var existing = await context.Set<HttpOperationVersionsRow>()
            .AsNoTracking()
            .Where(row => ids.Contains(row.VersionId) ||
                row.ConnectionVersion == versionId && names.Contains(row.Name) && versions.Contains(row.Version))
            .ToListAsync(cancellationToken);

        foreach (var row in publications)
        {
            var match = existing.Find(version => version.VersionId == row.VersionId ||
                version.ConnectionVersion == versionId && version.Name == row.Name && version.Version == row.Version);
            if (match is null)
            {
                context.Add(row);
                context.AppendAudit(actor, "http.operation.published", row.VersionId);
            }
            else if (match.VersionId != row.VersionId || match.Digest != row.Digest ||
                match.CanonicalJson != row.CanonicalJson)
            {
                return Result<HttpOperationPublication[]>.Failure(ResourceRevision.Conflict);
            }
        }

        var pins = publications.Select(row => new HttpOperationPublication(row.VersionId, row.Digest)).ToArray();
        return Result<HttpOperationPublication[]>.Success(pins);
    }

    private static HttpOperationVersionsRow ToRow(
        ProjectScope scope,
        Guid versionId,
        string connectionReference,
        HttpOperationDefinition operation)
    {
        var bound = new BoundHttpOperation(versionId, connectionReference, operation with
        {
            RequiredPathParameters = operation.RequiredPathParameters.Order(StringComparer.Ordinal).ToArray(),
            QueryParameters = operation.QueryParameters.Order(StringComparer.Ordinal).ToArray()
        });
        var pin = bound.Pin();
        return new HttpOperationVersionsRow
        {
            Org = scope.OrganizationId,
            Project = scope.ProjectId,
            VersionId = pin.Id,
            ConnectionVersion = versionId,
            Name = operation.Name,
            Version = operation.Version,
            Digest = pin.Digest,
            CanonicalJson = DefinitionContent.Encode(bound)
        };
    }
}
