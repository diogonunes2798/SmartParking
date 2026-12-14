using FluentValidation;

namespace Parking.Api.Validation;

internal static class ValidationRules
{
    /// <summary>
    /// PostgreSQL text cannot hold the NUL character, which MongoDB accepts: refused at the edge, so the
    /// variants answer alike.
    /// </summary>
    public static IRuleBuilderOptions<T, TProperty> WithoutNul<T, TProperty>(this IRuleBuilder<T, TProperty> rule)
        where TProperty : class? =>
        rule.Must(value => value is not string text || !text.Contains('\0', StringComparison.Ordinal))
            .WithMessage("'{PropertyName}' must not contain the NUL character.");

    /// <summary>Instants are UTC (CLAUDE.md, Tempo): the offset must be zero.</summary>
    /// <summary>
    /// A required instant must be present: a missing JSON property binds to DateTimeOffset's default
    /// (0001-01-01, which would otherwise pass the UTC rule).
    /// </summary>
    public static IRuleBuilderOptions<T, DateTimeOffset> IsSet<T>(this IRuleBuilder<T, DateTimeOffset> rule) =>
        rule.NotEqual(default(DateTimeOffset)).WithMessage("'{PropertyName}' is required.");

    public static IRuleBuilderOptions<T, DateTimeOffset> MustBeUtc<T>(this IRuleBuilder<T, DateTimeOffset> rule) =>
        rule.Must(instant => instant.Offset == TimeSpan.Zero).WithMessage("'{PropertyName}' must be in UTC (offset Z).");
}
