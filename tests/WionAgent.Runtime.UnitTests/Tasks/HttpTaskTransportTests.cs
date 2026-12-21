using System.Net;
using System.Text;
using System.Text.Json;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Definitions;
using Xunit;

namespace WionAgent.Runtime.UnitTests.Tasks;

public sealed class HttpTaskTransportTests
{
    private static readonly HttpConnectionDefinition Connection = new()
    {
        Name = "erp", Version = 1, Origin = "https://erp.example.org"
    };

    private static readonly BoundHttpOperation Operation = new(
        Guid.NewGuid(), Connection.Reference, new HttpOperationDefinition
        {
            Method = "POST", PathTemplate = "/orders/{orderId}/review",
            BodySchema = """{"type":"object","required":["units"],"properties":{"units":{"type":"integer"}},"additionalProperties":false}"""
        });

    [Fact]
    public async Task SendsTheBoundRequestOnceWithStableActionKey()
    {
        const string input = """{"id":"ORD +é","filter":"ready&limit=9","quantity":2}""";
        var reference = JsonPayload.Reference(Guid.NewGuid(), input);
        var request = HttpTaskRequestBinder.Bind(Connection, Operation, Spec(), reference, input);
        Assert.NotNull(request);
        Assert.Equal(request, HttpTaskRequestBinder.Bind(Connection, Operation, Spec(), reference, input));
        Assert.Null(HttpTaskRequestBinder.Bind(Connection, Operation, Spec(), reference,
            """{"id":"ORD +é","filter":"ready&limit=9","quantity":3}"""));

        using var handler = new TransportStub(HttpStatusCode.OK, "application/json", """{"status":"recorded"}""");
        using var transport = new ConnectorTransport(new HttpClient(), declarative: new HttpClient(handler, false));
        Assert.Equal("""{"status":"recorded"}""", await transport.SendTaskAsync(request, "stable-action-key", "synthetic-token", default));
        Assert.Equal(1, handler.Calls);
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("https://erp.example.org/orders/ORD%20%2B%C3%A9/review?filter=ready%26limit%3D9", handler.Endpoint);
        Assert.Equal("""{"units":2}""", handler.Body);
        Assert.Equal("stable-action-key", handler.ActionKey);
        Assert.Equal("Bearer synthetic-token", handler.Authorization);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("one/two")]
    [InlineData("one\\two")]
    [InlineData("%2F")]
    [InlineData("one\r\ntwo")]
    public void RejectsAmbiguousPathValues(string id)
    {
        var input = JsonSerializer.Serialize(new { id, filter = "ready", quantity = 2 });
        Assert.Null(HttpTaskRequestBinder.Bind(Connection, Operation, Spec(), JsonPayload.Reference(Guid.NewGuid(), input), input));
    }

    [Theory]
    [InlineData(302, "application/json", "{}")]
    [InlineData(200, "text/plain", "{}")]
    [InlineData(200, "application/json", "malformed")]
    [InlineData(200, "application/json", "oversized")]
    public async Task RejectsInvalidResponsesAfterOneAttempt(int status, string contentType, string body)
    {
        using var handler = new TransportStub((HttpStatusCode)status, contentType,
            body == "oversized" ? JsonSerializer.Serialize(new string('a', 16_384)) : body);
        using var transport = new ConnectorTransport(new HttpClient(), declarative: new HttpClient(handler, false));
        var request = new BoundHttpRequest("GET", new Uri(Connection.Origin + "/orders"), null, new string('a', 64));
        await Assert.ThrowsAsync<InvalidDataException>(() => transport.SendTaskAsync(request, "stable-action-key", null, default));
        Assert.Equal(1, handler.Calls);
    }

    private static HttpTaskSpec Spec()
    {
        var pin = Operation.Pin();
        return new(Operation.ConnectionVersionId, pin.Id, pin.Digest,
            [new("orderId", "id")], [new("filter", "filter")], [new("units", "quantity")]);
    }

    private sealed class TransportStub(HttpStatusCode status, string contentType, string body) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public HttpMethod? Method { get; private set; }
        public string? Endpoint { get; private set; }
        public string? Body { get; private set; }
        public string? ActionKey { get; private set; }
        public string? Authorization { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Method = request.Method;
            Endpoint = request.RequestUri?.AbsoluteUri;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            ActionKey = request.Headers.GetValues("Idempotency-Key").Single();
            Authorization = request.Headers.Authorization?.ToString();
            return new(status) { Content = new StringContent(body, Encoding.UTF8, contentType) };
        }
    }
}
