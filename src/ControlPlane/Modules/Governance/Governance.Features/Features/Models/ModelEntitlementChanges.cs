using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Governance.Features;

internal static class ModelEntitlementChanges
{
    internal static async Task<Result<Unit>> ChangeModelEntitlementAsync(
        this GovernanceDbContext context,
        Guid id,
        SetModelVersionEnabled request,
        string actor,
        CancellationToken cancellationToken)
    {
        if (id == Guid.Empty || !GovernanceRules.ValidRevision(request.ExpectedRevision, create: true) ||
            request.ExpectedRevision == 0 && !request.Enabled)
        {
            return Result<Unit>.Failure(GovernanceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken))
        {
            return Result<Unit>.Failure(GovernanceErrors.AdminRequired);
        }

        var project = context.Scope.ProjectId != Guid.Empty;
        if (project)
        {
            if (!await context.Set<ProjectsRow>().AnyAsync(row => row.Active, cancellationToken))
            {
                return Result<Unit>.Failure(GovernanceErrors.Missing);
            }

            await context.LockProjectPolicyAsync(transaction, cancellationToken);
        }

        await context.LockModelAsync(transaction, id, cancellationToken);
        var changed = project
            ? await StageProjectAsync(context, id, request, cancellationToken)
            : await StageOrganizationAsync(context, id, request, cancellationToken);
        if (!changed.IsSuccess)
        {
            return Result<Unit>.Failure(changed.Error!);
        }

        context.Audit(actor, request.Enabled ? "model.entitled" : "model.revoked", id, request.ExpectedRevision + 1);
        return await context.CommitAsync(
            transaction, cancellationToken, "project_model_access_pkey", "organization_model_access_pkey");
    }

    private static async Task<Result<Unit>> StageOrganizationAsync(
        GovernanceDbContext context,
        Guid id,
        SetModelVersionEnabled request,
        CancellationToken cancellationToken)
    {
        if (request.Enabled && !await context.Set<PlatformModelCatalogRow>()
            .AnyAsync(model => model.ModelVersion == id && model.Enabled, cancellationToken))
        {
            return Result<Unit>.Failure(GovernanceErrors.Forbidden("model_parent_denied"));
        }

        var grant = await context.Set<OrganizationModelAccessRow>()
            .SingleOrDefaultAsync(row => row.ModelVersion == id, cancellationToken);
        if (grant is null && request.ExpectedRevision == 0)
        {
            grant = new OrganizationModelAccessRow { Org = context.Scope.OrganizationId, ModelVersion = id };
            context.Add(grant);
        }
        else if (grant is null || grant.Revision != request.ExpectedRevision)
        {
            return Result<Unit>.Failure(GovernanceErrors.Conflict);
        }

        grant.Enabled = request.Enabled;
        grant.Revision = request.ExpectedRevision + 1;
        return Result<Unit>.Success(default);
    }

    private static async Task<Result<Unit>> StageProjectAsync(
        GovernanceDbContext context,
        Guid id,
        SetModelVersionEnabled request,
        CancellationToken cancellationToken)
    {
        var model = request.Enabled ? await context.Set<PlatformModelCatalogRow>()
            .AsNoTracking()
            .Where(row => row.ModelVersion == id && row.Enabled &&
                context.Set<OrganizationModelAccessRow>().Any(parent => parent.ModelVersion == id && parent.Enabled))
            .SingleOrDefaultAsync(cancellationToken) : null;
        if (request.Enabled && model is null)
        {
            return Result<Unit>.Failure(GovernanceErrors.Forbidden("model_parent_denied"));
        }

        var grant = await context.Set<ProjectModelAccessRow>()
            .SingleOrDefaultAsync(row => row.ModelVersion == id, cancellationToken);
        if (grant is null && request.ExpectedRevision == 0 && model is not null)
        {
            if (!await context.CopyModelSnapshotsAsync(model, cancellationToken))
            {
                return Result<Unit>.Failure(GovernanceErrors.Conflict);
            }

            grant = new ProjectModelAccessRow
            {
                Org = context.Scope.OrganizationId,
                Project = context.Scope.ProjectId,
                ModelVersion = id,
                PriceVersion = model.PriceVersion
            };
            context.Add(grant);
        }
        else if (grant is null || grant.Revision != request.ExpectedRevision)
        {
            return Result<Unit>.Failure(GovernanceErrors.Conflict);
        }

        grant.Enabled = request.Enabled;
        grant.Revision = request.ExpectedRevision + 1;
        return Result<Unit>.Success(default);
    }
}
