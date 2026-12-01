using Parking.Domain.Common;

namespace Parking.Application.Common;

/// <summary>General codes of spec section 8 that use cases return.</summary>
public static class ApplicationErrors
{
    public const string NotFoundCode = "not-found";
    public const string StaleVersionCode = "stale-version";

    public static DomainError NotFound(string entity, Guid id) => new(NotFoundCode, $"{entity} {id} was not found.");

    public static DomainError StaleVersion() =>
        new(StaleVersionCode, "The resource was changed by another request; read it again and retry.");
}
