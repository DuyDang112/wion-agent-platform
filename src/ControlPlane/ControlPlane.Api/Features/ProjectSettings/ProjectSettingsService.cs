using Npgsql;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.ControlPlane.Api;

public sealed record ProjectSettings(long Revision, bool AdmissionsEnabled, bool AllowMock, bool AllowOpenAi, string DefaultProvider,
    bool AllowMutations, decimal MaxRunBudgetUsd, int MaxActiveRuns, bool AllowAnthropic = false, bool AllowLocal = false)
{
    public bool Allows(string provider) => provider switch { "mock" => AllowMock, "openai" => AllowOpenAi, "anthropic" => AllowAnthropic, "local" => AllowLocal, _ => false };
}
public sealed record BudgetLimitRequest(decimal LimitUsd, decimal ExpectedLimitUsd);
public sealed record ProjectModel(string Provider, string Model, Guid ModelVersionId, Guid PriceVersionId, bool Enabled, bool Default);

internal sealed class ProjectSettingsService(ControlConnectionPool pool)
{
    internal async Task<IResult> GetAsync(Guid org, Guid project, CancellationToken ct)
    {
        await using var c = await pool.OpenAsync(org, project, ct);
        var settings = await ReadAsync(c, org, project, ct);
        return settings is null ? ApiResults.Missing() : Results.Ok(settings);
    }

    internal async Task<IResult> ModelsAsync(Guid org, Guid project, CancellationToken ct)
    {
        await using var c = await pool.OpenAsync(org, project, ct);
        var s = await ReadAsync(c, org, project, ct);
        if (s is null) return ApiResults.Missing();
        await using var cmd = DirectorySql.Command(c, null, """
            SELECT m.model_json::jsonb->>'Provider',m.model_json::jsonb->>'Model',m.model_version,m.price_version,
                m.enabled AND COALESCE(o.enabled,false) AND COALESCE(p.enabled,false)
            FROM execution.platform_model_catalog m
            LEFT JOIN execution.project_model_access p ON p.model_version=m.model_version AND p.org=@org AND p.project=@project
            LEFT JOIN execution.organization_model_access o ON o.model_version=m.model_version AND o.org=@org
            WHERE p.model_version IS NOT NULL OR m.model_version=ANY(@builtins)
            ORDER BY CASE WHEN m.model_version=@mock THEN 0 WHEN m.model_version=@real THEN 1 ELSE 2 END,m.model_version
            LIMIT 100
            """, ("org", org), ("project", project), ("builtins", new[] { DefaultExecutionProfile.Model, DefaultExecutionProfile.RealModel }),
            ("mock", DefaultExecutionProfile.Model), ("real", DefaultExecutionProfile.RealModel));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        List<ProjectModel> result = [];
        while (await r.ReadAsync(ct))
        {
            var provider = r.GetString(0);
            var id = r.GetGuid(2);
            result.Add(new(provider, r.GetString(1), id, r.GetGuid(3),
                r.GetBoolean(4) && s.Allows(provider),
                s.DefaultProvider == provider && id == (provider == "mock" ? DefaultExecutionProfile.Model : DefaultExecutionProfile.RealModel)));
        }
        return Results.Ok(result);
    }

    private static async Task<ProjectSettings?> ReadAsync(NpgsqlConnection c, Guid org, Guid project, CancellationToken ct)
    {
        await using var cmd = DirectorySql.Command(c, null, """
            SELECT revision,admissions_enabled,allow_mock,allow_openai,default_provider,allow_mutations,max_run_budget_usd,max_active_runs,allow_anthropic,allow_local
            FROM execution.project_settings WHERE org=@org AND project=@project
            """, ("org", org), ("project", project));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(r.GetInt64(0), r.GetBoolean(1), r.GetBoolean(2), r.GetBoolean(3), r.GetString(4), r.GetBoolean(5), r.GetDecimal(6), r.GetInt32(7), r.GetBoolean(8), r.GetBoolean(9)) : null;
    }

    internal async Task<IResult> SetAsync(Guid org, Guid project, ProjectSettings s, string actor, CancellationToken ct)
    {
        if (s.Revision < 1 || s.Revision == long.MaxValue || !DirectorySql.ValidBudget(s.MaxRunBudgetUsd) || s.MaxRunBudgetUsd > 100 ||
            s.MaxActiveRuns is < 1 or > 10000 || !(s.DefaultProvider == "mock" && s.AllowMock || s.DefaultProvider == "openai" && s.AllowOpenAi))
            return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(org, project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(c, tx, org, project, actor, ct)) return ApiResults.Error("admin_required", 403);
        await DirectorySql.ExecuteAsync(c, tx, "SELECT pg_advisory_xact_lock(hashtextextended(@org::text || ':' || @project::text,1810))", ct, ("org", org), ("project", project));
        var updated = await DirectorySql.ExecuteAsync(c, tx, """
            UPDATE execution.project_settings SET revision=revision+1,admissions_enabled=@enabled,allow_mock=@mock,
                allow_openai=@openai,allow_anthropic=@anthropic,allow_local=@local,default_provider=@provider,allow_mutations=@mutation,max_run_budget_usd=@budget,max_active_runs=@active
            WHERE org=@org AND project=@project AND revision=@revision
            """, ct, ("org", org), ("project", project), ("revision", s.Revision), ("enabled", s.AdmissionsEnabled), ("mock", s.AllowMock),
            ("openai", s.AllowOpenAi), ("anthropic", s.AllowAnthropic), ("local", s.AllowLocal), ("provider", s.DefaultProvider), ("mutation", s.AllowMutations), ("budget", s.MaxRunBudgetUsd), ("active", s.MaxActiveRuns));
        if (updated != 1) return ApiResults.Conflict();
        await DirectorySql.AuditAsync(c, tx, org, project, actor, "project.settings.updated", project, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(s with { Revision = s.Revision + 1 });
    }

    internal async Task<IResult> GetBudgetAsync(Guid org, Guid project, CancellationToken ct)
    {
        await using var c = await pool.OpenAsync(org, project, ct);
        await using var cmd = DirectorySql.Command(c, null, "SELECT limit_usd,reserved_usd,spent_usd,blocked FROM execution.budget_accounts WHERE org=@org AND kind=@kind AND account=@account",
            ("org", org), ("kind", project == Guid.Empty ? "org" : "project"), ("account", project == Guid.Empty ? org : project));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Results.Ok(new ProjectBudgetSummary(r.GetDecimal(0), r.GetDecimal(1), r.GetDecimal(2), r.GetBoolean(3))) : ApiResults.Missing();
    }

    internal async Task<IResult> SetBudgetAsync(Guid org, Guid project, BudgetLimitRequest request, string actor, CancellationToken ct)
    {
        if (!DirectorySql.ValidBudget(request.LimitUsd) || !DirectorySql.ValidBudget(request.ExpectedLimitUsd)) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(org, project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(c, tx, org, project, actor, ct)) return ApiResults.Error("admin_required", 403);
        var updated = await DirectorySql.ExecuteAsync(c, tx, """
            UPDATE execution.budget_accounts SET limit_usd=@limit
            WHERE org=@org AND kind=@kind AND account=@account AND limit_usd=@expected AND spent_usd+reserved_usd<=@limit
            """, ct, ("org", org), ("kind", project == Guid.Empty ? "org" : "project"), ("account", project == Guid.Empty ? org : project),
            ("limit", request.LimitUsd), ("expected", request.ExpectedLimitUsd));
        if (updated != 1) return ApiResults.Conflict();
        await DirectorySql.AuditAsync(c, tx, org, project, actor, "budget.limit.updated", project == Guid.Empty ? org : project, ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}
