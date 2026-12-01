namespace Parking.Domain.Common;

/// <summary>Outcome of a business rule that can fail without an exception.</summary>
public sealed class Result
{
    private Result(DomainError? error) => Error = error;

    public DomainError? Error { get; }

    public bool IsSuccess => Error is null;

    private static readonly Result SuccessResult = new(null);

    public static Result Success() => SuccessResult;

    public static Result Failure(DomainError error) => new(error ?? throw new ArgumentNullException(nameof(error)));

    public static Result<T> Success<T>(T value) => Result<T>.FromValue(value);

    public static Result<T> Failure<T>(DomainError error) => Result<T>.FromError(error);
}
