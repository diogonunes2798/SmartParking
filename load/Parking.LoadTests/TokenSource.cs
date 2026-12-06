using Parking.Simulator.Sending;

namespace Parking.LoadTests;

/// <summary>
/// A bearer token of one role, issued again before it expires: the test issuer's tokens last an hour,
/// and E2 runs for an hour after its warm-up. Tokens use the real clock, which the API's token
/// validation also uses.
/// </summary>
internal sealed class TokenSource(IssuerTokens issuer, string role, TimeProvider real)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    private readonly Lock gate = new();
    private string? token;
    private DateTimeOffset issuedAt;

    public string Current
    {
        get
        {
            lock (gate)
            {
                if (token is null || real.GetUtcNow() - issuedAt >= Lifetime)
                {
                    token = issuer.Create(role);
                    issuedAt = real.GetUtcNow();
                }

                return token;
            }
        }
    }
}
