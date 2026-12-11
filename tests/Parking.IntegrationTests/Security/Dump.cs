namespace Parking.IntegrationTests.Security;

/// <summary>Everything stored and logged, as text.</summary>
public sealed record Dump(string Primary, string Elsewhere)
{
    public string All => Primary + "\n" + Elsewhere;
}
