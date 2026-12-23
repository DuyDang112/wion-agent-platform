using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IGetViewerAccessHandler : IHandler
{
    Task<Result<ConsoleViewer>> HandleAsync(
        string subject,
        string displayName,
        bool platformAdmin,
        CancellationToken cancellationToken);
}

internal sealed class GetViewerAccessHandler : IGetViewerAccessHandler
{
    public Task<Result<ConsoleViewer>> HandleAsync(
        string subject,
        string displayName,
        bool platformAdmin,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(Result<ConsoleViewer>.Success(new(subject, displayName, platformAdmin)));
    }
}
