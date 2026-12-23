using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql;
using WionAgent.Database.Migrations;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using Xunit;
using static WionAgent.Persistence.IntegrationTests.P1PlatformFixture;

namespace WionAgent.Persistence.IntegrationTests;

public sealed class P4ResourceMappingTests
{
    [Fact]
    [Trait("Phase", "P4")]
    public async Task ResourceModel_UsesCanonicalMappingAndGuardsWrites()
    {
        await using var platform = new PlatformDesignTimeDbContextFactory().CreateDbContext([]);
        await using var source = NpgsqlDataSource.Create("Host=localhost;Database=unused");
        await using var resources = ResourcesDbContext.CreateScoped(source, A1, []);
        var canonical = platform.GetService<IDesignTimeModel>().Model.GetEntityTypes();
        var resourceRows = resources.GetService<IDesignTimeModel>().Model.GetEntityTypes();
        Assert.All(resourceRows, resource =>
        {
            var table = StoreObjectIdentifier.Table(resource.GetTableName()!, resource.GetSchema());
            var original = Assert.Single(canonical, entity =>
                entity.GetTableName() == table.Name && entity.GetSchema() == table.Schema);
            Assert.Equal(original.FindPrimaryKey()!.Properties.Select(property => property.Name),
                resource.FindPrimaryKey()!.Properties.Select(property => property.Name));
            Assert.All(resource.GetProperties(), property => AssertProperty(original, property, table));
        });
        Assert.False(platform.Database.HasPendingModelChanges());

        resources.Add(new HttpConnectionsRow { Org = A1.OrganizationId, Project = Guid.NewGuid(), Name = "foreign" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => resources.SaveChangesAsync());
    }

    private static void AssertProperty(
        IEntityType canonical,
        IProperty property,
        StoreObjectIdentifier table)
    {
        var original = canonical.FindProperty(property.Name);
        Assert.NotNull(original);
        Assert.Equal(original.GetColumnName(table), property.GetColumnName(table));
        Assert.Equal(original.GetColumnType(table), property.GetColumnType(table));
        Assert.Equal(original.IsNullable, property.IsNullable);
        Assert.Equal(original.GetDefaultValueSql(), property.GetDefaultValueSql());
        var token = property.Name == "Revision" &&
            table.Name is "http_connections" or "mcp_connections" or "organization_model_providers";
        Assert.Equal(token, property.IsConcurrencyToken);
    }
}
