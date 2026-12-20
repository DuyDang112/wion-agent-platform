using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.Abstractions;

public enum ModelCallState { Dispatching, UnknownOutcome, Succeeded, Failed }
public sealed record ModelCallReceipt(string Fingerprint, ModelCallState State, ModelResult? Result, Error? Failure);
public sealed record ModelDispatchPermit(ExecutionScope Scope, Guid CallId, Guid Fence, ModelCostQuote Quote);
public abstract record ModelCallAdmission;
public sealed record SendGranted(ModelDispatchPermit Permit) : ModelCallAdmission;
public sealed record ExistingCall(ModelCallReceipt Receipt) : ModelCallAdmission;
