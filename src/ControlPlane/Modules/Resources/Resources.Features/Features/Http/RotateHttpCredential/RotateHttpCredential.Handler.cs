using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.ControlPlane.Resources.Infrastructure;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;
using System.Text;
using System.Text.Json;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IRotateHttpCredentialHandler : IHandler
{
    Task<Result<ResourceRevisionResponse>> HandleAsync(
        Guid id,
        RotateHttpCredential request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class RotateHttpCredentialHandler(
    ResourcesDbContext context,
    IResourceAdministration administration,
    ProviderCredentialVault vault) : IRotateHttpCredentialHandler
{
    public async Task<Result<ResourceRevisionResponse>> HandleAsync(
        Guid id,
        RotateHttpCredential request,
        string actor,
        CancellationToken cancellationToken)
    {
        if (!Valid(id, request))
        {
            return Result<ResourceRevisionResponse>.Failure(ResourceErrors.Invalid);
        }

        if (request.Secret is not null && !vault.Available)
        {
            return Result<ResourceRevisionResponse>.Failure(ResourceErrors.CredentialKeyUnavailable);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, administration, actor, cancellationToken))
        {
            return Result<ResourceRevisionResponse>.Failure(ResourceErrors.AdminRequired);
        }

        await context.LockProjectAsync(transaction, cancellationToken);
        var definition = await context.ReadHttpVersionAsync(id, request.ConnectionVersionId, cancellationToken);
        if (definition is null)
        {
            return Result<ResourceRevisionResponse>.Failure(HttpPublicationMappingExtensions.MissingVersion);
        }

        if (request.Secret is not null && (!HttpTaskTrust.Allows(definition) ||
            definition.Authentication.Type == "none" ||
            (definition.Authentication.Type == "oauth2-client-credentials") != (request.ClientId is not null)))
        {
            return Result<ResourceRevisionResponse>.Failure(ResourceErrors.Invalid);
        }

        return await ApplyAsync(id, request, actor, transaction, cancellationToken);
    }

    private async Task<Result<ResourceRevisionResponse>> ApplyAsync(
        Guid id,
        RotateHttpCredential request,
        string actor,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        var raw = request.Secret is null
            ? null
            : JsonSerializer.Serialize(new HttpTaskCredential(request.Secret, request.ClientId));
        if (raw is not null && Encoding.UTF8.GetByteCount(raw) > 4096)
        {
            return Result<ResourceRevisionResponse>.Failure(ResourceErrors.Invalid);
        }

        var row = await context.Set<HttpConnectionsRow>()
            .SingleOrDefaultAsync(row => row.Id == id && row.Revision == request.ExpectedRevision, cancellationToken);
        if (row is null)
        {
            return Result<ResourceRevisionResponse>.Failure(ResourceRevision.Conflict);
        }

        row.Revision = request.ExpectedRevision + 1;
        var aad = HttpTaskTrust.CredentialAad(
            context.Scope, id, request.ConnectionVersionId, row.Revision, vault.KeyId);
        row.CredentialCipher = raw is null ? null : vault.EncryptBound(aad, raw);
        row.CredentialVersion = raw is null ? null : request.ConnectionVersionId;
        row.CredentialRevision = raw is null ? null : row.Revision;
        row.CredentialKey = raw is null ? null : vault.KeyId;
        context.AppendAudit(actor, "http.credential.changed", id, row.Revision);

        var committed = await context.CommitResourceAsync(transaction, cancellationToken);
        return committed.IsSuccess
            ? Result<ResourceRevisionResponse>.Success(new(row.Revision))
            : Result<ResourceRevisionResponse>.Failure(committed.Error!);
    }

    private static bool Valid(
        Guid id,
        RotateHttpCredential request) =>
        id != Guid.Empty && request.ConnectionVersionId != Guid.Empty &&
        ResourceRevision.IsValid(request.ExpectedRevision) && ResourceInput.IsOptionalSecret(request.Secret) &&
        (request.ClientId is null || request.Secret is not null && ResourceInput.IsVisible(request.ClientId, 256));
}
