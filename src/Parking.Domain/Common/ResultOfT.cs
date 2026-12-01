namespace Parking.Domain.Common;

/// <summary>Outcome of a business rule that produces a value when it succeeds.</summary>
public sealed class Result<T>
{
    private readonly T? value;

    private Result(T? value, DomainError? error)
    {
        this.value = value;
        Error = error;
    }

    public DomainError? Error { get; }

    public bool IsSuccess => Error is null;

    public T Value => IsSuccess
        ? value!
        : throw new InvalidOperationException($"The result failed with '{Error!.Code}' and has no value.");

    internal static Result<T> FromValue(T value) => new(value, null);

    internal static Result<T> FromError(DomainError error) =>
        new(default, error ?? throw new ArgumentNullException(nameof(error)));
}
