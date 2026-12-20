using WionAgent.BuildingBlocks.Domain;
using WionAgent.Business.Sdk;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Business.OrderManagement;

public sealed record OrderLookupInput(string OrderId);
public sealed record OrderLookupOutput(string OrderId, string Status, bool Refundable);

/// <summary>Read-only synthetic business fixture. Future implementations may use scoped order service.</summary>
public sealed class LookupOrderActivity : IBusinessActivity<OrderLookupInput, OrderLookupOutput>
{
    public Task<Result<OrderLookupOutput>> ExecuteAsync(
        BusinessActivityContext context, OrderLookupInput input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // Two fixtures allow deterministic alternate routing in tests.
        var output = input.OrderId switch
        {
            "ORD-1001" => new OrderLookupOutput(input.OrderId, "delivered", true),
            "ORD-1002" => new OrderLookupOutput(input.OrderId, "pending", false),
            _ => null
        };
        return Task.FromResult(output is not null
            ? Result<OrderLookupOutput>.Success(output)
            : RuntimeErrors.Fail<OrderLookupOutput>("order_not_found", ErrorKind.NotFound));
    }
}
