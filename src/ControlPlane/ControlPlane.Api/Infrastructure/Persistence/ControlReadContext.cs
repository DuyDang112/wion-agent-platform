using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Domain;
using System.Text.RegularExpressions;

namespace WionAgent.ControlPlane.Api;

internal sealed class ControlReadContext(DbContextOptions<ControlReadContext> options, ProjectScope scope) : DbContext(options)
{
    // EF is read-only here; authorization is explicit and DB RLS is the independent backstop.
    internal IQueryable<T> Scoped<T>() where T : ScopedRow =>
        Set<T>().Where(r => r.Org == scope.OrganizationId && r.Project == scope.ProjectId);

    internal IQueryable<BudgetRow> ProjectBudget() => Set<BudgetRow>()
        .Where(r => r.Org == scope.OrganizationId && r.Account == scope.ProjectId && r.Kind == "project");

    protected override void OnModelCreating(ModelBuilder model)
    {
        Map<DraftRow>("drafts", "control");
        Map<VersionRow>("published_versions", "execution");
        Map<DeploymentRow>("deployments", "execution");
        Map<DeploymentAccessRow>("deployment_access", "execution");
        Map<AuditRow>("audit", "control");
        Map<RunRow>("runs", "execution");
        Map<KnowledgeAccessRow>("knowledge_access", "execution");
        Map<ConversationRow>("agent_conversations", "execution");
        Map<UsageRow>("usage_ledger", "execution");
        Map<BudgetRow>("budget_accounts", "execution");
        Map<HttpConnectionRow>("http_connections", "execution");
        void Map<T>(string table, string schema) where T : class
        {
            var entity = model.Entity<T>();
            entity.HasBaseType((Type?)null);
            entity.HasNoKey().ToView(table, schema);
            foreach (var property in entity.Metadata.GetProperties())
                property.SetColumnName(Regex.Replace(property.Name, "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant());
        }
    }
}
