using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Parking.Simulator.Sending;

/// <summary>HS256 tokens of the local test issuer (F1-AUTH). The key is never written anywhere.</summary>
internal sealed class IssuerTokens(string signingKey, TimeProvider clock)
{
    private const string Header = """{"alg":"HS256","typ":"JWT"}""";

    private readonly byte[] key = Encoding.UTF8.GetBytes(signingKey);

    public string Create(string role) => Create(role, Guid.CreateVersion7());

    /// <summary>A token whose subject is the given user, for a request made on that user's behalf.</summary>
    public string Create(string role, Guid subject)
    {
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        var claims = new Dictionary<string, object>
        {
            ["sub"] = subject.ToString(),
            ["role"] = role,
            ["iss"] = "parking-test-issuer",
            ["aud"] = "parking-api",
            ["iat"] = now,
            ["nbf"] = now,
            ["exp"] = now + 3600,
        };
        var content = $"{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(Header))}.{Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(claims))}";
        return $"{content}.{Base64Url.EncodeToString(HMACSHA256.HashData(key, Encoding.ASCII.GetBytes(content)))}";
    }
}
