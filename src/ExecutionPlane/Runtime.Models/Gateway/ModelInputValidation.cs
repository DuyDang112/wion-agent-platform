using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Models;

internal sealed class ModelInputValidation(
    IRunJsonArtifacts artifacts,
    IAgentContextReader context)
{
    internal async Task<Result<Unit>> ValidateAsync(
        ModelRequest request,
        PinnedAgentExecution pin,
        CancellationToken ct)
    {
        var wire = await artifacts.ReadAsync(request.Scope, request.Input, ct);
        if (!wire.IsSuccess)
        {
            return Result<Unit>.Failure(wire.Error!);
        }

        var decoded = ChatPayloadCodec.Decode(wire.Value);
        if (!decoded.IsSuccess)
        {
            return Result<Unit>.Failure(decoded.Error!);
        }

        var admitted = await artifacts.ReadAsync(request.Scope, pin.Input, ct);
        if (!admitted.IsSuccess)
        {
            return Result<Unit>.Failure(admitted.Error!);
        }

        var snapshot = AgentContextSnapshot.Empty;
        if (pin.Profile is not null)
        {
            var screened = await ReadScreenedContextAsync(request, admitted.Value, ct);
            if (!screened.IsSuccess)
            {
                return Result<Unit>.Failure(screened.Error!);
            }

            snapshot = screened.Value;
        }

        var canonical = ModelPrompt.ForModel(pin, admitted.Value, snapshot, request.Slot);
        return decoded.Value.System == canonical.System && decoded.Value.User == canonical.User
            ? Result<Unit>.Success(default)
            : RuntimeErrors.Fail<Unit>("model_payload_denied", ErrorKind.Forbidden);
    }

    private async Task<Result<AgentContextSnapshot>> ReadScreenedContextAsync(
        ModelRequest request,
        string admitted,
        CancellationToken ct)
    {
        var inputAccess = AgentContentPolicy.Screen(admitted);
        if (!inputAccess.IsSuccess)
        {
            return Result<AgentContextSnapshot>.Failure(inputAccess.Error!);
        }

        var resolved = await context.ReadAsync(request.Scope, request.Slot == 1, ct);
        if (!resolved.IsSuccess)
        {
            return resolved;
        }

        foreach (var item in resolved.Value.Items)
        {
            var screened = AgentContentPolicy.Screen(item.Json);
            if (!screened.IsSuccess)
            {
                return Result<AgentContextSnapshot>.Failure(screened.Error!);
            }
        }

        return resolved;
    }
}
