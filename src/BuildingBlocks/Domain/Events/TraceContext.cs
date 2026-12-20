namespace WionAgent.BuildingBlocks.Domain;

/// <summary>W3C context only; do not propagate credentials or user-supplied baggage.</summary>
public sealed record TraceContext(string? TraceParent, string? TraceState);
