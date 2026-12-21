using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace WionAgent.Examples.OrderConnector.Api;

internal static class TaskOrderEndpoints
{
    public static NpgsqlDataSource? Map(WebApplication app)
    {
        var key = Environment.GetEnvironmentVariable("WION_DEMO_TASK_TOKEN");
        if (key is not { Length: >= 24 }) return null;
        var expected = Encoding.UTF8.GetBytes("Bearer " + key);
        var database = Environment.GetEnvironmentVariable("WION_DEMO_TASK_DB") is { Length: > 0 } configured
            ? NpgsqlDataSource.Create(configured) : null;
        app.MapGet("/task/order-reference/{orderId}", (string orderId, HttpRequest request) =>
            !Authorized(request) ? Results.Unauthorized() : orderId switch
            {
                "ORD-TASK-REDIRECT" => Results.Redirect("/task/order-reference/ORD-1001"),
                "ORD-TASK-PLAIN" => Results.Text("synthetic non-JSON response"),
                _ => Results.Ok(new { orderId })
            });
        app.MapGet("/task/orders/{orderId}", (string orderId, HttpRequest request) =>
            Authorized(request) ? Results.Ok(new
            {
                orderId,
                status = orderId == "ORD-1001" ? "delivered" : "pending",
                amount = 2500,
                daysSinceDelivery = 10
            }) : Results.Unauthorized());
        app.MapPost("/task/orders/{orderId}/review", async (string orderId, HttpRequest request) =>
        {
            if (!Authorized(request)) return Results.Unauthorized();
            if (database is null) return Results.StatusCode(503);
            var actionKey = request.Headers["Idempotency-Key"].ToString();
            var parts = actionKey.Split(':');
            if (parts.Length != 5 || parts[0] != "wion" ||
                !Guid.TryParseExact(parts[1], "N", out Guid org) || !Guid.TryParseExact(parts[2], "N", out Guid project) ||
                !Guid.TryParseExact(parts[3], "N", out _) || !Guid.TryParseExact(parts[4], "N", out _) || orderId.Length > 128)
                return Results.BadRequest();

            await using var command = database.CreateCommand("""
                INSERT INTO synthetic_connector.reviews(org,project,action_key,order_id)
                VALUES(@org,@project,@key,@order)
                ON CONFLICT(org,project,action_key) DO UPDATE
                SET receives=synthetic_connector.reviews.receives+1
                WHERE synthetic_connector.reviews.order_id=EXCLUDED.order_id
                RETURNING order_id
                """);
            command.Parameters.AddWithValue("org", org);
            command.Parameters.AddWithValue("project", project);
            command.Parameters.AddWithValue("key", actionKey);
            command.Parameters.AddWithValue("order", orderId);
            if (await command.ExecuteScalarAsync(request.HttpContext.RequestAborted) is not string)
                return Results.Conflict();
            // The insert is committed before simulating delay or response loss.
            if (orderId == "ORD-TASK-UNKNOWN") return Results.StatusCode(503);
            if (orderId == "ORD-TASK-DELAY") await Task.Delay(TimeSpan.FromSeconds(25));
            return Results.Ok(new { orderId, status = "recorded" });
        });
        return database;

        bool Authorized(HttpRequest request) =>
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(request.Headers.Authorization.ToString()), expected);
    }
}
