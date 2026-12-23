using Microsoft.EntityFrameworkCore;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Persistence.Tests;
using Xunit;
using static WionAgent.Persistence.IntegrationTests.P1PlatformFixture;

namespace WionAgent.Persistence.IntegrationTests;

[Collection(P1PlatformCollection.Name)]
public sealed class P1WriteContextTests(PlatformTestPostgres postgres)
{
    [ControlP1Fact]
    [Trait("Phase", "P1")]
    public async Task Query_ReusedConnection_DoesNotLeakScope()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        var database = await postgres.CreateEmptyAsync(ct);
        await database.MigrateAsync(ct);
        foreach (var (scope, name) in new[] { (A1, "A1"), (A2, "A2"), (B, "B") })
        {
            await SeedDraftAsync(database, scope, name, ct);
        }

        await using var source = ScopedPostgresConnection.CreateDataSource(database.Control);
        int? pid = null;
        foreach (var (scope, name) in new[] { (A1, "A1"), (B, "B"), (A2, "A2"), (A1, "A1") })
        {
            await using var context = await ControlWriteDbContext.OpenAsync(source, scope, ct);
            var connection = Assert.IsType<NpgsqlConnection>(context.Database.GetDbConnection());
            pid ??= connection.ProcessID;
            Assert.Equal(pid, connection.ProcessID);
            var row = await context.Drafts.IgnoreQueryFilters().SingleAsync(ct);
            Assert.Equal((scope.OrganizationId, scope.ProjectId, name), (row.Org, row.Project, row.Name));
        }

        await using var unbound = await source.OpenConnectionAsync(ct);
        Assert.Equal(pid, unbound.ProcessID);
        await using var query = new NpgsqlCommand("SELECT count(*) FROM control.drafts", unbound);
        Assert.Equal(0L, await query.ExecuteScalarAsync(ct));
    }

    [ControlP1Fact]
    [Trait("Phase", "P1")]
    public async Task SaveChanges_FailedAudit_RollsBackMutation()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        var database = await postgres.CreateEmptyAsync(ct);
        await database.MigrateAsync(ct);
        await SeedDraftAsync(database, A1, "original", ct);

        await using var source = ScopedPostgresConnection.CreateDataSource(database.Control);
        var failedAuditId = Guid.NewGuid();
        await using (var writer = await ControlWriteDbContext.OpenAsync(source, A1, ct))
        {
            var draft = await writer.Drafts.SingleAsync(ct);
            draft.Name = "updated";
            draft.Revision++;
            await using var transaction = await writer.Database.BeginTransactionAsync(ct);
            await writer.SaveChangesAsync(ct);

            writer.Audit.Add(NewAudit(failedAuditId, actor: ""));
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => writer.SaveChangesAsync(ct));
            var failure = Assert.IsType<PostgresException>(error.InnerException);
            Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
            Assert.Equal("audit_actor_check", failure.ConstraintName);
        }

        await using var reader = await ControlWriteDbContext.OpenAsync(source, A1, ct);
        var persisted = await reader.Drafts.AsNoTracking().SingleAsync(ct);
        Assert.Equal(("original", 7L), (persisted.Name, persisted.Revision));
        Assert.False(await reader.Audit.AnyAsync(row => row.Id == failedAuditId, ct));
    }

    [ControlP1Fact]
    [Trait("Phase", "P1")]
    public async Task SaveChanges_StaleOriginalRevision_RejectsSecondWriterAndAudit()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        var database = await postgres.CreateEmptyAsync(ct);
        await database.MigrateAsync(ct);
        await SeedDraftAsync(database, A1, "original", ct);

        var options = new NpgsqlConnectionStringBuilder(database.Control) { MaxPoolSize = 2 };
        await using var dataSource = ScopedPostgresConnection.CreateDataSource(options.ConnectionString);
        var winningAudit = Guid.NewGuid();
        var losingAudit = Guid.NewGuid();
        await using (var first = await ControlWriteDbContext.OpenAsync(dataSource, A1, ct))
        await using (var second = await ControlWriteDbContext.OpenAsync(dataSource, A1, ct))
        {
            var current = await first.Drafts.SingleAsync(ct);
            var stale = await second.Drafts.SingleAsync(ct);
            Assert.Equal(current.Revision, stale.Revision);

            current.Name = "winner";
            current.Revision++;
            first.Audit.Add(NewAudit(winningAudit, "fixture"));
            await first.SaveChangesAsync(ct);

            stale.Name = "loser";
            stale.Revision++;
            second.Audit.Add(NewAudit(losingAudit, "fixture"));
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(ct));
        }

        await using var reader = await ControlWriteDbContext.OpenAsync(dataSource, A1, ct);
        var draft = await reader.Drafts.AsNoTracking().SingleAsync(ct);
        Assert.Equal(("winner", 8L), (draft.Name, draft.Revision));
        Assert.Equal(winningAudit, (await reader.Audit.AsNoTracking().SingleAsync(ct)).Id);
    }

    [ControlP1Fact]
    [Trait("Phase", "P1")]
    public async Task SaveChanges_ForeignScopeAndPublicationChanges_AreRejected()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        var database = await postgres.CreateEmptyAsync(ct);
        await database.MigrateAsync(ct);
        await SeedDraftAsync(database, A1, "original", ct);

        await using var source = ScopedPostgresConnection.CreateDataSource(database.Control);
        await using var writer = await ControlWriteDbContext.OpenAsync(source, A1, ct);
        var draft = await writer.Drafts.SingleAsync(ct);
        draft.PublishedRevision = 7;
        await Assert.ThrowsAsync<InvalidOperationException>(() => writer.SaveChangesAsync(ct));

        writer.ChangeTracker.Clear();
        var audit = NewAudit(Guid.NewGuid(), "fixture");
        audit.Project = B.ProjectId;
        writer.Audit.Add(audit);
        await Assert.ThrowsAsync<InvalidOperationException>(() => writer.SaveChangesAsync(ct));

        writer.ChangeTracker.Clear();
        Assert.Null((await writer.Drafts.AsNoTracking().SingleAsync(ct)).PublishedRevision);
        Assert.False(await writer.Audit.AnyAsync(ct));
    }

    private static AuditRow NewAudit(
        Guid id,
        string actor) => new()
        {
            Org = A1.OrganizationId,
            Project = A1.ProjectId,
            Id = id,
            TargetId = DraftId,
            Actor = actor,
            Action = "draft.updated",
            Revision = 8
        };
}
