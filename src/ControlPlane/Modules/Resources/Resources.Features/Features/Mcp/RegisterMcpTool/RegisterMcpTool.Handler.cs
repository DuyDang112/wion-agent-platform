using WionAgent.ControlPlane.Resources.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IRegisterMcpToolHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        RegisterMcpTool request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class RegisterMcpToolHandler(McpToolRegistration resource) : IRegisterMcpToolHandler
{
    public Task<Result<Unit>> HandleAsync(
        RegisterMcpTool request,
        string actor,
        CancellationToken cancellationToken) =>
        resource.RegisterAsync(request, actor, 0, cancellationToken);
}
