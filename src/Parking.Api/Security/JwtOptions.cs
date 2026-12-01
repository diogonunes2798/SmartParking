namespace Parking.Api.Security;

/// <summary>
/// Settings of the local test token issuer (spec section 8). The signing key comes
/// from the environment or user secrets, never from appsettings.
/// </summary>
internal sealed class JwtOptions
{
    public const string SectionName = "Authentication:Jwt";

    /// <summary>Minimum HMAC-SHA256 key size.</summary>
    public const int MinimumKeyBytes = 32;

    public string Issuer { get; set; } = string.Empty;

    public string Audience { get; set; } = string.Empty;

    public string SigningKey { get; set; } = string.Empty;
}
