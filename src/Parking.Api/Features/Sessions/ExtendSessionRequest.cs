namespace Parking.Api.Features.Sessions;

internal sealed record ExtendSessionRequest(DateTimeOffset PlannedEndAt);
