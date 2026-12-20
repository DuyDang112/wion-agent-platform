namespace WionAgent.BuildingBlocks.Domain;

/// <summary>USD amount at eight decimal places; validate nonnegative reservations and signed adjustments separately.</summary>
public sealed record MoneyUsd(decimal Amount);
