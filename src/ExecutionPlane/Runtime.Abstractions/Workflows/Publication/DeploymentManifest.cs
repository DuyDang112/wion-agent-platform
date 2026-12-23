using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Pinned manifest. Resolve all refs before publication; secrets aliases only.</summary>
public sealed record DeploymentManifest(ProjectScope Scope, Guid DeploymentId, Guid EnvironmentId, Guid WorkflowVersionId, Guid? ApplicationReleaseId, string Sha256, string InterpreterVersion, IReadOnlyList<VersionReference> Dependencies, ExecutionLimits Limits, string CanonicalJson, bool SideEffectsDisabled);
