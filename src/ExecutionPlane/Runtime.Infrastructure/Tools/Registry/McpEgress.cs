using System.Net;
using System.Net.Sockets;

namespace WionAgent.Runtime.Infrastructure;

public static class McpEgress
{
    private static readonly IPAddress Ipv6Metadata = IPAddress.Parse("fd00:ec2::254");
    public static HttpClient CreateClient() =>
        CreateClient("WION_MCP_ALLOW_LOOPBACK_HTTP", "WION_MCP_PRIVATE_HOSTS", ["connector-demo", "erp-demo", "identity-api"]);

    internal static HttpClient CreateClient(string localSetting, string privateHosts, string[] demoHosts, int maxHeaders = 64) =>
        new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(3),
        PooledConnectionLifetime = TimeSpan.FromMinutes(1),
        MaxConnectionsPerServer = 8,
        MaxResponseHeadersLength = maxHeaders,
        ConnectCallback = (context, ct) => ConnectAsync(context, localSetting, privateHosts, demoHosts, ct)
    }) { Timeout = TimeSpan.FromSeconds(10) };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context,
        string localSetting, string privateHosts, string[] demoHosts, CancellationToken ct)
    {
        var target = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(target.Host, ct);
        var permitted = addresses.Where(ip => AllowsAddress(target.Host, ip, localSetting, privateHosts, demoHosts)).ToArray();
        if (permitted.Length == 0) throw new HttpRequestException("Connector destination denied.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(permitted, target.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static bool AllowsAddress(string host, IPAddress address, string localSetting, string privateHosts, string[] demoHosts)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var demo = !ProductionConfiguration.Enabled && Environment.GetEnvironmentVariable(localSetting) == "true";
        if (IPAddress.IsLoopback(address))
            return demo &&
                Uri.CheckHostName(host) != UriHostNameType.Unknown && (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                    IPAddress.TryParse(host, out var literal) && IPAddress.IsLoopback(literal));

        var privateHost = demo && demoHosts.Contains(host, StringComparer.Ordinal) ||
            (Environment.GetEnvironmentVariable(privateHosts) ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(host, StringComparer.OrdinalIgnoreCase);
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.Equals(Ipv6Metadata)) return false;
            if ((bytes[0] & 0xfe) == 0xfc) return privateHost;
            return (bytes[0] & 0xe0) == 0x20 && !(bytes[0] == 0x20 && (bytes[1] == 2 ||
                bytes[1] == 1 && (bytes[2] == 0 || bytes[2] == 0x0d && bytes[3] == 0xb8)));
        }
        var (a, b, c) = (bytes[0], bytes[1], bytes[2]);
        if (a == 10 || a == 172 && b is >= 16 and <= 31 || a == 192 && b == 168) return privateHost;
        return a is > 0 and < 224 && a != 127 && !(a == 169 && b == 254 || a == 100 && b is >= 64 and <= 127 ||
            a == 192 && (b == 0 || b == 88 && c == 99) || a == 198 && (b is 18 or 19 || b == 51 && c == 100) ||
            a == 203 && b == 0 && c == 113);
    }
}
