using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

namespace WionAgent.ControlPlane.Host.Security;

internal sealed class IdentityDiscoveryReadiness(
    IConfiguration configuration,
    IOptionsMonitor<JwtBearerOptions> bearerOptions)
{
    internal async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        if (configuration["WION_AUTH_MODE"] != "oidc" ||
            !configuration.GetValue<bool>("WION_OIDC_OPENIDDICT") ||
            string.IsNullOrEmpty(configuration["WION_OIDC_DEVELOPMENT_BACKCHANNEL"]))
        {
            return true;
        }

        var options = bearerOptions.Get(JwtBearerDefaults.AuthenticationScheme);
        var manager = options.ConfigurationManager;
        if (manager is null)
        {
            return false;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            var metadata = await manager.GetConfigurationAsync(deadline.Token).WaitAsync(deadline.Token);
            return metadata.Issuer == options.TokenValidationParameters.ValidIssuer && metadata.SigningKeys.Count > 0;
        }
        catch (Exception error) when (error is InvalidOperationException or HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }
}
