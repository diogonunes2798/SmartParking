namespace Parking.Api.Features.Tariffs;

/// <summary>Body of PUT /tariffs/{id}: prices are immutable, only the end of validity changes (F2-TAR).</summary>
internal sealed record EndTariffRequest(DateTimeOffset ValidTo);
