using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ISetHttpConnectionStateHandler : IHandler
{
    Task<Result<RevisionResponse>> HandleAsync(
        Guid id,
        SetHttpConnectionState request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetHttpConnectionStateHandler(GovernanceDbContext context) : ISetHttpConnectionStateHandler
{
    public async Task<Result<RevisionResponse>> HandleAsync(
        Guid id,
        SetHttpConnectionState request,
        string actor,
        CancellationToken cancellationToken)
    {
        if (id == Guid.Empty)
        {
            return Result<RevisionResponse>.Failure(GovernanceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken))
        {
            return Result<RevisionResponse>.Failure(GovernanceErrors.AdminRequired);
        }

        await context.LockProjectPolicyAsync(transaction, cancellationToken);
        var row = await context.Set<HttpConnectionsRow>()
            .SingleOrDefaultAsync(
                row => row.Id == id && row.Revision == request.ExpectedRevision,
                cancellationToken);
        if (row is null)
        {
            return Result<RevisionResponse>.Failure(GovernanceErrors.Conflict);
        }

        row.Revision++;
        row.Enabled = request.Enabled;
        context.Audit(actor, "http.connection.state", id, row.Revision);

        var committed = await context.CommitAsync(transaction, cancellationToken);
        return committed.IsSuccess
            ? Result<RevisionResponse>.Success(new(row.Revision))
            : Result<RevisionResponse>.Failure(committed.Error!);
    }
}
