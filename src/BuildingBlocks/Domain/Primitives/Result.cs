namespace WionAgent.BuildingBlocks.Domain;

/// <summary>Expected outcome; infrastructure exceptions still propagate. A failure never has a value.</summary>
public sealed class Result<T>
{
    private readonly T? _value;
    private Result(T value) { _value = value; IsSuccess = true; }
    private Result(Error error) { Error = error ?? throw new ArgumentNullException(nameof(error)); }
    public bool IsSuccess { get; }
    public Error? Error { get; }
    public T Value => IsSuccess ? _value! : throw new InvalidOperationException("Failure has no value.");
    public static Result<T> Success(T value) => new(value);
    public static Result<T> Failure(Error error) => new(error);
}
