using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Parking.IntegrationTests.Api;

/// <summary>Mints tokens as the local test issuer would (spec section 8).</summary>
public sealed class TestTokens(string signingKey)
{
    public const string Issuer = "parking-test-issuer";
    public const string Audience = "parking-api";

    private static readonly JsonWebTokenHandler Handler = new();

    public string SigningKey { get; } = signingKey;

    public string Create(
        IEnumerable<string> roles,
        string? key = null,
        string issuer = Issuer,
        string audience = Audience,
        DateTimeOffset? expires = null,
        Guid? subject = null)
    {
        var now = DateTimeOffset.UtcNow;
        var expiry = expires ?? now.AddMinutes(10);
        var claims = new List<Claim> { new("sub", (subject ?? Guid.CreateVersion7()).ToString()) };
        claims.AddRange(roles.Select(role => new Claim("role", role)));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = expiry < now ? expiry.AddMinutes(-10).UtcDateTime : now.UtcDateTime,
            IssuedAt = expiry < now ? expiry.AddMinutes(-10).UtcDateTime : now.UtcDateTime,
            Expires = expiry.UtcDateTime,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key ?? SigningKey)),
                SecurityAlgorithms.HmacSha256),
        };

        return Handler.CreateToken(descriptor);
    }
}
