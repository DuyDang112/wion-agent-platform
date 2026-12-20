using System.Net;
using System.Text;
using System.Text.Json;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios.Governance;

public sealed class McpTransportTests
{
    private static readonly Uri Endpoint = new("https://erp.example.invalid/mcp");
    private const string Input = """{"type":"object","properties":{"orderId":{"type":"string"}},"required":["orderId"],"additionalProperties":false}""";
    private const string Output = """{"type":"object","properties":{"status":{"type":"string"}},"required":["status"],"additionalProperties":false}""";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DriftPreventsCallAndMatchingPinAcceptsStreamableHttp(bool drift)
    {
        using var handler = new Server(drift);
        using var transport = new ConnectorTransport(new HttpClient(handler, disposeHandler: false));
        var connector = new McpConnector(transport);
        var advertised = new McpDiscoveredTool("lookup", null, Input, Output);
        var call = connector.CallAsync(Endpoint, "lookup", """{"orderId":"ORD-1001"}""", "run-action", default,
            "synthetic-bearer", false, expectedTool: advertised);
        if (drift)
            await Assert.ThrowsAsync<InvalidDataException>(() => call);
        else
            Assert.Equal("""{"status":"confirmed"}""", await call);
        Assert.Equal(drift ? 0 : 1, handler.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TransportFailureOrTimeoutDoesNotRepeatHandshake(bool timeout)
    {
        using var handler = new FaultyServer(timeout);
        using var transport = new ConnectorTransport(new HttpClient(handler, disposeHandler: false));
        using var deadline = new CancellationTokenSource();
        var request = new McpConnector(transport).ListToolsAsync(Endpoint, "synthetic-bearer", deadline.Token);
        await handler.Received.Task;
        if (timeout)
        {
            deadline.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        }
        else await Assert.ThrowsAsync<HttpRequestException>(() => request);
        Assert.Equal(1, handler.Attempts);
    }

    private sealed class Server(bool drift) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(Endpoint, request.RequestUri);
            Assert.Equal("synthetic-bearer", request.Headers.Authorization?.Parameter);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var root = body.RootElement;
            var method = root.GetProperty("method").GetString();
            if (method == "notifications/initialized") return new(HttpStatusCode.Accepted);
            var id = root.GetProperty("id").GetInt32();
            var result = method switch
            {
                "initialize" => """{"protocolVersion":"2025-06-18","capabilities":{"tools":{}}}""",
                "tools/list" => $$$"""{"tools":[{"name":"lookup","inputSchema":{{{Input}}},"outputSchema":{{{(drift ? Input : Output)}}}}]}""",
                "tools/call" => """{"structuredContent":{"status":"confirmed"}}""",
                _ => throw new InvalidOperationException("Unexpected MCP request.")
            };
            if (method == "tools/call") Calls++;
            var frame = $"event: message\ndata: {{\"jsonrpc\":\"2.0\",\"id\":{id},\"result\":{result}}}\n\n";
            return new(HttpStatusCode.OK) { Content = new StringContent(frame, Encoding.UTF8, "text/event-stream") };
        }
    }

    private sealed class FaultyServer(bool timeout) : HttpMessageHandler
    {
        internal TaskCompletionSource Received { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Attempts { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Attempts++;
            Received.TrySetResult();
            if (timeout) await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new HttpRequestException("Synthetic connection failure.");
        }
    }
}
