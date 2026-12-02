using System.Text.Json;

namespace Parking.Api.Features.Occupancy;

/// <summary>
/// What <c>metadata</c> may hold (F4-META): any object whose content every variant can keep exactly
/// as sent. A name starting with <c>$</c> is read by MongoDB's JSON as a type marker, a repeated or
/// NUL name has no faithful document, and a number outside 64-bit integers or finite doubles would
/// fail or change.
/// </summary>
internal static class MetadataRules
{
    public static bool IsStorable(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => HasStorableProperties(element),
        JsonValueKind.Array => element.EnumerateArray().All(IsStorable),
        JsonValueKind.Number => IsStorableNumber(element),
        _ => true,
    };

    private static bool HasStorableProperties(JsonElement element)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        return element.EnumerateObject().All(property =>
            !property.Name.StartsWith('$')
            && !property.Name.Contains('\0', StringComparison.Ordinal)
            && names.Add(property.Name)
            && IsStorable(property.Value));
    }

    private static bool IsStorableNumber(JsonElement number) =>
        number.GetRawText().AsSpan().ContainsAny('.', 'e', 'E')
            ? number.TryGetDouble(out var real) && double.IsFinite(real)
            : number.TryGetInt64(out _);
}
