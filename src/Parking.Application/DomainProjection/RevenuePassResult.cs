using Parking.Application.Projection;

namespace Parking.Application.DomainProjection;

/// <summary>A revenue pass and the payment messages whose payload could not be read.</summary>
public sealed record RevenuePassResult(ProjectionResult Pass, IReadOnlyList<Guid> UnreadablePayments);
