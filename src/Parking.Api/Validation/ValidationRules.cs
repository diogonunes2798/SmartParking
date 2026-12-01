using FluentValidation;

namespace Parking.Api.Validation;

internal static class ValidationRules
{
    /// <summary>Instants are UTC (CLAUDE.md, Tempo): the offset must be zero.</summary>
    public static IRuleBuilderOptions<T, DateTimeOffset> MustBeUtc<T>(this IRuleBuilder<T, DateTimeOffset> rule) =>
        rule.Must(instant => instant.Offset == TimeSpan.Zero).WithMessage("'{PropertyName}' must be in UTC (offset Z).");
}
