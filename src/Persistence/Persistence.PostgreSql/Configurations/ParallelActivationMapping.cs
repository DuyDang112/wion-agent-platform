using Microsoft.EntityFrameworkCore;
using WionAgent.Persistence.PostgreSql.Entities;

namespace WionAgent.Persistence.PostgreSql.Configurations;

internal static class ParallelActivationMapping
{
    internal static void Configure(ModelBuilder model)
    {
        var table = model.Entity<ParallelActivationRow>();
        table.ToTable("parallel_activations", "execution");
        table.HasKey(row => new { row.Org, row.Project, row.RunId, row.ForkId })
            .HasName("parallel_activations_pkey");
        table.Property(row => row.Org).HasColumnName("org").HasColumnOrder(1);
        table.Property(row => row.Project).HasColumnName("project").HasColumnOrder(2);
        table.Property(row => row.RunId).HasColumnName("run_id").HasColumnOrder(3);
        table.Property(row => row.ForkId).HasColumnName("fork_id").HasColumnOrder(4);
        table.Property(row => row.JoinId).HasColumnName("join_id").HasColumnOrder(5);
        table.Property(row => row.PredecessorId).HasColumnName("predecessor_id").HasColumnOrder(6);
        table.Property(row => row.InputRef).HasColumnName("input_ref").HasColumnOrder(7);
        table.Property(row => row.ActivatedAt).HasColumnName("activated_at").HasColumnOrder(8)
            .HasDefaultValueSql("clock_timestamp()");

        table.HasOne<RunsRow>().WithMany()
            .HasForeignKey(row => new { row.Org, row.Project, row.RunId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("parallel_activations_org_project_run_id_fkey");
    }
}
