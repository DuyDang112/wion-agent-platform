using System.Collections.Concurrent;
using System.Text.Json;
using WionAgent.Examples.OrderConnector.Api;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 16_384);
var app = builder.Build();
using var taskOrders = TaskOrderEndpoints.Map(app);
var requests = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
var sessions = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
var mutations = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
app.MapGet("/healthz", () => Results.Ok());
app.MapGet("/stats/{orderId}", (string orderId) => Results.Ok(new
{
    calls = requests.GetValueOrDefault(orderId),
    records = mutations.Values.Count(x => x == orderId)
}));
app.MapPost("/lookup", (JsonElement input) => Results.Ok(Order(input.GetProperty("orderId").GetString()!)));
app.MapPost("/record-review", async (JsonElement input, HttpRequest request) =>
{
    var order = input.GetProperty("orderId").GetString()!;
    var key = request.Headers["Idempotency-Key"].ToString();
    if (key.Length is < 1 or > 256) return Results.BadRequest();
    requests.AddOrUpdate(order, 1, (_, old) => old + 1);
    if (mutations.GetOrAdd(key, order) != order) return Results.Conflict();
    // Deliberate post-commit faults for E2E only, never real order mutations.
    if (order is "ORD-UNKNOWN" or "ORD-RECONCILE" or "ORD-API-RECONCILE") return Results.StatusCode(503);
    if (order is "ORD-DELAY" or "ORD-CANCEL") await Task.Delay(TimeSpan.FromSeconds(20));
    if (order == "ORD-DRAIN")
    {
        await Task.Delay(TimeSpan.FromSeconds(4));
    }

    return Results.Ok(new { orderId = order, status = "recorded" });
});
app.MapPost("/mcp", (JsonElement call, HttpRequest request, HttpResponse response) =>
{
    var method = call.GetProperty("method").GetString();
    if (method == "initialize")
    {
        if (sessions.Count >= 256) return Results.StatusCode(503);
        var session = Guid.NewGuid().ToString("N");
        sessions.TryAdd(session, false);
        response.Headers["Mcp-Session-Id"] = session;
        return Results.Ok(new { jsonrpc = "2.0", id = 1, result = new
        {
            protocolVersion = "2025-06-18", capabilities = new { tools = new { } },
            serverInfo = new { name = "order-connector-demo", version = "1.0" }
        } });
    }
    var sessionId = request.Headers["Mcp-Session-Id"].ToString();
    if (request.Headers["MCP-Protocol-Version"] != "2025-06-18" || !sessions.TryGetValue(sessionId, out var ready))
        return Results.BadRequest();
    if (method == "notifications/initialized")
    {
        if (!sessions.TryUpdate(sessionId, true, false)) return Results.BadRequest();
        return Results.Accepted();
    }
    if (!ready) return Results.BadRequest();
    if (method != "tools/call" || call.GetProperty("params").GetProperty("name").GetString() != "lookup_order")
        return Results.BadRequest();
    var order = call.GetProperty("params").GetProperty("arguments").GetProperty("orderId").GetString()!;
    return Results.Ok(new { jsonrpc = "2.0", id = 2, result = new
    {
        content = Array.Empty<object>(), structuredContent = Order(order), isError = false
    } });
});
app.MapDelete("/mcp", (HttpRequest request) =>
    request.Headers["MCP-Protocol-Version"] == "2025-06-18" &&
    sessions.TryRemove(request.Headers["Mcp-Session-Id"].ToString(), out _)
        ? Results.NoContent() : Results.NotFound());
app.MapGet("/mcp-sessions", () => Results.Ok(new { active = sessions.Count }));
app.Run();

static object Order(string id) => new { orderId = id, status = "delivered", refundable = true };
