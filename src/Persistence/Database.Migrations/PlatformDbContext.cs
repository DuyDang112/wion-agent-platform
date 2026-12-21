using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;
using WionAgent.Persistence.PostgreSql;

namespace WionAgent.Database.Migrations;

public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    internal static DbContextOptions<PlatformDbContext> CreateOptions(NpgsqlConnection connection) =>
        new DbContextOptionsBuilder<PlatformDbContext>().UseNpgsql(connection, ConfigureProvider).Options;

    internal static void ConfigureProvider(NpgsqlDbContextOptionsBuilder provider)
    {
        provider.MigrationsAssembly(typeof(PlatformDbContext).Assembly.GetName().Name);
        provider.MigrationsHistoryTable("__EFMigrationsHistory", "public");
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Conventions.Remove(typeof(ForeignKeyIndexConvention));

    protected override void OnModelCreating(ModelBuilder model) => PlatformModel.Configure(model);
}
