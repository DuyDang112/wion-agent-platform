using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace WionAgent.Identity.Api;

internal sealed class IdentityDatabase(DbContextOptions<IdentityDatabase> options) : IdentityDbContext<IdentityUser>(options);

internal sealed class IdentityDatabaseFactory : IDesignTimeDbContextFactory<IdentityDatabase>
{
    public IdentityDatabase CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<IdentityDatabase>()
            .UseNpgsql(Environment.GetEnvironmentVariable("WION_IDENTITY_CONNECTION") ??
                "Host=localhost;Database=wion_identity;Username=wion_identity")
            .UseOpenIddict().Options);
}
