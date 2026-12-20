using System.Security.Cryptography;
using System.Text;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Versioned, pure stable IDs. Do not change the derivation for in-flight workflows.</summary>
public static class ExecutionIdentity
{
    public static Guid Derive(Guid parent, string purpose) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"wionagent/minimal/v1/{parent:N}/{purpose}")).AsSpan(0, 16));
    public static Guid ForStep(Guid runId, string step) => Derive(runId, $"invoke:{step}");
    public static Guid Call(ExecutionScope scope, int slot = 0) => Derive(scope.InvocationId, $"model:{slot}");
    public static Guid ModelInput(ExecutionScope scope, int slot = 0) => Derive(scope.InvocationId, $"model-input:{slot}");
    public static Guid ModelOutput(ExecutionScope scope, int slot = 0) => Derive(Call(scope, slot), "candidate:0");
    public static Guid Evidence(ExecutionScope scope, Guid version) => Derive(scope.InvocationId, $"evidence:{version:N}");
    public static Guid StepOutput(ExecutionScope scope) => Derive(scope.InvocationId, "output:0");
    public static Guid RunInput(Guid runId) => Derive(runId, "input:0");
}
