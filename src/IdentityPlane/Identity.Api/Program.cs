using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using WionAgent.Identity.Api;

var migrationOnly = args is ["--migrate"];
var provisionOnly = args is ["--provision"];
var builder = WebApplication.CreateBuilder(migrationOnly || provisionOnly ? [] : args);
var connection = IdentityDatabase.RequireConnection(builder.Configuration);
if (migrationOnly)
{
    var options = new DbContextOptionsBuilder<IdentityDatabase>();
    IdentityDatabase.Configure(options, connection);
    await using var database = new IdentityDatabase(options.Options);
    using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
    await database.Database.MigrateAsync(deadline.Token);
    return;
}

builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Logging.AddFilter("OpenIddict", LogLevel.Warning);
var settings = IdentitySettings.Load(builder.Configuration);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 32_768);
builder.AddIdentityPlane(settings, connection);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
        RateLimitPartition.GetConcurrencyLimiter("identity", _ => new ConcurrencyLimiterOptions { PermitLimit = 64, QueueLimit = 0 }));
});
var app = builder.Build();
await IdentityBootstrap.InitializeAsync(app, settings, provisionOnly);
if (provisionOnly)
{
    return;
}
app.Use(async (http, next) =>
{
    http.Response.Headers.CacheControl = "no-store";
    http.Response.Headers["Referrer-Policy"] = "no-referrer";
    http.Response.Headers["X-Content-Type-Options"] = "nosniff";
    http.Response.Headers["Content-Security-Policy"] = http.Request.Path.StartsWithSegments("/identity")
        ? "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'"
        : "default-src 'none'; form-action 'self'; frame-ancestors 'none'";
    await next(http);
});
if (IdentityConsole.IsInstalled(app.Environment)) app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
LoginEndpoints.Map(app);
AuthorizationEndpoints.Map(app);
IdentityAdministration.Map(app);
IdentityConsole.Map(app);
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
app.Run();
