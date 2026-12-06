using System.Globalization;
using Parking.Simulator.Generation;

namespace Parking.Seeder;

/// <summary>
/// Invented drivers, from the seed and the driver's number, with no synthetic data library
/// (F5-H, R16). E-mail addresses use the reserved <c>.test</c> domain and tokens are not card data.
/// </summary>
internal static class FictitiousData
{
    private static readonly string[] FirstNames =
        ["Ana", "Bruno", "Carla", "Daniel", "Elsa", "Filipe", "Gabriela", "Hugo", "Ines", "Jorge", "Lara", "Miguel", "Nadia", "Oscar", "Paula", "Rui"];

    private static readonly string[] Surnames =
        ["Almeida", "Barros", "Castro", "Duarte", "Esteves", "Faria", "Gomes", "Henriques", "Lopes", "Matos", "Nogueira", "Pinto", "Ramos", "Soares", "Teixeira", "Vaz"];

    public static (string Name, string Email, string Plate, string Token) Driver(int seed, int number)
    {
        var random = new SplitMix64(unchecked((ulong)(long)seed) ^ (0xD81E_0000_0000_0000UL + (ulong)number));
        var name = $"{FirstNames[random.NextInclusive(FirstNames.Length) - 1]} {Surnames[random.NextInclusive(Surnames.Length) - 1]}";
        var email = string.Create(CultureInfo.InvariantCulture, $"driver{number:D6}@example.test");
        return (name, email, Plate(number), $"tok_test_{random.NextGuidV8():N}");
    }

    /// <summary>Distinct for every number below 45 million, in the form AA-00-AA.</summary>
    private static string Plate(int number)
    {
        var rest = number / 100;
        Span<char> letters = stackalloc char[4];
        for (var i = letters.Length - 1; i >= 0; i--)
        {
            letters[i] = (char)('A' + (rest % 26));
            rest /= 26;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{letters[0]}{letters[1]}-{number % 100:D2}-{letters[2]}{letters[3]}");
    }
}
