using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace WionAgent.Database.Migrations;

public sealed class PlatformDesignTimeDbContextFactory : IDesignTimeDbContextFactory<PlatformDbContext>
{
    public PlatformDbContext CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<PlatformDbContext>()
            .UseNpgsql("Host=localhost;Database=wion_platform_design_time", provider =>
            {
                provider.MigrationsAssembly(typeof(PlatformDbContext).Assembly.GetName().Name);
                provider.MigrationsHistoryTable("__EFMigrationsHistory", "public");
            })
            .Options);
}
