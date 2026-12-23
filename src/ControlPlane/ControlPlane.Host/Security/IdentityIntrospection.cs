using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;

namespace WionAgent.ControlPlane.Host.Security;

internal sealed class IdentityIntrospection : IDisposable
{
    private readonly Uri endpoint;
    private readonly string audience;
    private readonly string secret;
    private readonly HttpClient http = new(new SocketsHttpHandler { UseCookies = false, UseProxy = false, AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(4) };
    internal Uri? DevelopmentOrigin { get; }

    internal IdentityIntrospection(IConfiguration config, Uri issuer, string audience, bool development)
    {
        this.audience = audience;
        secret = config["WION_OIDC_INTROSPECTION_SECRET"] ?? "";
        if (secret.Length < 32) throw new InvalidOperationException("Configure the OpenIddict introspection credential.");
        if (config["WION_OIDC_DEVELOPMENT_BACKCHANNEL"] is { } configured)
        {
            if (!development || configured != "http://identity-api:8080/")
                throw new InvalidOperationException("Invalid development identity backchannel.");
            DevelopmentOrigin = new Uri(configured);
        }
        endpoint = new(DevelopmentOrigin ?? issuer, "connect/introspect");
    }

    internal async Task<bool> ActiveAsync(JsonWebToken token, CancellationToken ct)
    {
        try
        {
            using var body = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = audience, ["client_secret"] = secret, ["token"] = token.EncodedToken,
                ["token_type_hint"] = "access_token"
            });
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(4));
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = body };
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (!response.IsSuccessStatusCode) return false;
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            var bytes = new byte[16_385];
            var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, deadline.Token);
            if (count > 16_384) return false;
            using var doc = JsonDocument.Parse(bytes.AsMemory(0, count));
            return doc.RootElement.TryGetProperty("active", out var active) && active.ValueKind == JsonValueKind.True;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    public void Dispose() => http.Dispose();

    internal sealed class DiscoveryBackchannel(Uri issuer, Uri origin) : DelegatingHandler(new SocketsHttpHandler
        { UseProxy = false, UseCookies = false, AllowAutoRedirect = false })
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri is not { } uri ||
                (uri.GetLeftPart(UriPartial.Authority) != issuer.GetLeftPart(UriPartial.Authority) &&
                    uri.GetLeftPart(UriPartial.Authority) != origin.GetLeftPart(UriPartial.Authority)))
                throw new HttpRequestException("Unexpected identity discovery origin.");
            request.RequestUri = new Uri(origin, uri.AbsolutePath);
            request.Headers.Host = issuer.Authority;
            return base.SendAsync(request, ct);
        }
    }
}
