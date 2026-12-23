using System.Text;
using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Reads;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Resources.Infrastructure;

public sealed class McpToolRegistration(
    ResourcesDbContext context,
    IResourceAdministration administration)
{
    public async Task<Result<Unit>> RegisterAsync(
        RegisterMcpTool request,
        string actor,
        long expectedConnectionRevision,
        CancellationToken cancellationToken)
    {
        var prepared = Prepare(request, expectedConnectionRevision != 0);
        if (!prepared.IsSuccess)
        {
            return Result<Unit>.Failure(prepared.Error!);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, administration, actor, cancellationToken))
        {
            return Result<Unit>.Failure(ResourceErrors.AdminRequired);
        }

        await context.LockProjectAsync(transaction, cancellationToken);
        var connectionExists = await context.Set<McpConnectionsRow>().AnyAsync(
            row => row.Id == request.ConnectionId && row.AuthMode == request.AuthMode &&
                (expectedConnectionRevision == 0 || row.Enabled && row.Revision == expectedConnectionRevision),
            cancellationToken);
        if (!connectionExists || await ReferenceExistsAsync(request, cancellationToken))
        {
            return Result<Unit>.Failure(ResourceRevision.Conflict);
        }

        context.Add(prepared.Value);
        context.AppendAudit(actor, "mcp.tool.registered", request.Id);
        return await context.CommitResourceAsync(
            transaction, cancellationToken, "mcp_tools_pkey", "mcp_tools_org_project_capability_version_key");
    }

    private Result<McpToolsRow> Prepare(
        RegisterMcpTool request,
        bool verifyRemoteSchema)
    {
        if (request.Id == Guid.Empty || request.ConnectionId == Guid.Empty ||
            !ResourceInput.IsKey(request.Name) || request.Version < 1 ||
            request.AuthMode is not ("bearer" or "client_credentials" or "token_exchange") ||
            !ResourceInput.IsText(request.RemoteName, 128) || request.Description is null ||
            request.Description.Length > 2048 || !BoundedObjectSchema.IsSupported(request.InputSchema) ||
            !BoundedObjectSchema.IsSupported(request.OutputSchema))
        {
            return Result<McpToolsRow>.Failure(ResourceErrors.Invalid);
        }

        var capability = new CapabilityDefinition
        {
            Name = request.Name,
            Version = request.Version,
            Kind = "tool",
            HandlerKey = McpRegistry.HandlerFor(request.Id),
            ReadOnly = true,
            Mcp = new(request.ConnectionId, request.AuthMode) { VerifyRemoteSchema = verifyRemoteSchema },
            InputSchema = request.InputSchema,
            OutputSchema = request.OutputSchema
        };
        var raw = DefinitionContent.Encode(capability);
        if (Encoding.UTF8.GetByteCount(raw) > 32_768)
        {
            return Result<McpToolsRow>.Failure(ResourceErrors.Invalid);
        }

        var pin = DefinitionContent.Pin(capability);
        return Result<McpToolsRow>.Success(new McpToolsRow
        {
            Org = context.Scope.OrganizationId,
            Project = context.Scope.ProjectId,
            Id = request.Id,
            ConnectionId = request.ConnectionId,
            CapabilityVersion = pin.Id,
            RemoteName = request.RemoteName,
            Description = request.Description,
            CapabilityJson = raw,
            Digest = pin.Digest
        });
    }

    private async Task<bool> ReferenceExistsAsync(
        RegisterMcpTool request,
        CancellationToken cancellationToken)
    {
        var tools = context.Set<McpToolsRow>().AsNoTracking()
            .Where(row =>
                PostgresJsonText.ReadProperty(PostgresJsonText.ToJsonb(row.CapabilityJson), "Name") == request.Name &&
                PostgresJsonText.ToInteger(PostgresJsonText.ReadProperty(
                    PostgresJsonText.ToJsonb(row.CapabilityJson), "Version")) == request.Version)
            .Select(row => row.CapabilityVersion);
        var tasks =
            from key in context.Set<DefinitionKeysRow>().AsNoTracking()
            join task in context.Set<TaskVersionsRow>().AsNoTracking() on key.VersionId equals task.CapabilityVersion
            where key.Kind == "capability" && key.Name == request.Name && key.Version == request.Version
            select task.CapabilityVersion;

        return await tools.Concat(tasks).AnyAsync(cancellationToken);
    }
}
