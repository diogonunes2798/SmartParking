using Parking.Domain.Common;

namespace Parking.Domain.Tariffs;

public static class TariffErrors
{
    public const string InvalidValidityCode = "tariffs.invalid-validity";

    public static DomainError InvalidValidity(string detail) => new(InvalidValidityCode, detail);
}
