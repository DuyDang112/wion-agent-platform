using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Temporalio.Client;
using Temporalio.Worker;

namespace WionAgent.Runtime.Temporal;

public static class TemporalHost
{
    public static string Address => Environment.GetEnvironmentVariable("TEMPORAL_ADDRESS") ?? "localhost:7233";
    public static string Namespace => Environment.GetEnvironmentVariable("TEMPORAL_NAMESPACE") ?? "default";

    public static async Task<TemporalClient> ConnectAsync()
    {
        var options = new TemporalClientConnectOptions(Address) { Namespace = Namespace };
        var cert = Environment.GetEnvironmentVariable("TEMPORAL_CLIENT_CERT_FILE");
        var key = Environment.GetEnvironmentVariable("TEMPORAL_CLIENT_KEY_FILE");
        var apiKey = Environment.GetEnvironmentVariable("TEMPORAL_API_KEY");
        bool tls = Environment.GetEnvironmentVariable("TEMPORAL_TLS") == "true";
        if ((cert is null) != (key is null) || (cert is not null || !string.IsNullOrEmpty(apiKey)) && !tls ||
            cert is not null && !string.IsNullOrEmpty(apiKey))
            throw new InvalidOperationException("Temporal credentials require TLS and one authentication mode.");
        if (tls)
        {
            var ca = Environment.GetEnvironmentVariable("TEMPORAL_ROOT_CA_FILE");
            options.Tls = new TlsOptions
            {
                ServerRootCACert = ca is null ? null : File.ReadAllBytes(ca),
                ClientCert = cert is null ? null : File.ReadAllBytes(cert),
                ClientPrivateKey = key is null ? null : File.ReadAllBytes(key)
            };
            options.ApiKey = apiKey;
        }
        return await TemporalClient.ConnectAsync(options);
    }

    public static async Task RunWorkerAsync(IHost host, TemporalWorkerOptions options)
    {
        await host.StartAsync();
        var ct = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        try
        {
            using var worker = new TemporalWorker(await ConnectAsync(), options);
            Console.WriteLine($"Worker polling {options.TaskQueue}");
            try { await worker.ExecuteAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        }
        finally { await host.StopAsync(); }
    }
}
