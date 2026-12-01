namespace Parking.Domain.Common;

/// <summary>A broken business rule, with the stable code clients switch on (spec section 8).</summary>
public sealed record DomainError(string Code, string Detail);
