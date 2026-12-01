namespace Parking.Api.Features.Tariffs;

/// <summary>Query of GET /tariffs. The zone is required.</summary>
internal sealed record ListTariffsQuery(Guid? ZoneId);
