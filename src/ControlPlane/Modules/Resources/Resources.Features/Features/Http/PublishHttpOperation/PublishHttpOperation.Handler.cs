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
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IPublishHttpOperationHandler : IHandler
{
    Task<Result<HttpOperationPublication>> HandleAsync(
        Guid id,
        PublishHttpOperation request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class PublishHttpOperationHandler(
    ResourcesDbContext context,
    IResourceAdministration administration) : IPublishHttpOperationHandler
{
    public async Task<Result<HttpOperationPublication>> HandleAsync(
        Guid id,
        PublishHttpOperation request,
        string actor,
        CancellationToken cancellationToken)
    {
        try
        {
            HttpConnectionRules.ValidateOperation(request.Operation);
        }
        catch (DefinitionException error)
        {
            return Result<HttpOperationPublication>.Failure(ResourceErrors.DefinitionRejected(error.Message));
        }

        if (id == Guid.Empty || request.ConnectionVersionId == Guid.Empty)
        {
            return Result<HttpOperationPublication>.Failure(ResourceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, administration, actor, cancellationToken))
        {
            return Result<HttpOperationPublication>.Failure(ResourceErrors.AdminRequired);
        }

        await context.LockProjectAsync(transaction, cancellationToken);
        var version = await context.ReadHttpVersionAsync(id, request.ConnectionVersionId, cancellationToken);
        if (version is null)
        {
            return Result<HttpOperationPublication>.Failure(HttpPublicationMappingExtensions.MissingVersion);
        }

        if (!HttpTaskTrust.Allows(version))
        {
            return Result<HttpOperationPublication>.Failure(ResourceErrors.HttpOriginDenied);
        }

        var result = await context.StageOperationsAsync(
            request.ConnectionVersionId, version.Reference, [request.Operation], actor, cancellationToken);
        if (!result.IsSuccess)
        {
            return Result<HttpOperationPublication>.Failure(result.Error!);
        }

        var committed = await context.CommitResourceAsync(
            transaction, cancellationToken, HttpPublicationMappingExtensions.UniqueConstraints);
        return committed.IsSuccess
            ? Result<HttpOperationPublication>.Success(result.Value[0])
            : Result<HttpOperationPublication>.Failure(committed.Error!);
    }
}
