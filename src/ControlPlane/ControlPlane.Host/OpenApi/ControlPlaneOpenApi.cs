using Microsoft.OpenApi;

namespace WionAgent.ControlPlane.Host.OpenApi;

internal static class ControlPlaneOpenApi
{
    internal static void AddControlPlaneOpenApi(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "WionAgent Control Plane",
                Version = "v1"
            });
            options.CustomSchemaIds(type => (type.FullName ?? type.Name).Replace('+', '.'));
            options.AddSecurityDefinition("bearer", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                Description = "Use a scoped OAuth2 access token, or a role-specific token in explicit local demo mode."
            });
            options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("bearer", document)] = []
            });
        });
    }

    internal static void UseControlPlaneOpenApi(this WebApplication app)
    {
        if (app.Configuration.GetValue<bool>("WION_SWAGGER_ENABLED"))
        {
            app.UseSwagger();
            app.UseSwaggerUI(options => options.SwaggerEndpoint("/swagger/v1/swagger.json", "WionAgent v1"));
        }
    }
}
