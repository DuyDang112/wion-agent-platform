using Npgsql;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Execution.E2E.Tests.Infrastructure;

public sealed partial class ExecutionFixture
{
    internal Guid Collaboration { get; private set; }
    internal Guid McpCollaboration { get; private set; }
    internal Guid Function { get; private set; }
    internal Guid Conversation { get; private set; }

    internal async Task<(long Revision, string State)> ConversationStateAsync(Guid id, Guid run)
    {
        await using var c = await _admin.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT c.revision,b.state FROM execution.agent_conversations c JOIN execution.run_conversations b
            USING(org,project,conversation_id)
            WHERE c.org=@org AND c.project=@project AND c.conversation_id=@id AND b.run_id=@run
            """, c);
        command.Parameters.AddWithValue("org", Tenant.Scope.OrganizationId);
        command.Parameters.AddWithValue("project", Tenant.Scope.ProjectId);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("run", run);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) throw new InvalidOperationException("Missing binding");
        return (reader.GetInt64(0), reader.GetString(1));
    }

    internal async Task SetKnowledgeAccessAsync(Guid deployment, bool enabled)
    {
        await using var c = await _admin.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            UPDATE execution.knowledge_access SET enabled=@enabled
            WHERE org=@org AND project=@project AND deployment_id=@deployment
            """, c);
        command.Parameters.AddWithValue("org", Tenant.Scope.OrganizationId);
        command.Parameters.AddWithValue("project", Tenant.Scope.ProjectId);
        command.Parameters.AddWithValue("deployment", deployment);
        command.Parameters.AddWithValue("enabled", enabled);
        if (await command.ExecuteNonQueryAsync() == 0) throw new InvalidOperationException("No knowledge pin.");
    }

    internal async Task<long> CountModelCallsAsync(Guid run)
    {
        await using var c = await _admin.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM execution.model_calls WHERE org=@org AND project=@project AND run_id=@run", c);
        cmd.Parameters.AddWithValue("org", Tenant.Scope.OrganizationId);
        cmd.Parameters.AddWithValue("project", Tenant.Scope.ProjectId);
        cmd.Parameters.AddWithValue("run", run);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    internal async Task<int> ActiveMcpSessionsAsync()
    {
        var result = await _connectorClient!.GetFromJsonAsync<JsonElement>("/mcp-sessions");
        return result.GetProperty("active").GetInt32();
    }

    internal async Task<int> KnowledgeArtifactsAsync(Guid run)
    {
        await using var c = await _admin.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT count(*) FROM execution.artifacts WHERE org=@org AND project=@project AND run_id=@run
                AND kind='agent_context'
            """, c);
        command.Parameters.AddWithValue("org", Tenant.Scope.OrganizationId);
        command.Parameters.AddWithValue("project", Tenant.Scope.ProjectId);
        command.Parameters.AddWithValue("run", run);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }
}
