using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.ControlPlane.Resources.Infrastructure;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface ISetProviderCredentialHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        string provider,
        OrganizationProviderChange request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetProviderCredentialHandler(
    ResourcesDbContext context,
    IResourceAdministration administration,
    ProviderCredentialVault vault) : ISetProviderCredentialHandler
{
    public async Task<Result<Unit>> HandleAsync(
        string provider,
        OrganizationProviderChange request,
        string actor,
        CancellationToken cancellationToken)
    {
        var valid = OrganizationProviderCredentials.Supported(provider) &&
            ResourceRevision.IsValid(request.ExpectedRevision, allowCreate: true) &&
            (request.Enabled && provider != "mock") == (request.ApiKey is not null) &&
            ResourceInput.IsOptionalSecret(request.ApiKey);
        if (!valid)
        {
            return Result<Unit>.Failure(ResourceErrors.Invalid);
        }

        if (request.ApiKey is not null && !vault.Available)
        {
            return Result<Unit>.Failure(ResourceErrors.CredentialKeyUnavailable);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, administration, actor, cancellationToken))
        {
            return Result<Unit>.Failure(ResourceErrors.AdminRequired);
        }

        var row = await LoadOrCreateAsync(provider, request.ExpectedRevision, cancellationToken);
        if (row is null)
        {
            return Result<Unit>.Failure(ResourceRevision.Conflict);
        }

        var org = context.Scope.OrganizationId;
        var revision = request.ExpectedRevision + 1;
        row.Enabled = request.Enabled;
        row.Revision = revision;
        row.KeyId = vault.KeyId;
        row.Encrypted = request.ApiKey is null ? null : vault.EncryptBound(
            OrganizationProviderCredentials.Aad(org, provider, revision, vault.KeyId), request.ApiKey);
        if (request.ExpectedRevision != 0)
        {
            row.UpdatedAt = await context.ReadClockAsync(cancellationToken);
        }

        context.AppendAudit(actor, "organization.provider.changed", org);
        return await context.CommitResourceAsync(transaction, cancellationToken, "organization_model_providers_pkey");
    }

    private async Task<OrganizationModelProvidersRow?> LoadOrCreateAsync(
        string provider,
        long expectedRevision,
        CancellationToken cancellationToken)
    {
        if (expectedRevision == 0)
        {
            var created = new OrganizationModelProvidersRow
            {
                Org = context.Scope.OrganizationId,
                Provider = provider
            };
            context.Add(created);
            return created;
        }

        return await context.Set<OrganizationModelProvidersRow>()
            .SingleOrDefaultAsync(
                row => row.Provider == provider && row.Revision == expectedRevision,
                cancellationToken);
    }
}
