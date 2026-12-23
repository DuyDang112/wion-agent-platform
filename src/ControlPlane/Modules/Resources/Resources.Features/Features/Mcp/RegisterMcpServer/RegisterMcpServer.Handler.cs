using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.ControlPlane.Resources.Infrastructure;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IRegisterMcpServerHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        RegisterMcpServer request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class RegisterMcpServerHandler(
    ResourcesDbContext context,
    IResourceAdministration administration) : IRegisterMcpServerHandler
{
    public async Task<Result<Unit>> HandleAsync(
        RegisterMcpServer request,
        string actor,
        CancellationToken cancellationToken)
    {
        var endpoint = McpRegistry.TrustedEndpoint(request.Endpoint);
        if (endpoint is null || !Valid(request, endpoint))
        {
            return Result<Unit>.Failure(ResourceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, administration, actor, cancellationToken))
        {
            return Result<Unit>.Failure(ResourceErrors.AdminRequired);
        }

        await context.LockProjectAsync(transaction, cancellationToken);
        context.Add(new McpServersRow
        {
            Org = context.Scope.OrganizationId,
            Project = context.Scope.ProjectId,
            Id = request.Id,
            Name = request.Name,
            Endpoint = endpoint.AbsoluteUri,
            ServerKind = request.Kind,
            TokenEndpoint = request.TokenEndpoint ?? "",
            Audience = request.Audience ?? "",
            Scopes = request.Scopes ?? "",
            AuthorizationEndpoint = request.AuthorizationEndpoint ?? "",
            RedirectUri = request.RedirectUri ?? ""
        });
        context.AppendAudit(actor, "mcp.server.registered", request.Id);

        return await context.CommitResourceAsync(transaction, cancellationToken, "mcp_servers_pkey");
    }

    private static bool Valid(
        RegisterMcpServer request,
        Uri endpoint) =>
        request.Id != Guid.Empty && ResourceInput.IsText(request.Name, 128) &&
        request.Kind is "internal" or "external" &&
        (request.TokenEndpoint is null ||
            McpRegistry.TrustedEndpoint(request.TokenEndpoint, token: true) is not null) &&
        (request.Kind != "internal" || request.TokenEndpoint is null ||
            McpRegistry.TrustedTokenPair(endpoint.AbsoluteUri, request.TokenEndpoint) &&
            !string.IsNullOrWhiteSpace(request.Audience) && !string.IsNullOrWhiteSpace(request.Scopes)) &&
        request.Audience is not { Length: > 512 } && request.Scopes is not { Length: > 512 } &&
        (request.AuthorizationEndpoint is null || McpOAuthRoutes.AllowedAuthorization(request.AuthorizationEndpoint)) &&
        (request.RedirectUri is null || McpOAuthRoutes.AllowedRedirect(request.RedirectUri));
}
