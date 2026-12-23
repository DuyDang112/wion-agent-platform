using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace WionAgent.Identity.Api;

internal sealed class IdentityDatabase(DbContextOptions<IdentityDatabase> options) : IdentityDbContext<IdentityUser>(options)
{
    internal static string RequireConnection(IConfiguration configuration) =>
        configuration["WION_IDENTITY_CONNECTION"] ?? throw new InvalidOperationException("Dedicated identity database required.");

    internal static void Configure(DbContextOptionsBuilder builder, string connection)
    {
        builder.UseNpgsql(connection);
        builder.UseOpenIddict();
    }
}

internal sealed class IdentityDatabaseFactory : IDesignTimeDbContextFactory<IdentityDatabase>
{
    public IdentityDatabase CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<IdentityDatabase>();
        var connection = Environment.GetEnvironmentVariable("WION_IDENTITY_CONNECTION")
            ?? "Host=localhost;Database=wion_identity;Username=wion_identity";
        IdentityDatabase.Configure(options, connection);
        return new IdentityDatabase(options.Options);
    }
}
