using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using WionAgent.Database.Migrations;
using WionAgent.Persistence.PostgreSql.Reads;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Persistence.Tests;
using Xunit;
using static WionAgent.Persistence.IntegrationTests.P1PlatformFixture;

namespace WionAgent.Persistence.IntegrationTests;

[Collection(P1PlatformCollection.Name)]
public sealed class P1MappingParityTests(PlatformTestPostgres postgres)
{
    [Fact]
    [Trait("Phase", "P1")]
    public async Task ReadModel_AllProjectionsMatchCanonicalColumns_AndRejectSaveChanges()
    {
        await using var canonical = new PlatformDesignTimeDbContextFactory().CreateDbContext([]);
        var options = new DbContextOptionsBuilder<ControlReadDbContext>()
            .UseNpgsql("Host=localhost;Database=unused")
            .Options;
        await using var context = new ControlReadDbContext(options, A1);
        var sources = canonical.GetService<IDesignTimeModel>().Model.GetEntityTypes().ToArray();
        var projections = context.Model.GetEntityTypes().ToArray();
        Assert.Equal(16, projections.Length);
        foreach (var projection in projections)
        {
            var view = StoreObjectIdentifier.View(projection.GetViewName()!, projection.GetViewSchema());
            var source = FindTable(sources, view);
            Assert.Null(projection.FindPrimaryKey());
            AssertColumnsMatch(projection, view, source);
        }

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    [ControlP1Fact]
    [Trait("Phase", "P1")]
    public async Task WriteModel_DraftAndAuditMatchCanonicalMapping_AndTrackRevision()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        var database = await postgres.CreateEmptyAsync(ct);
        await database.MigrateAsync(ct);

        await using var canonical = new PlatformDesignTimeDbContextFactory().CreateDbContext([]);
        await using var dataSource = ScopedPostgresConnection.CreateDataSource(database.Control);
        await using var writer = await ControlWriteDbContext.OpenAsync(dataSource, A1, ct);
        var entities = writer.GetService<IDesignTimeModel>().Model.GetEntityTypes().ToArray();
        var sources = canonical.GetService<IDesignTimeModel>().Model.GetEntityTypes().ToArray();
        Assert.Equal(2, entities.Length);
        foreach (var entity in entities)
        {
            var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
            var source = FindTable(sources, table);
            AssertColumnsMatch(entity, table, source);
            Assert.Equal(PropertyNames(source.FindPrimaryKey()!), PropertyNames(entity.FindPrimaryKey()!));
            Assert.Equal(source.GetIndexes().Select(IndexContract), entity.GetIndexes().Select(IndexContract));

            foreach (var property in entity.GetProperties())
            {
                var original = source.FindProperty(property.Name)!;
                Assert.Equal(original.GetDefaultValueSql(), property.GetDefaultValueSql());
                Assert.Equal(original.ValueGenerated, property.ValueGenerated);
                Assert.Equal(entity.GetTableName() == "drafts" && property.Name == "Revision",
                    property.IsConcurrencyToken);
            }
        }

        Assert.False(canonical.Database.HasPendingModelChanges());
    }

    private static IEntityType FindTable(
        IEnumerable<IEntityType> entities,
        StoreObjectIdentifier relation) =>
        Assert.Single(entities, entity =>
            entity.GetTableName() == relation.Name && entity.GetSchema() == relation.Schema);

    private static void AssertColumnsMatch(
        IEntityType entity,
        StoreObjectIdentifier relation,
        IEntityType source)
    {
        var table = StoreObjectIdentifier.Table(source.GetTableName()!, source.GetSchema());
        foreach (var property in entity.GetProperties())
        {
            var original = source.FindProperty(property.Name);
            Assert.NotNull(original);
            Assert.Equal(original.GetColumnName(table), property.GetColumnName(relation));
            Assert.Equal(original.GetColumnType(table), property.GetColumnType(relation));
            Assert.Equal(original.IsNullable, property.IsNullable);
            Assert.Equal(original.GetPrecision(), property.GetPrecision());
            Assert.Equal(original.GetScale(), property.GetScale());
            Assert.Equal(original.GetValueConverter()?.GetType(), property.GetValueConverter()?.GetType());
        }
    }

    private static string[] PropertyNames(IKey key) => key.Properties.Select(property => property.Name).ToArray();

    private static string IndexContract(IIndex index) =>
        $"{index.GetDatabaseName()}|{index.IsUnique}|{string.Join(",", index.Properties.Select(p => p.Name))}|" +
        string.Join(",", index.IsDescending ?? []);
}
