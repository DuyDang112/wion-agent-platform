using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ISetMcpToolPermissionHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        Guid id,
        SetMcpPermission request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetMcpToolPermissionHandler(GovernanceDbContext context) : ISetMcpToolPermissionHandler
{
    public async Task<Result<Unit>> HandleAsync(
        Guid id,
        SetMcpPermission request,
        string actor,
        CancellationToken cancellationToken)
    {
        if (id == Guid.Empty)
        {
            return Result<Unit>.Failure(GovernanceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken))
        {
            return Result<Unit>.Failure(GovernanceErrors.AdminRequired);
        }

        await context.LockProjectPolicyAsync(transaction, cancellationToken);
        var permission = await context.Set<ToolPermissionsRow>()
            .SingleOrDefaultAsync(row => row.ToolId == id, cancellationToken);
        if (permission is null && request.ExpectedRevision == 0 &&
            await context.Set<McpToolsRow>().AnyAsync(row => row.Id == id, cancellationToken))
        {
            permission = new ToolPermissionsRow
            {
                Org = context.Scope.OrganizationId,
                Project = context.Scope.ProjectId,
                ToolId = id
            };
            context.Add(permission);
        }
        else if (permission is null || permission.Revision != request.ExpectedRevision)
        {
            return Result<Unit>.Failure(GovernanceErrors.Conflict);
        }

        permission.Enabled = request.Enabled;
        permission.Revision = request.ExpectedRevision + 1;
        context.Audit(actor, "mcp.tool.permission.changed", id);
        return await context.CommitAsync(transaction, cancellationToken, "tool_permissions_pkey");
    }
}
