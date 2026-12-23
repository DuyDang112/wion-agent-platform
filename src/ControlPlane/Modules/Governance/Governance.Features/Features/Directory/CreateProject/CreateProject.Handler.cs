using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ICreateProjectHandler : IHandler
{
    Task<Result<CreatedDirectoryEntry>> HandleAsync(
        CreateProject request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class CreateProjectHandler(
    GovernanceDbContext organization,
    GovernanceContextFactory factory) : ICreateProjectHandler
{
    public async Task<Result<CreatedDirectoryEntry>> HandleAsync(
        CreateProject request,
        string actor,
        CancellationToken cancellationToken)
    {
        var org = organization.Scope.OrganizationId;
        await using var context = factory.Create(new ProjectScope(org, request.Id));
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken, organizationOnly: true))
        {
            return Result<CreatedDirectoryEntry>.Failure(GovernanceErrors.OrganizationDenied);
        }

        context.Add(new ProjectsRow { Org = org, Project = request.Id, Active = true });
        var inserted = await context.SaveAsync(cancellationToken, "projects_pkey");
        if (!inserted.IsSuccess)
        {
            return Result<CreatedDirectoryEntry>.Failure(inserted.Error!);
        }

        var directory = await context.StageProjectDirectoryAsync(request, cancellationToken);
        if (!directory.IsSuccess)
        {
            return Result<CreatedDirectoryEntry>.Failure(directory.Error!);
        }

        if (!await context.AssignWorkerTemplatesAsync(cancellationToken))
        {
            return Result<CreatedDirectoryEntry>.Failure(new Error(
                "worker_pool_unavailable_or_full", "Worker pool unavailable.", ErrorKind.Unavailable));
        }

        await context.SeedProjectAsync(transaction, cancellationToken);
        await context.ApplyProvisionedSettingsAsync(cancellationToken);
        context.Audit(actor, "project.created", request.Id);

        var committed = await context.CommitAsync(transaction, cancellationToken);
        return committed.IsSuccess
            ? Result<CreatedDirectoryEntry>.Success(new(request.Id, $"/v1/organizations/{org}/projects/{request.Id}"))
            : Result<CreatedDirectoryEntry>.Failure(committed.Error!);
    }
}
