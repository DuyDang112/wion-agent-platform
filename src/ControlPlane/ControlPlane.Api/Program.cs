using System.Text.Json.Serialization;
using System.Diagnostics;
using System.Threading.RateLimiting;
using WionAgent.Runtime.Abstractions.Operations;
using Microsoft.OpenApi;
using WionAgent.ControlPlane.Api;
using WionAgent.ControlPlane.Api.Security;
using WionAgent.Runtime.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration.GetValue<bool>("WION_LEGACY_PROJECT_ROUTES") &&
    (builder.Configuration["WION_AUTH_MODE"] != "local" || builder.Configuration["WION_WORKER_MODE"] != "dedicated"))
    throw new InvalidOperationException("Legacy routes require explicit local dedicated mode.");
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 65_536);
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    o.SerializerOptions.AllowDuplicateProperties = false;
    o.SerializerOptions.MaxDepth = 32;
});
builder.Services.AddProblemDetails();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
        RateLimitPartition.GetConcurrencyLimiter("api", _ => new ConcurrencyLimiterOptions
        { PermitLimit = 128, QueueLimit = 0 }));
});
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddPostgreSqlExecutionStore(PostgreSqlRegistration.ConnectionString, "operator");
builder.Services.AddControlPlane(builder.Configuration);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new OpenApiInfo { Title = "WionAgent Control Plane", Version = "v2.1-preview" });
    o.CustomSchemaIds(t => (t.FullName ?? t.Name).Replace("+", "."));
    o.AddSecurityDefinition("bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        Description = "Use a scoped OAuth2 access token, or a role-specific token in explicit local demo mode."
    });
    o.AddSecurityRequirement(doc => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("bearer", doc)] = []
    });
});

var app = builder.Build();
// Detect incorrect encryption configuration at startup.
_ = app.Services.GetRequiredService<ProviderCredentialVault>();
app.Use(async (http, next) =>
{
    long start = Stopwatch.GetTimestamp();
    try { await next(http); }
    finally
    {
        int status = http.Response.StatusCode;
        ExecutionTelemetry.Record(status >= 500 ? "http_error" : status >= 400 ? "http_rejected" : "http_ok", start);
    }
});
app.UseExceptionHandler();
app.UseStatusCodePages();
if (builder.Configuration.GetValue<bool>("WION_SWAGGER_ENABLED"))
{
    app.UseSwagger();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/swagger/v1/swagger.json", "WionAgent v1"));
}
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<ProjectAccessMiddleware>();
app.UseAuthorization();
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" })).AllowAnonymous().WithTags("Health");
OperationalEndpoints.Map(app);
app.MapControlPlane();
app.Run();
