using System.Globalization;
using Parking.Simulator.Generation;

namespace Parking.Seeder;

/// <summary>
/// Fictitious drivers from the seeded generator, with no data library (F5-7A): e-mails in the
/// reserved domain example.invalid and plates unique by position (up to 44 100).
/// </summary>
internal sealed record FictionalDriver(string Name, string Email, string Plate)
{
    private const string Letters = "ABCDEFGHJKLMNPRSTUVXZ";
    private static readonly string[] GivenNames = ["Ana", "Bruno", "Carla", "Duarte", "Eva", "Filipe", "Graça", "Hugo", "Inês", "João"];
    private static readonly string[] Surnames = ["Alves", "Barros", "Costa", "Dias", "Esteves", "Faria", "Gomes", "Henriques", "Lopes", "Matos"];

    public static FictionalDriver Create(SplitMix64 random, int position)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(position, Letters.Length * Letters.Length * 100);

        var name = $"{Pick(random, GivenNames)} {Pick(random, Surnames)}";
        var email = string.Create(CultureInfo.InvariantCulture, $"driver{position}@example.invalid");
        var block = position / 100;
        var plate = string.Create(
            CultureInfo.InvariantCulture,
            $"{Letters[block / Letters.Length]}{Letters[block % Letters.Length]}-{position % 100:00}-ZZ");
        return new FictionalDriver(name, email, plate);
    }

    private static string Pick(SplitMix64 random, string[] values) => values[random.NextInclusive(values.Length) - 1];
}
