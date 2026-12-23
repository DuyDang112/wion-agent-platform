using System.Diagnostics;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using WionAgent.ControlPlane.Host.Http;
using WionAgent.ControlPlane.Host.OpenApi;
using WionAgent.ControlPlane.Host.Security;
using WionAgent.Runtime.Abstractions.Operations;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Host.Hosting;

internal static class ControlPlanePipeline
{
    internal static void AddControlPlaneHttp(this IServiceCollection services)
    {
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
            options.SerializerOptions.AllowDuplicateProperties = false;
            options.SerializerOptions.MaxDepth = 32;
        });
        services.AddProblemDetails();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
                RateLimitPartition.GetConcurrencyLimiter("api", _ => new ConcurrencyLimiterOptions
                {
                    PermitLimit = 128,
                    QueueLimit = 0
                }));
        });
        services.AddExceptionHandler<ApiExceptionHandler>();
    }

    internal static void UseControlPlanePipeline(this WebApplication app)
    {
        // Load the vault at startup so invalid encryption configuration fails before serving HTTP.
        _ = app.Services.GetRequiredService<ProviderCredentialVault>();
        app.Use(RecordRequestAsync);
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseControlPlaneOpenApi();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseMiddleware<ProjectAccessMiddleware>();
        app.UseAuthorization();
    }

    private static async Task RecordRequestAsync(
        HttpContext context,
        RequestDelegate next)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            await next(context);
        }
        finally
        {
            var status = context.Response.StatusCode;
            var outcome = status >= 500 ? "http_error" : status >= 400 ? "http_rejected" : "http_ok";
            ExecutionTelemetry.Record(outcome, start);
        }
    }
}
