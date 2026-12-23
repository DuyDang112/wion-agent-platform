using Microsoft.AspNetCore.Http;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

internal static class GovernanceHttp
{
    internal static IResult Map<T>(
        Result<T> result,
        Func<T, IResult>? success = null) => ResultHttp.Map(result, success);

    internal static IResult Ok<T>(T value) => Results.Ok(value);
}
