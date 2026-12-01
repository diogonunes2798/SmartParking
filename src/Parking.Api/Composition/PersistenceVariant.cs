namespace Parking.Api.Composition;

/// <summary>The persistence variant under comparison (spec section 10).</summary>
internal enum PersistenceVariant
{
    /// <summary>Hybrid: PostgreSQL, MongoDB and Redis.</summary>
    H,

    /// <summary>PostgreSQL only.</summary>
    VPG,

    /// <summary>MongoDB only.</summary>
    VMG,
}
