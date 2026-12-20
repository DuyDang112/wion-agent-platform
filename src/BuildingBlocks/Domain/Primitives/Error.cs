namespace WionAgent.BuildingBlocks.Domain;

/// <summary>Sanitized stable domain error; never include raw provider responses or secrets.</summary>
public sealed record Error(string Code, string Message, ErrorKind Kind);
