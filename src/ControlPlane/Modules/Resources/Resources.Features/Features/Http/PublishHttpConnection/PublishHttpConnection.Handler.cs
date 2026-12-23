using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.ControlPlane.Resources.Infrastructure;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;
using System.Text;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Tasks;
using WionAgent.Runtime.Abstractions;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IPublishHttpConnectionHandler : IHandler
{
    Task<Result<HttpConnectionPublication>> HandleAsync(
        HttpConnectionDefinition request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class PublishHttpConnectionHandler(
    ResourcesDbContext context,
    IResourceAdministration administration) : IPublishHttpConnectionHandler
{
    public async Task<Result<HttpConnectionPublication>> HandleAsync(
        HttpConnectionDefinition request,
        string actor,
        CancellationToken cancellationToken)
    {
        var prepared = request.PreparePublication(context.Scope);
        if (!prepared.IsSuccess)
        {
            return Result<HttpConnectionPublication>.Failure(prepared.Error!);
        }

        var version = prepared.Value;
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, administration, actor, cancellationToken))
        {
            return Result<HttpConnectionPublication>.Failure(ResourceErrors.AdminRequired);
        }

        await context.LockProjectAsync(transaction, cancellationToken);
        var revision = await StageConnectionAsync(version, request.Name, actor, cancellationToken);
        if (revision is null)
        {
            return Result<HttpConnectionPublication>.Failure(ResourceRevision.Conflict);
        }

        var operations = await context.StageOperationsAsync(
            version.VersionId, request.Reference, request.Operations, actor, cancellationToken);
        if (!operations.IsSuccess)
        {
            return Result<HttpConnectionPublication>.Failure(operations.Error!);
        }

        var committed = await context.CommitResourceAsync(
            transaction, cancellationToken, HttpPublicationMappingExtensions.UniqueConstraints);
        return committed.IsSuccess
            ? Result<HttpConnectionPublication>.Success(new(
                version.ConnectionId, version.VersionId, version.Digest, revision.Value))
            : Result<HttpConnectionPublication>.Failure(committed.Error!);
    }

    private async Task<long?> StageConnectionAsync(
        HttpConnectionVersionsRow version,
        string name,
        string actor,
        CancellationToken cancellationToken)
    {
        var connection = await context.Set<HttpConnectionsRow>()
            .AsNoTracking()
            .Where(row => row.Id == version.ConnectionId || row.Name == name)
            .Select(row => new { row.Id, row.Name, row.Revision })
            .FirstOrDefaultAsync(cancellationToken);
        if (connection is not null && (connection.Id != version.ConnectionId || connection.Name != name))
        {
            return null;
        }

        var revision = connection?.Revision ?? 1;
        if (connection is null)
        {
            context.Add(new HttpConnectionsRow
            {
                Org = version.Org,
                Project = version.Project,
                Id = version.ConnectionId,
                Name = name,
                Enabled = true,
                Revision = revision
            });
        }

        var existing = await context.Set<HttpConnectionVersionsRow>()
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.VersionId == version.VersionId ||
                row.ConnectionId == version.ConnectionId && row.Version == version.Version, cancellationToken);
        if (existing is not null)
        {
            return existing.ConnectionId == version.ConnectionId && existing.VersionId == version.VersionId &&
                DeclarativeTaskStore.DecodeConnection(
                    existing.VersionId, existing.Digest, existing.CanonicalJson) != null
                    ? revision
                    : null;
        }

        context.Add(version);
        context.AppendAudit(actor, "http.connection.published", version.VersionId, revision);
        return revision;
    }
}
