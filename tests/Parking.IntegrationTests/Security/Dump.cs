namespace Parking.IntegrationTests.Security;

/// <summary>Everything stored and logged, as text.</summary>
public sealed record Dump(string Postgres, string Elsewhere)
{
    public string All => Postgres + "\n" + Elsewhere;
}
