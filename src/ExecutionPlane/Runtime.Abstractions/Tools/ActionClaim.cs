using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Only new, durably claimed action can invoke; an existing pending claim must reconcile.</summary>
public sealed record ActionClaim(ActionReceipt Receipt, bool MayInvoke);
