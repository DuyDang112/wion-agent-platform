using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace WionAgent.Identity.Api;

internal static class IdentityRegistration
{
    internal static void AddIdentityPlane(this WebApplicationBuilder builder, IdentitySettings settings)
    {
        var config = builder.Configuration;
        var connection = config["WION_IDENTITY_CONNECTION"] ?? throw new InvalidOperationException("Dedicated identity database required.");
        builder.Services.AddSingleton(settings);
        builder.Services.AddDbContext<IdentityDatabase>(options =>
        {
            options.UseNpgsql(connection);
            options.UseOpenIddict();
        });
        builder.Services.AddIdentity<IdentityUser, IdentityRole>(options =>
        {
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            options.Password.RequiredLength = 12;
        }).AddEntityFrameworkStores<IdentityDatabase>().AddDefaultTokenProviders();
        builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);
        builder.Services.ConfigureApplicationCookie(options =>
        {
            options.LoginPath = "/login";
            options.Cookie.Name = "__Host-wion-identity";
            if (settings.Development) options.Cookie.Name = "wion-identity-dev";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = settings.Development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(15);
            options.SlidingExpiration = false;
        });
        builder.Services.AddAntiforgery(o => o.Cookie.SecurePolicy =
            settings.Development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always);
        if (!settings.Development)
        {
            var directory = config["WION_IDENTITY_DATA_PROTECTION_PATH"] ?? throw new InvalidOperationException("Persistent shared data protection key ring required.");
            builder.Services.AddDataProtection().SetApplicationName("WionAgent.Identity")
                .PersistKeysToFileSystem(new DirectoryInfo(directory));
        }
        builder.Services.AddOpenIddict()
            .AddCore(o => o.DisableEntityCaching().UseEntityFrameworkCore().UseDbContext<IdentityDatabase>())
            .AddServer(o =>
            {
                o.SetIssuer(settings.Issuer);
                o.SetAuthorizationEndpointUris("connect/authorize");
                o.SetTokenEndpointUris("connect/token");
                o.SetRevocationEndpointUris("connect/revoke");
                o.SetIntrospectionEndpointUris("connect/introspect");
                o.SetEndSessionEndpointUris("connect/logout");
                o.AllowAuthorizationCodeFlow().RequireProofKeyForCodeExchange();
                o.AllowClientCredentialsFlow();
                o.AllowRefreshTokenFlow();
                o.RegisterScopes(Scopes.OpenId, Scopes.Profile, Scopes.OfflineAccess, IdentitySettings.ApiScope);
                o.RegisterScopes("mcp_erp_read");
                foreach (var machineScope in settings.Machines.Values.Select(x => x.Scope).Distinct()) o.RegisterScopes(machineScope);
                o.SetAccessTokenLifetime(TimeSpan.FromMinutes(5));
                o.SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(2));
                o.SetRefreshTokenLifetime(TimeSpan.FromHours(8));
                o.SetRefreshTokenReuseLeeway(TimeSpan.Zero);
                o.AddEventHandler<OpenIddict.Server.OpenIddictServerEvents.HandleIntrospectionRequestContext>(handler => handler
                    .UseScopedHandler<IdentityAccessState>()
                    .SetOrder(OpenIddict.Server.OpenIddictServerHandlers.Introspection.AttachPrincipal.Descriptor.Order + 1));
                // JWT access tokens are signed and audience-restricted. Codes/refresh tokens stay encrypted.
                o.DisableAccessTokenEncryption();
                if (settings.Development)
                {
                    o.AddDevelopmentSigningCertificate();
                    o.AddDevelopmentEncryptionCertificate();
                }
                else
                {
                    o.AddSigningCertificate(Certificate(config, "SIGNING"));
                    o.AddEncryptionCertificate(Certificate(config, "ENCRYPTION"));
                }
                var aspnet = o.UseAspNetCore().EnableAuthorizationEndpointPassthrough().EnableTokenEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough();
                if (settings.Development && settings.Issuer.Scheme == "http") aspnet.DisableTransportSecurityRequirement();
            })
            .AddValidation(o =>
            {
                o.UseLocalServer();
                o.AddAudiences(IdentitySettings.ApiResource);
                o.EnableTokenEntryValidation();
                o.EnableAuthorizationEntryValidation();
                o.UseAspNetCore().DisableAccessTokenExtractionFromBodyForm().DisableAccessTokenExtractionFromQueryString();
            });
        builder.Services.AddAuthorization();
    }

    private static X509Certificate2 Certificate(IConfiguration config, string role) =>
        X509CertificateLoader.LoadPkcs12FromFile(
            config[$"WION_IDENTITY_{role}_PFX"] ?? throw new InvalidOperationException($"{role} certificate required."),
            config[$"WION_IDENTITY_{role}_PASSWORD"]);
}
