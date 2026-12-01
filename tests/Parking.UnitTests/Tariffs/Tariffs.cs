using Parking.Domain.Tariffs;

namespace Parking.UnitTests.Tariffs;

internal static class Tariffs
{
    public static readonly DateTimeOffset ValidFrom = new(2027, 1, 4, 0, 0, 0, TimeSpan.Zero);

    /// <summary>2.00 EUR per hour, minimum 1.00 and maximum 15.00 per started 24 h period.</summary>
    public static Tariff Standard() =>
        Tariff.Create(Guid.CreateVersion7(), ValidFrom, validTo: null, pricePerHour: 2.00m, minimumPerPeriod: 1.00m, maximumPerPeriod: 15.00m);

    public static Tariff WithPrice(decimal pricePerHour) =>
        Tariff.Create(Guid.CreateVersion7(), ValidFrom, validTo: null, pricePerHour, minimumPerPeriod: 0m, maximumPerPeriod: 1000m);
}
