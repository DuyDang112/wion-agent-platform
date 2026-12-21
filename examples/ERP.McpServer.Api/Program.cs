using System.Security.Claims;
using ModelContextProtocol.Server;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using WionAgent.Examples.ERP.McpServer.Api;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Logging.AddFilter("OpenIddict", LogLevel.Warning);
builder.Logging.AddFilter("ModelContextProtocol", LogLevel.Warning);
var config = builder.Configuration;
var development = config.GetValue<bool>("ERP_MCP_DEVELOPMENT") && !config.GetValue<bool>("WION_PRODUCTION");
var issuer = ReadUri("ERP_MCP_ISSUER", false);
var backchannel = ReadUri("ERP_MCP_INTROSPECTION_ENDPOINT", true);
var secret = config["ERP_MCP_INTROSPECTION_SECRET"];
if (secret is not { Length: >= 32 }) throw new InvalidOperationException("ERP introspection credential required.");

const string audience = "wionagent-erp";
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 32_768);
var httpContext = new HttpContextAccessor();
builder.Services.AddSingleton<IHttpContextAccessor>(httpContext);
builder.Services.AddAuthentication(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
builder.Services.AddOpenIddict().AddValidation(options =>
{
    options.SetIssuer(issuer);
    options.SetConfiguration(new OpenIddictConfiguration { Issuer = issuer, IntrospectionEndpoint = backchannel });
    options.AddAudiences(audience);
    options.UseIntrospection().SetClientId(audience).SetClientSecret(secret);
    options.UseSystemNetHttp().ConfigureHttpClientHandler(handler =>
    {
        handler.AllowAutoRedirect = false;
        handler.UseCookies = false;
        handler.UseProxy = false;
    }).ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(4));
    options.UseAspNetCore().DisableAccessTokenExtractionFromBodyForm().DisableAccessTokenExtractionFromQueryString();
});
builder.Services.AddAuthorization(options => options.AddPolicy("erp-read", policy => policy
    .RequireAuthenticatedUser().RequireClaim("wion_actor_type", "machine")
    .RequireAssertion(context => context.User.HasScope("mcp_erp_read") &&
        Guid.TryParse(context.User.FindFirstValue("org"), out var org) && org != Guid.Empty &&
        Guid.TryParse(context.User.FindFirstValue("project"), out var project) && project != Guid.Empty)));
builder.Services.AddMcpServer()
    .WithHttpTransport(options => options.Stateless = true)
    .WithTools([ErpTools.Create(httpContext)]);
var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapMcp("/mcp").RequireAuthorization("erp-read");
if (development)
    app.MapGet("/demo/lookup-count", () => Results.Ok(new { received = ErpTools.LookupCount }))
        .RequireAuthorization("erp-read");
app.MapGet("/healthz", () => Results.Ok());
app.Run();

Uri ReadUri(string name, bool allowInternalBackchannel)
{
    if (!Uri.TryCreate(config[name], UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
        uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
        !(uri.Scheme == "https" || development && uri.Scheme == "http" &&
            (uri.IsLoopback || allowInternalBackchannel && uri.Host == "identity-api" && uri.Port == 8080)))
        throw new InvalidOperationException($"Invalid {name}.");
    return uri;
}
