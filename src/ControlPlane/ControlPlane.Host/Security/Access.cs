using WionAgent.ControlPlane.Governance.Infrastructure;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Host.Security;

internal static class Access
{
    internal const string Read = "read";
    internal const string Edit = "edit";
    internal const string Publish = "publish";
    internal const string Operate = "operate";
    internal static void Configure(IServiceCollection services, IConfiguration config)
    {
        var humanScheme = config["WION_AUTH_MODE"] == "local" ? "Local" : JwtBearerDefaults.AuthenticationScheme;
        var auth = services.AddAuthentication("WionBearer")
            .AddPolicyScheme("WionBearer", "Wion bearer", o => o.ForwardDefaultSelector = http =>
                http.Request.Headers.Authorization.ToString().StartsWith("Bearer wisa.", StringComparison.Ordinal)
                    ? ServiceAccountAuthentication.SchemeName : humanScheme)
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, ServiceAccountAuthentication>(
                ServiceAccountAuthentication.SchemeName, _ => { });
        if (config["WION_AUTH_MODE"] == "local")
        {
            services.AddSingleton(LocalCredentials.Load(config));
            auth.AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, LocalAuthentication>("Local", _ => { });
        }
        else if (config["WION_AUTH_MODE"] == "oidc")
        {
            var authority = config["WION_OIDC_AUTHORITY"];
            var audience = config["WION_OIDC_AUDIENCE"];
            bool localIssuer = config.GetValue<bool>("WION_OIDC_DEVELOPMENT") && !ProductionConfiguration.Enabled;
            if (!Uri.TryCreate(authority, UriKind.Absolute, out var uri) ||
                (uri.Scheme != "https" && !(localIssuer && uri.Scheme == "http" && uri.IsLoopback)) || string.IsNullOrWhiteSpace(audience))
            {
                throw new InvalidOperationException("Configure HTTPS WION_OIDC_AUTHORITY and WION_OIDC_AUDIENCE.");
            }

            var openIddict = config.GetValue<bool>("WION_OIDC_OPENIDDICT");
            if (openIddict)
            {
                services.AddSingleton(_ => new IdentityIntrospection(config, uri, audience, localIssuer));
            }

            auth.AddJwtBearer(o =>
            {
                o.Authority = authority;
                o.Audience = audience;
                o.RequireHttpsMetadata = uri.Scheme == "https";
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = openIddict ? uri.AbsoluteUri : null,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true,
                    RequireExpirationTime = true,
                    RoleClaimType = "role",
                    NameClaimType = "sub",
                    ClockSkew = TimeSpan.FromSeconds(30)
                };
                if (openIddict)
                {
                    if (config["WION_OIDC_DEVELOPMENT_BACKCHANNEL"] is { } backchannel)
                    {
                        if (!localIssuer || backchannel != "http://identity-api:8080/")
                        {
                            throw new InvalidOperationException("Invalid development identity backchannel.");
                        }

                        o.BackchannelHttpHandler = new IdentityIntrospection.DiscoveryBackchannel(uri, new Uri(backchannel));
                    }
                    o.TokenValidationParameters.ValidTypes = ["at+jwt"];
                    o.Events = new JwtBearerEvents
                    {
                        OnTokenValidated = async ctx =>
                        {
                            var principal = ctx.Principal;
                            if (principal?.FindFirstValue("wion_actor_type") != "human" ||
                                principal.FindAll("scope").SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                                    .Contains("wionagent_api", StringComparer.Ordinal) != true ||
                                ctx.SecurityToken is not Microsoft.IdentityModel.JsonWebTokens.JsonWebToken token ||
                                !await ctx.HttpContext.RequestServices.GetRequiredService<IdentityIntrospection>()
                                    .ActiveAsync(token, ctx.HttpContext.RequestAborted))
                            {
                                ctx.Fail("API access token required.");
                            }
                        }
                    };
                }
            });
        }
        else
        {
            throw new InvalidOperationException("Set WION_AUTH_MODE=local (demo) or oidc.");
        }

        services.AddAuthorization(o =>
        {
            void Policy(string name, params string[] roles) => o.AddPolicy(name, p => p.RequireAuthenticatedUser()
                .RequireAssertion(c => c.Resource is HttpContext http &&
                    http.Items.TryGetValue(ProjectAccessMiddleware.AccessKey, out var value) &&
                    value is ProjectAccess grant &&
                    (grant.OrgRole == "admin" || (grant.ProjectRole is { } role && roles.Contains(role)) || grant.Permissions.Contains(name))));
            Policy(Read, "admin", "reader", "editor", "publisher", "operator");
            Policy(Edit, "admin", "editor");
            Policy(Publish, "admin", "publisher");
            Policy(Operate, "admin", "operator");
            Policy("org-admin");
            Policy("project-admin", "admin");
        });
    }
    internal static bool IsPlatformAdmin(string actor, IConfiguration config) =>
        actor is { Length: > 0 and <= 256 } && !actor.StartsWith("service:", StringComparison.Ordinal) &&
        (config["WION_AUTH_MODE"] == "local" ? actor == "local:platform-admin" :
            (config["WION_PLATFORM_ADMIN_SUBJECTS"] ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Contains(actor, StringComparer.Ordinal));

    internal static string Actor(ClaimsPrincipal principal) => principal.FindFirstValue("sub")!;
}
