namespace WionAgent.Runtime.Abstractions;

/// <summary>Bounded queue health snapshot; unavailable fields are null.</summary>
public sealed record WorkerPoolHealth(string Queue, int? Pollers, long? Backlog, TimeSpan? OldestAge, DateTimeOffset AsOf);
