using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WionAgent.Persistence.PostgreSql.Entities;

namespace WionAgent.Persistence.PostgreSql.Configurations;

internal static class FinOpsMappings
{
    internal static void Configure(ModelBuilder model)
    {
        ConfigureBudgetAccounts(model.Entity<BudgetAccountsRow>());
        ConfigureModelCalls(model.Entity<ModelCallsRow>());
        ConfigureMonthlyBudgets(model.Entity<MonthlyBudgetsRow>());
        ConfigureUsageLedger(model.Entity<UsageLedgerRow>());
    }

    internal static void ConfigureBudgetAccounts(EntityTypeBuilder<BudgetAccountsRow> table)
    {
        table.ToTable("budget_accounts", "execution", definition =>
        {
            definition.HasCheckConstraint("budget_accounts_kind_check",
                "(kind = ANY (ARRAY['org'::text, 'project'::text]))");
            definition.HasCheckConstraint("budget_accounts_limit_usd_check",
                "(limit_usd >= (0)::numeric)");
            definition.HasCheckConstraint("budget_accounts_reserved_usd_check",
                "(reserved_usd >= (0)::numeric)");
            definition.HasCheckConstraint("budget_accounts_spent_usd_check",
                "(spent_usd >= (0)::numeric)");
        });
        table.HasKey(row => new { row.Org, row.Kind, row.Account })
            .HasName("budget_accounts_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Account)
            .HasColumnName("account")
            .HasColumnType("uuid")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.LimitUsd)
            .HasColumnName("limit_usd")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(4)
            .HasPrecision(20, 8);
        table.Property(row => row.ReservedUsd)
            .HasColumnName("reserved_usd")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(5)
            .HasPrecision(20, 8)
            .HasDefaultValueSql("0");
        table.Property(row => row.SpentUsd)
            .HasColumnName("spent_usd")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(6)
            .HasPrecision(20, 8)
            .HasDefaultValueSql("0");
        table.Property(row => row.Blocked)
            .HasColumnName("blocked")
            .HasColumnType("boolean")
            .HasColumnOrder(7)
            .HasDefaultValueSql("false");
    }

    private static void ConfigureModelCalls(EntityTypeBuilder<ModelCallsRow> table)
    {
        table.ToTable("model_calls", "execution", definition =>
        {
            definition.HasCheckConstraint("model_calls_accounting_check",
                "(accounting = ANY (ARRAY['reserved'::text, 'pending'::text, 'settled'::text, 'released'::text]))");
            definition.HasCheckConstraint("model_calls_actual_usd_check",
                "(actual_usd >= (0)::numeric)");
            definition.HasCheckConstraint("model_calls_dispatch_attempt_check",
                "(dispatch_attempt > 0)");
            definition.HasCheckConstraint("model_calls_reserved_usd_check",
                "(reserved_usd >= (0)::numeric)");
            definition.HasCheckConstraint("model_calls_state_check",
                "(state = ANY (ARRAY['Dispatching'::text, 'UnknownOutcome'::text, 'Succeeded'::text, 'Failed'::text]))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.RunId, row.CallId })
            .HasName("model_calls_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Project)
            .HasColumnName("project")
            .HasColumnType("uuid")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.RunId)
            .HasColumnName("run_id")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.CallId)
            .HasColumnName("call_id")
            .HasColumnType("uuid")
            .HasColumnOrder(4)
            .ValueGeneratedNever();
        table.Property(row => row.InvocationId)
            .HasColumnName("invocation_id")
            .HasColumnType("uuid")
            .HasColumnOrder(5);
        table.Property(row => row.Fingerprint)
            .HasColumnName("fingerprint")
            .HasColumnType("text")
            .HasColumnOrder(6);
        table.Property(row => row.Fence)
            .HasColumnName("fence")
            .HasColumnType("uuid")
            .HasColumnOrder(7);
        table.Property(row => row.PriceVersion)
            .HasColumnName("price_version")
            .HasColumnType("uuid")
            .HasColumnOrder(8);
        table.Property(row => row.QuoteJson)
            .HasColumnName("quote_json")
            .HasColumnType("text")
            .HasColumnOrder(9);
        table.Property(row => row.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .HasColumnOrder(10);
        table.Property(row => row.Accounting)
            .HasColumnName("accounting")
            .HasColumnType("text")
            .HasColumnOrder(11);
        table.Property(row => row.ReservedUsd)
            .HasColumnName("reserved_usd")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(12)
            .HasPrecision(20, 8);
        table.Property(row => row.ActualUsd)
            .HasColumnName("actual_usd")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(13)
            .HasPrecision(20, 8);
        table.Property(row => row.ResultJson)
            .HasColumnName("result_json")
            .HasColumnType("text")
            .HasColumnOrder(14);
        table.Property(row => row.FailureJson)
            .HasColumnName("failure_json")
            .HasColumnType("text")
            .HasColumnOrder(15);
        table.Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(16)
            .HasDefaultValueSql("clock_timestamp()");
        table.Property(row => row.FinalizedAt)
            .HasColumnName("finalized_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(17);
        table.Property(row => row.ReconciliationEvidence)
            .HasColumnName("reconciliation_evidence")
            .HasColumnType("text")
            .HasColumnOrder(18);
        table.Property(row => row.DispatchAttempt)
            .HasColumnName("dispatch_attempt")
            .HasColumnType("integer")
            .HasColumnOrder(19);

        table.HasOne<RunsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.RunId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("model_calls_org_project_run_id_fkey");

        table.HasIndex(row => row.CreatedAt)
            .HasDatabaseName("model_calls_pending")
            .HasFilter("(accounting = ANY (ARRAY['reserved'::text, 'pending'::text]))");

        table.HasIndex(row => new { row.Org, row.Project, row.CreatedAt })
            .HasDatabaseName("model_pending_scope")
            .HasFilter("(accounting = ANY (ARRAY['reserved'::text, 'pending'::text]))");
    }

    internal static void ConfigureMonthlyBudgets(
        EntityTypeBuilder<MonthlyBudgetsRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("monthly_budgets", "execution", definition =>
        {
            definition.HasCheckConstraint("monthly_budgets_kind_check",
                "(kind = ANY (ARRAY['org'::text, 'project'::text]))");
            definition.HasCheckConstraint("monthly_budgets_limit_usd_check",
                "(limit_usd >= (0)::numeric)");
            definition.HasCheckConstraint("monthly_budgets_month_check",
                "(EXTRACT(day FROM month) = (1)::numeric)");
            definition.HasCheckConstraint("monthly_budgets_reserved_usd_check",
                "(reserved_usd >= (0)::numeric)");
            definition.HasCheckConstraint("monthly_budgets_revision_check",
                "(revision > 0)");
            definition.HasCheckConstraint("monthly_budgets_spent_usd_check",
                "(spent_usd >= (0)::numeric)");
        });
        table.HasKey(row => new { row.Org, row.Kind, row.Account, row.Month })
            .HasName("monthly_budgets_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.Account)
            .HasColumnName("account")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.Month)
            .HasColumnName("month")
            .HasColumnType("date")
            .HasColumnOrder(4)
            .ValueGeneratedNever();
        table.Property(row => row.LimitUsd)
            .HasColumnName("limit_usd")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(5)
            .HasPrecision(20, 8);
        table.Property(row => row.ReservedUsd)
            .HasColumnName("reserved_usd")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(6)
            .HasPrecision(20, 8)
            .HasDefaultValueSql("0");
        table.Property(row => row.SpentUsd)
            .HasColumnName("spent_usd")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(7)
            .HasPrecision(20, 8)
            .HasDefaultValueSql("0");
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(8)
            .HasDefaultValueSql("1");

        if (includeRelationships)
        {
            table.HasOne<BudgetAccountsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Kind, row.Account })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("monthly_budgets_org_kind_account_fkey");
        }
    }

    private static void ConfigureUsageLedger(EntityTypeBuilder<UsageLedgerRow> table)
    {
        table.ToTable("usage_ledger", "execution", definition =>
        {
            definition.HasCheckConstraint("usage_ledger_event_type_check",
                "(event_type = ANY (ARRAY['reserve'::text, 'settle'::text, 'release'::text, 'pending'::text, 'reconcile'::text]))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.RunId, row.CallId, row.EventType })
            .HasName("usage_ledger_pkey");

        table.Property(row => row.Org)
            .HasColumnName("org")
            .HasColumnType("uuid")
            .HasColumnOrder(1)
            .ValueGeneratedNever();
        table.Property(row => row.Project)
            .HasColumnName("project")
            .HasColumnType("uuid")
            .HasColumnOrder(2)
            .ValueGeneratedNever();
        table.Property(row => row.RunId)
            .HasColumnName("run_id")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.CallId)
            .HasColumnName("call_id")
            .HasColumnType("uuid")
            .HasColumnOrder(4)
            .ValueGeneratedNever();
        table.Property(row => row.EventType)
            .HasColumnName("event_type")
            .HasColumnType("text")
            .HasColumnOrder(5)
            .ValueGeneratedNever();
        table.Property(row => row.ReservedDelta)
            .HasColumnName("reserved_delta")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(6)
            .HasPrecision(20, 8);
        table.Property(row => row.SpentDelta)
            .HasColumnName("spent_delta")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(7)
            .HasPrecision(20, 8);
        table.Property(row => row.PriceVersion)
            .HasColumnName("price_version")
            .HasColumnType("uuid")
            .HasColumnOrder(8);
        table.Property(row => row.Evidence)
            .HasColumnName("evidence")
            .HasColumnType("text")
            .HasColumnOrder(9);
        table.Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(10)
            .HasDefaultValueSql("clock_timestamp()");

        table.HasOne<ModelCallsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.RunId, row.CallId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("usage_ledger_org_project_run_id_call_id_fkey");
    }
}
