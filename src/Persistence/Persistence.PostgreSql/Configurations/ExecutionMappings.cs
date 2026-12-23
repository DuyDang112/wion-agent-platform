using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WionAgent.Persistence.PostgreSql.Entities;

namespace WionAgent.Persistence.PostgreSql.Configurations;

internal static class ExecutionMappings
{
    internal static void Configure(ModelBuilder model)
    {
        ConfigureActivityLeases(model.Entity<ActivityLeasesRow>());
        ConfigureAgentConversations(model.Entity<AgentConversationsRow>());
        ConfigureApprovalRequests(model.Entity<ApprovalRequestsRow>());
        ConfigureArtifacts(model.Entity<ArtifactsRow>());
        ConfigureKnowledgeAccess(model.Entity<KnowledgeAccessRow>());
        ConfigureOutbox(model.Entity<OutboxRow>());
        ConfigureRunConversations(model.Entity<RunConversationsRow>());
        ConfigureRuns(model.Entity<RunsRow>());
        ConfigureStepExecutions(model.Entity<StepExecutionsRow>());
        ConfigureToolCalls(model.Entity<ToolCallsRow>());
        ConfigureToolReconciliation(model.Entity<ToolReconciliationRow>());
    }

    private static void ConfigureActivityLeases(EntityTypeBuilder<ActivityLeasesRow> table)
    {
        table.ToTable("activity_leases", "execution", definition =>
        {
            definition.HasCheckConstraint("activity_leases_attempt_check",
                "(attempt > 0)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.RunId, row.ActivityId })
            .HasName("activity_leases_pkey");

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
        table.Property(row => row.ActivityId)
            .HasColumnName("activity_id")
            .HasColumnType("text")
            .HasColumnOrder(4)
            .ValueGeneratedNever();
        table.Property(row => row.InvocationId)
            .HasColumnName("invocation_id")
            .HasColumnType("uuid")
            .HasColumnOrder(5);
        table.Property(row => row.StepKey)
            .HasColumnName("step_key")
            .HasColumnType("text")
            .HasColumnOrder(6);
        table.Property(row => row.Attempt)
            .HasColumnName("attempt")
            .HasColumnType("integer")
            .HasColumnOrder(7);
        table.Property(row => row.WorkflowRunId)
            .HasColumnName("workflow_run_id")
            .HasColumnType("text")
            .HasColumnOrder(8);
        table.Property(row => row.Pool)
            .HasColumnName("pool")
            .HasColumnType("text")
            .HasColumnOrder(9);
        table.Property(row => row.WorkerId)
            .HasColumnName("worker_id")
            .HasColumnType("text")
            .HasColumnOrder(10);
        table.Property(row => row.Fence)
            .HasColumnName("fence")
            .HasColumnType("uuid")
            .HasColumnOrder(11);
        table.Property(row => row.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(12);

        table.HasOne<RunsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.RunId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("activity_leases_org_project_run_id_fkey");
    }

    private static void ConfigureAgentConversations(EntityTypeBuilder<AgentConversationsRow> table)
    {
        table.ToTable("agent_conversations", "execution", definition =>
        {
            definition.HasCheckConstraint("agent_conversations_check",
                "((latest_run_id IS NULL) = (latest_ref IS NULL))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.ConversationId })
            .HasName("agent_conversations_pkey");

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
        table.Property(row => row.ConversationId)
            .HasColumnName("conversation_id")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.DeploymentId)
            .HasColumnName("deployment_id")
            .HasColumnType("uuid")
            .HasColumnOrder(4);
        table.Property(row => row.Consent)
            .HasColumnName("consent")
            .HasColumnType("boolean")
            .HasColumnOrder(5)
            .HasDefaultValueSql("true");
        table.Property(row => row.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(6);
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(7)
            .HasDefaultValueSql("0");
        table.Property(row => row.LatestRunId)
            .HasColumnName("latest_run_id")
            .HasColumnType("uuid")
            .HasColumnOrder(8);
        table.Property(row => row.LatestRef)
            .HasColumnName("latest_ref")
            .HasColumnType("text")
            .HasColumnOrder(9);

        table.HasOne<DeploymentsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.DeploymentId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("agent_conversations_org_project_deployment_id_fkey");

        table.HasOne<RunsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.LatestRunId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("agent_conversations_org_project_latest_run_id_fkey");
    }

    private static void ConfigureApprovalRequests(EntityTypeBuilder<ApprovalRequestsRow> table)
    {
        table.ToTable("approval_requests", "execution", definition =>
        {
            definition.HasCheckConstraint("approval_requests_check",
                "(((decision IS NULL) AND (command_id IS NULL) AND (decided_at IS NULL)) OR ((decision = 'timeout'::text) AND (command_id IS NULL) AND (decided_at IS NOT NULL)) OR ((decision = ANY (ARRAY['approve'::text, 'reject'::text])) AND (command_id IS NOT NULL) AND (decided_at IS NOT NULL)))");
            definition.HasCheckConstraint("approval_requests_decision_check",
                "(decision = ANY (ARRAY['approve'::text, 'reject'::text, 'timeout'::text]))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.RunId, row.NodeId })
            .HasName("approval_requests_pkey");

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
        table.Property(row => row.NodeId)
            .HasColumnName("node_id")
            .HasColumnType("text")
            .HasColumnOrder(4)
            .ValueGeneratedNever();
        table.Property(row => row.Deadline)
            .HasColumnName("deadline")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(5);
        table.Property(row => row.Decision)
            .HasColumnName("decision")
            .HasColumnType("text")
            .HasColumnOrder(6);
        table.Property(row => row.CommandId)
            .HasColumnName("command_id")
            .HasColumnType("uuid")
            .HasColumnOrder(7);
        table.Property(row => row.DecidedAt)
            .HasColumnName("decided_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(8);

        // EF keys require non-null properties. PostgreSQL owns the unique constraint
        // using the unique index represented here.
        table.HasIndex(row => new { row.Org, row.Project, row.RunId, row.CommandId })
            .HasDatabaseName("approval_requests_org_project_run_id_command_id_key").IsUnique();

        table.HasOne<StepExecutionsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.RunId, row.NodeId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("approval_requests_org_project_run_id_node_id_fkey");
    }

    private static void ConfigureArtifacts(EntityTypeBuilder<ArtifactsRow> table)
    {
        table.ToTable("artifacts", "execution", definition =>
        {
            definition.HasCheckConstraint("artifacts_kind_check",
                "(kind = ANY (ARRAY['input'::text, 'tool_output'::text, 'model_input'::text, 'candidate'::text, 'mapped_output'::text, 'agent_context'::text]))");
            definition.HasCheckConstraint("artifacts_size_bytes_check",
                "((size_bytes >= 1) AND (size_bytes <= 16384))");
            definition.HasCheckConstraint("cipher_bound",
                "(octet_length(cipher) = (size_bytes + 28))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.RunId, row.ArtifactId })
            .HasName("artifacts_pkey");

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
        table.Property(row => row.ArtifactId)
            .HasColumnName("artifact_id")
            .HasColumnType("uuid")
            .HasColumnOrder(4)
            .ValueGeneratedNever();
        table.Property(row => row.Digest)
            .HasColumnName("digest")
            .HasColumnType("text")
            .HasColumnOrder(5);
        table.Property(row => row.SizeBytes)
            .HasColumnName("size_bytes")
            .HasColumnType("integer")
            .HasColumnOrder(6);
        table.Property(row => row.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .HasColumnOrder(7);
        table.Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(9)
            .HasDefaultValueSql("clock_timestamp()");
        table.Property(row => row.Cipher)
            .HasColumnName("cipher")
            .HasColumnType("bytea")
            .HasColumnOrder(10);
        table.Property(row => row.KeyId)
            .HasColumnName("key_id")
            .HasColumnType("text")
            .HasColumnOrder(11);
        table.Property(row => row.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(12);

        table.HasOne<RunsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.RunId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("artifacts_org_project_run_id_fkey");
    }

    internal static void ConfigureKnowledgeAccess(
        EntityTypeBuilder<KnowledgeAccessRow> table,
        bool includeRelationships = true)
    {
        table.ToTable("knowledge_access", "execution");
        table.HasKey(row => new { row.Org, row.Project, row.DeploymentId, row.DocumentVersion })
            .HasName("knowledge_access_pkey");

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
        table.Property(row => row.DeploymentId)
            .HasColumnName("deployment_id")
            .HasColumnType("uuid")
            .HasColumnOrder(3)
            .ValueGeneratedNever();
        table.Property(row => row.DocumentVersion)
            .HasColumnName("document_version")
            .HasColumnType("uuid")
            .HasColumnOrder(4)
            .ValueGeneratedNever();
        table.Property(row => row.Digest)
            .HasColumnName("digest")
            .HasColumnType("text")
            .HasColumnOrder(5);
        table.Property(row => row.Enabled)
            .HasColumnName("enabled")
            .HasColumnType("boolean")
            .HasColumnOrder(6)
            .HasDefaultValueSql("true");

        if (includeRelationships)
        {
            table.HasOne<DeploymentsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.DeploymentId })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("knowledge_access_org_project_deployment_id_fkey");

            table.HasOne<PublishedVersionsRow>().WithMany()
                .HasForeignKey(row => new { row.Org, row.Project, row.DocumentVersion })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("knowledge_access_org_project_document_version_fkey");
        }
    }

    private static void ConfigureOutbox(EntityTypeBuilder<OutboxRow> table)
    {
        table.ToTable("outbox", "execution", definition =>
        {
            definition.HasCheckConstraint("outbox_kind_check",
                "(kind = ANY (ARRAY['start'::text, 'cancel'::text, 'approval_signal'::text, 'approval_update'::text]))");
            definition.HasCheckConstraint("outbox_state_check",
                "(state = ANY (ARRAY['pending'::text, 'sent'::text, 'dead'::text]))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.RunId, row.CommandId })
            .HasName("outbox_pkey");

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
        table.Property(row => row.CommandId)
            .HasColumnName("command_id")
            .HasColumnType("uuid")
            .HasColumnOrder(4)
            .ValueGeneratedNever();
        table.Property(row => row.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .HasColumnOrder(5);
        table.Property(row => row.SequenceNo)
            .HasColumnName("sequence_no")
            .HasColumnType("integer")
            .HasColumnOrder(6);
        table.Property(row => row.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .HasColumnOrder(7)
            .HasDefaultValueSql("'pending'::text");
        table.Property(row => row.Lease)
            .HasColumnName("lease")
            .HasColumnType("uuid")
            .HasColumnOrder(8);
        table.Property(row => row.LeaseUntil)
            .HasColumnName("lease_until")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(9);
        table.Property(row => row.Attempts)
            .HasColumnName("attempts")
            .HasColumnType("integer")
            .HasColumnOrder(10)
            .HasDefaultValueSql("0");
        table.Property(row => row.NextAttempt)
            .HasColumnName("next_attempt")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(11)
            .HasDefaultValueSql("clock_timestamp()");
        table.Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(12)
            .HasDefaultValueSql("clock_timestamp()");
        table.Property(row => row.LastError)
            .HasColumnName("last_error")
            .HasColumnType("text")
            .HasColumnOrder(13);

        table.HasAlternateKey(row => new { row.Org, row.Project, row.RunId, row.SequenceNo })
            .HasName("outbox_org_project_run_id_sequence_no_key");

        table.HasOne<RunsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.RunId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("outbox_org_project_run_id_fkey");

        table.HasIndex(row => new { row.Org, row.Project, row.NextAttempt })
            .HasDatabaseName("outbox_pending")
            .HasFilter("(state = 'pending'::text)");

        table.HasIndex(row => new { row.Org, row.Project, row.CreatedAt })
            .HasDatabaseName("outbox_unresolved_scope")
            .HasFilter("(state = ANY (ARRAY['pending'::text, 'dead'::text]))");
    }

    private static void ConfigureRunConversations(EntityTypeBuilder<RunConversationsRow> table)
    {
        table.ToTable("run_conversations", "execution", definition =>
        {
            definition.HasCheckConstraint("run_conversations_check",
                "((prior_run_id IS NULL) = (prior_ref IS NULL))");
            definition.HasCheckConstraint("run_conversations_state_check",
                "(state = ANY (ARRAY['pinned'::text, 'saved'::text, 'skipped'::text]))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.RunId })
            .HasName("run_conversations_pkey");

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
        table.Property(row => row.ConversationId)
            .HasColumnName("conversation_id")
            .HasColumnType("uuid")
            .HasColumnOrder(4);
        table.Property(row => row.PinnedRevision)
            .HasColumnName("pinned_revision")
            .HasColumnType("bigint")
            .HasColumnOrder(5);
        table.Property(row => row.PriorRunId)
            .HasColumnName("prior_run_id")
            .HasColumnType("uuid")
            .HasColumnOrder(6);
        table.Property(row => row.PriorRef)
            .HasColumnName("prior_ref")
            .HasColumnType("text")
            .HasColumnOrder(7);
        table.Property(row => row.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .HasColumnOrder(8)
            .HasDefaultValueSql("'pinned'::text");

        table.HasOne<AgentConversationsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.ConversationId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("run_conversations_org_project_conversation_id_fkey");

        table.HasOne<RunsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.PriorRunId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("run_conversations_org_project_prior_run_id_fkey");

        table.HasOne<RunsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.RunId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("run_conversations_org_project_run_id_fkey");
    }

    private static void ConfigureRuns(EntityTypeBuilder<RunsRow> table)
    {
        table.ToTable("runs", "execution", definition =>
        {
            definition.HasCheckConstraint("runs_budget_limit_check",
                "(budget_limit >= (0)::numeric)");
            definition.HasCheckConstraint("runs_reserved_usd_check",
                "(reserved_usd >= (0)::numeric)");
            definition.HasCheckConstraint("runs_spent_usd_check",
                "(spent_usd >= (0)::numeric)");
            definition.HasCheckConstraint("runs_status_check",
                "(status = ANY (ARRAY['accepted'::text, 'running'::text, 'cancel_requested'::text, 'completed'::text, 'failed'::text, 'needs_reconciliation'::text, 'canceled'::text]))");
            definition.HasCheckConstraint("runs_trace_parent_check",
                "(length(trace_parent) <= 128)");
        });
        table.HasKey(row => new { row.Org, row.Project, row.RunId })
            .HasName("runs_pkey");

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
        table.Property(row => row.DeploymentId)
            .HasColumnName("deployment_id")
            .HasColumnType("uuid")
            .HasColumnOrder(4);
        table.Property(row => row.ManifestDigest)
            .HasColumnName("manifest_digest")
            .HasColumnType("text")
            .HasColumnOrder(5);
        table.Property(row => row.AdmissionFingerprint)
            .HasColumnName("admission_fingerprint")
            .HasColumnType("text")
            .HasColumnOrder(6);
        table.Property(row => row.Status)
            .HasColumnName("status")
            .HasColumnType("text")
            .HasColumnOrder(7);
        table.Property(row => row.BudgetLimit)
            .HasColumnName("budget_limit")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(8)
            .HasPrecision(20, 8);
        table.Property(row => row.ReservedUsd)
            .HasColumnName("reserved_usd")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(9)
            .HasPrecision(20, 8)
            .HasDefaultValueSql("0");
        table.Property(row => row.SpentUsd)
            .HasColumnName("spent_usd")
            .HasColumnType("numeric(20,8)")
            .HasColumnOrder(10)
            .HasPrecision(20, 8)
            .HasDefaultValueSql("0");
        table.Property(row => row.Blocked)
            .HasColumnName("blocked")
            .HasColumnType("boolean")
            .HasColumnOrder(11)
            .HasDefaultValueSql("false");
        table.Property(row => row.ResultJson)
            .HasColumnName("result_json")
            .HasColumnType("text")
            .HasColumnOrder(12);
        table.Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(13)
            .HasDefaultValueSql("clock_timestamp()");
        table.Property(row => row.FinishedAt)
            .HasColumnName("finished_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(14);
        table.Property(row => row.StartJson)
            .HasColumnName("start_json")
            .HasColumnType("text")
            .HasColumnOrder(15);
        table.Property(row => row.TemporalRunId)
            .HasColumnName("temporal_run_id")
            .HasColumnType("text")
            .HasColumnOrder(16);
        table.Property(row => row.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .HasColumnOrder(17)
            .HasDefaultValueSql("0");
        table.Property(row => row.CancelCommand)
            .HasColumnName("cancel_command")
            .HasColumnType("uuid")
            .HasColumnOrder(18);
        table.Property(row => row.ProjectionCheckedAt)
            .HasColumnName("projection_checked_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(19);
        table.Property(row => row.DynamicNext)
            .HasColumnName("dynamic_next")
            .HasColumnType("text")
            .HasColumnOrder(20);
        table.Property(row => row.ProjectionLease)
            .HasColumnName("projection_lease")
            .HasColumnType("uuid")
            .HasColumnOrder(21);
        table.Property(row => row.ProjectionLeaseUntil)
            .HasColumnName("projection_lease_until")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(22);
        table.Property(row => row.TraceParent)
            .HasColumnName("trace_parent")
            .HasColumnType("text")
            .HasColumnOrder(23);

        table.HasIndex(row => new { row.Org, row.Project })
            .HasDatabaseName("active_runs_per_project")
            .HasFilter("(status = ANY (ARRAY['accepted'::text, 'running'::text, 'cancel_requested'::text]))");

        table.HasIndex(row => new { row.Org, row.Project, row.Status, row.CreatedAt })
            .HasDatabaseName("runs_projection");
    }

    private static void ConfigureStepExecutions(EntityTypeBuilder<StepExecutionsRow> table)
    {
        table.ToTable("step_executions", "execution", definition =>
        {
            definition.HasCheckConstraint("step_executions_attempt_check",
                "(attempt > 0)");
            definition.HasCheckConstraint("step_executions_state_check",
                "(state = ANY (ARRAY['running'::text, 'completed'::text, 'failed'::text, 'needs_reconciliation'::text, 'canceled'::text]))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.RunId, row.NodeId })
            .HasName("step_executions_pkey");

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
        table.Property(row => row.NodeId)
            .HasColumnName("node_id")
            .HasColumnType("text")
            .HasColumnOrder(4)
            .ValueGeneratedNever();
        table.Property(row => row.InvocationId)
            .HasColumnName("invocation_id")
            .HasColumnType("uuid")
            .HasColumnOrder(5);
        table.Property(row => row.Attempt)
            .HasColumnName("attempt")
            .HasColumnType("integer")
            .HasColumnOrder(6);
        table.Property(row => row.CapabilityVersion)
            .HasColumnName("capability_version")
            .HasColumnType("uuid")
            .HasColumnOrder(7);
        table.Property(row => row.InputRef)
            .HasColumnName("input_ref")
            .HasColumnType("text")
            .HasColumnOrder(8);
        table.Property(row => row.ResultJson)
            .HasColumnName("result_json")
            .HasColumnType("text")
            .HasColumnOrder(9);
        table.Property(row => row.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .HasColumnOrder(10);
        table.Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(11)
            .HasDefaultValueSql("clock_timestamp()");
        table.Property(row => row.FinishedAt)
            .HasColumnName("finished_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(12);

        table.HasAlternateKey(row => new { row.Org, row.Project, row.RunId, row.InvocationId })
            .HasName("step_executions_org_project_run_id_invocation_id_key");

        table.HasOne<RunsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.RunId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("step_executions_org_project_run_id_fkey");
    }

    private static void ConfigureToolCalls(EntityTypeBuilder<ToolCallsRow> table)
    {
        table.ToTable("tool_calls", "execution", definition =>
        {
            definition.HasCheckConstraint("tool_calls_check",
                "((state = 'confirmed'::text) = (output_ref IS NOT NULL))");
            definition.HasCheckConstraint("tool_calls_request_fingerprint_check",
                "((request_fingerprint IS NULL) OR (request_fingerprint ~ '^[0-9a-f]{64}$'::text))");
            definition.HasCheckConstraint("tool_calls_state_check",
                "(state = ANY (ARRAY['dispatching'::text, 'confirmed'::text, 'unknown'::text]))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.RunId, row.NodeId })
            .HasName("tool_calls_pkey");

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
        table.Property(row => row.NodeId)
            .HasColumnName("node_id")
            .HasColumnType("text")
            .HasColumnOrder(4)
            .ValueGeneratedNever();
        table.Property(row => row.InvocationId)
            .HasColumnName("invocation_id")
            .HasColumnType("uuid")
            .HasColumnOrder(5);
        table.Property(row => row.CapabilityVersion)
            .HasColumnName("capability_version")
            .HasColumnType("uuid")
            .HasColumnOrder(6);
        table.Property(row => row.InputDigest)
            .HasColumnName("input_digest")
            .HasColumnType("text")
            .HasColumnOrder(7);
        table.Property(row => row.HandlerKey)
            .HasColumnName("handler_key")
            .HasColumnType("text")
            .HasColumnOrder(8);
        table.Property(row => row.Mutation)
            .HasColumnName("mutation")
            .HasColumnType("boolean")
            .HasColumnOrder(9);
        table.Property(row => row.DispatchAttempt)
            .HasColumnName("dispatch_attempt")
            .HasColumnType("integer")
            .HasColumnOrder(10);
        table.Property(row => row.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .HasColumnOrder(11);
        table.Property(row => row.OutputRef)
            .HasColumnName("output_ref")
            .HasColumnType("text")
            .HasColumnOrder(12);
        table.Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(13)
            .HasDefaultValueSql("clock_timestamp()");
        table.Property(row => row.FinishedAt)
            .HasColumnName("finished_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(14);
        table.Property(row => row.RequestFingerprint)
            .HasColumnName("request_fingerprint")
            .HasColumnType("text")
            .HasColumnOrder(15);

        table.HasOne<StepExecutionsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.RunId, row.NodeId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("tool_calls_org_project_run_id_node_id_fkey");
    }

    private static void ConfigureToolReconciliation(EntityTypeBuilder<ToolReconciliationRow> table)
    {
        table.ToTable("tool_reconciliation", "execution", definition =>
        {
            definition.HasCheckConstraint("tool_reconciliation_outcome_check",
                "(outcome = ANY (ARRAY['confirmed_effect'::text, 'no_effect'::text]))");
        });
        table.HasKey(row => new { row.Org, row.Project, row.RunId, row.NodeId })
            .HasName("tool_reconciliation_pkey");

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
        table.Property(row => row.NodeId)
            .HasColumnName("node_id")
            .HasColumnType("text")
            .HasColumnOrder(4)
            .ValueGeneratedNever();
        table.Property(row => row.Outcome)
            .HasColumnName("outcome")
            .HasColumnType("text")
            .HasColumnOrder(5);
        table.Property(row => row.EvidenceDigest)
            .HasColumnName("evidence_digest")
            .HasColumnType("text")
            .HasColumnOrder(6);
        table.Property(row => row.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasColumnOrder(7)
            .HasDefaultValueSql("clock_timestamp()");

        table.HasOne<ToolCallsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.RunId, row.NodeId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("tool_reconciliation_org_project_run_id_node_id_fkey");
    }
}
