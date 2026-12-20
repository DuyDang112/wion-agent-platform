using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Api;

public sealed record CreateOrganization(Guid Id, string Name, decimal BudgetUsd);
public sealed record CreateProject(Guid Id, string Name, decimal BudgetUsd);
public sealed record DirectoryEntry(Guid Id, string Name, DateTimeOffset CreatedAt);
public sealed record RenameDirectoryEntry(string Name, string ExpectedName);

internal sealed class OrganizationService(ControlConnectionPool pool)
{
    internal async Task<IResult> CreateOrgAsync(CreateOrganization request, string actor, CancellationToken ct)
    {
        if (request.Id == Guid.Empty || !DirectorySql.ValidName(request.Name) || !DirectorySql.ValidBudget(request.BudgetUsd)) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(request.Id, Guid.Empty, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var args = new (string, object)[] { ("org", request.Id), ("name", request.Name), ("budget", request.BudgetUsd), ("actor", actor) };
        if (await DirectorySql.ExecuteAsync(c, tx, "INSERT INTO control.organizations(org,name) VALUES(@org,@name) ON CONFLICT DO NOTHING", ct, args) != 1)
            return ApiResults.Conflict();
        await DirectorySql.ExecuteAsync(c, tx, "INSERT INTO control.org_members(org,subject,role) VALUES(@org,@actor,'admin')", ct, args);
        await DirectorySql.ExecuteAsync(c, tx, "INSERT INTO execution.budget_accounts(org,account,kind,limit_usd) VALUES(@org,@org,'org',@budget)", ct, args);
        await ModelEntitlementProvisioner.SeedOrganizationAsync(c, tx, new ProjectScope(request.Id, Guid.Empty), includeReal: false, ct);
        await DirectorySql.AuditAsync(c, tx, request.Id, Guid.Empty, actor, "organization.created", request.Id, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/v1/organizations/{request.Id}", new { id = request.Id });
    }

    internal async Task<IResult> CreateProjectAsync(Guid org, CreateProject request, string actor, CancellationToken ct)
    {
        if (org == Guid.Empty || request.Id == Guid.Empty || !DirectorySql.ValidName(request.Name) || !DirectorySql.ValidBudget(request.BudgetUsd)) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(org, request.Id, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(c, tx, org, Guid.Empty, actor, ct)) return ApiResults.Error("organization_access_denied", 403);
        var args = new (string, object)[] { ("org", org), ("project", request.Id), ("name", request.Name), ("budget", request.BudgetUsd) };
        if (await DirectorySql.ExecuteAsync(c, tx, "INSERT INTO execution.projects(org,project) VALUES(@org,@project) ON CONFLICT DO NOTHING", ct, args) != 1) return ApiResults.Conflict();
        await DirectorySql.ExecuteAsync(c, tx, "INSERT INTO control.project_directory(org,project,name) VALUES(@org,@project,@name)", ct, args);
        await DirectorySql.ExecuteAsync(c, tx, "INSERT INTO execution.budget_accounts(org,account,kind,limit_usd) VALUES(@org,@project,'project',@budget)", ct, args);
        await using (var assign = DirectorySql.Command(c, tx, "SELECT execution.assign_worker_templates(@org,@project)", args))
            if (await assign.ExecuteScalarAsync(ct) is not true) return ApiResults.Error("worker_pool_unavailable_or_full", 503);
        await DemoPublisher.SeedProfilesAsync(c, tx, new ProjectScope(org, request.Id), ct);
        await ModelEntitlementProvisioner.SeedProjectAsync(c, tx, new ProjectScope(org, request.Id), includeReal: false, ct);
        await DirectorySql.ExecuteAsync(c, tx, "UPDATE execution.project_settings SET allow_openai=false,allow_mutations=false,max_run_budget_usd=1,max_active_runs=32 WHERE org=@org AND project=@project", ct, args);
        await DirectorySql.AuditAsync(c, tx, org, request.Id, actor, "project.created", request.Id, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/v1/organizations/{org}/projects/{request.Id}", new { id = request.Id });
    }

    internal async Task<IResult> RenameAsync(Guid org, Guid project, RenameDirectoryEntry request, string actor, CancellationToken ct)
    {
        if (!DirectorySql.ValidName(request.Name) || !DirectorySql.ValidName(request.ExpectedName)) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(org, project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(c, tx, org, project, actor, ct)) return ApiResults.Error("admin_required", 403);
        var sql = project == Guid.Empty
            ? "UPDATE control.organizations SET name=@name WHERE org=@org AND name=@expected"
            : "UPDATE control.project_directory SET name=@name WHERE org=@org AND project=@project AND name=@expected";
        if (await DirectorySql.ExecuteAsync(c, tx, sql, ct, ("org", org), ("project", project), ("name", request.Name), ("expected", request.ExpectedName)) != 1) return ApiResults.Conflict();
        await DirectorySql.AuditAsync(c, tx, org, project, actor, project == Guid.Empty ? "organization.renamed" : "project.renamed", project == Guid.Empty ? org : project, ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}
