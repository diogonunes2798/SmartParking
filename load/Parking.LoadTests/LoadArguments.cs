using System.Globalization;

namespace Parking.LoadTests;

/// <summary>Reads <c>--name value</c> pairs. A flag is <c>--uncommitted</c>. Nothing is guessed: an unknown name is an error.</summary>
internal static class LoadArguments
{
    private static readonly string[] Names =
    [
        "scenario", "base-url", "ca", "clock-offset", "seed", "commit", "out", "start", "duration-seconds", "warm-up-seconds", "late-per-mille", "pool", "rate", "kind",
    ];

    /// <summary>The share of events sent out of order, per thousand (spec section 8): 0.5 %.</summary>
    public const int DefaultLatePerMille = 5;

    /// <summary>
    /// The seed of the datasets' history (F5-H-SEED). The ids of the events follow the seed and the slot's position, so a load
    /// with this seed would repeat the history's ids: every event would be a duplicate (200), not accepted (202).
    /// </summary>
    public const int DatasetSeed = 20261203;

    public static bool TryParse(IReadOnlyList<string> args, out LoadOptions? options, out string error)
    {
        options = null;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var uncommitted = false;
        for (var i = 0; i < args.Count; i++)
        {
            var name = args[i].StartsWith("--", StringComparison.Ordinal) ? args[i][2..] : null;
            if (name == "uncommitted")
            {
                uncommitted = true;
            }
            else if (name is null || !Names.Contains(name) || i + 1 >= args.Count || values.ContainsKey(name))
            {
                error = $"Unexpected or repeated argument '{args[i]}'.";
                return false;
            }
            else
            {
                values[name] = args[++i];
            }
        }

        foreach (var required in new[] { "scenario", "base-url", "clock-offset", "seed", "commit", "out" })
        {
            if (!values.ContainsKey(required))
            {
                error = $"--{required} is required.";
                return false;
            }
        }

        var culture = CultureInfo.InvariantCulture;
        if (!Uri.TryCreate(values["base-url"], UriKind.Absolute, out var baseUrl)
            || !TimeSpan.TryParseExact(values["clock-offset"], "c", culture, out var offset)
            || !int.TryParse(values["seed"], NumberStyles.Integer, culture, out var seed))
        {
            error = "--base-url must be absolute, --clock-offset like -11:24:29 and --seed an integer.";
            return false;
        }

        if (seed == DatasetSeed)
        {
            error = $"--seed {DatasetSeed} is the seed of the datasets' history: the events would repeat its ids and all be duplicates.";
            return false;
        }
        var output = new FileInfo(values["out"]);
        if (output.Exists)
        {
            error = "--out must not exist.";
            return false;
        }

        DateTimeOffset? start = null;
        if (values.TryGetValue("start", out var text))
        {
            if (!DateTimeOffset.TryParse(text, culture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            {
                error = "--start must be an ISO 8601 instant.";
                return false;
            }

            start = parsed;
        }

        if (!TrySeconds(values, "duration-seconds", out var duration) || !TrySeconds(values, "warm-up-seconds", out var warmUp))
        {
            error = "--duration-seconds and --warm-up-seconds must be positive integers.";
            return false;
        }

        var late = DefaultLatePerMille;
        if (values.TryGetValue("late-per-mille", out var lateText)
            && (!int.TryParse(lateText, NumberStyles.Integer, culture, out late) || late is < 0 or > 1000))
        {
            error = "--late-per-mille must be between 0 and 1000.";
            return false;
        }

        decimal? rate = null;
        if (values.TryGetValue("rate", out var rateText)
            && decimal.TryParse(rateText, NumberStyles.AllowDecimalPoint, culture, out var perSecond) && perSecond > 0)
        {
            rate = perSecond;
        }

        // A ramp step needs its rate; the other scenarios have the specification's, which the command line does not change.
        var ramp = values["scenario"] == ScenarioDefinition.RampId;
        if (ramp ? rate is null : values.ContainsKey("rate"))
        {
            error = $"--rate, a positive number of events per second, is required by {ScenarioDefinition.RampId} and refused by the others.";
            return false;
        }

        var kind = values.GetValueOrDefault("kind", "formative");
        if (kind is not ("formative" or "summative"))
        {
            error = "--kind must be formative or summative.";
            return false;
        }

        options = new LoadOptions(
            values["scenario"], baseUrl, values.TryGetValue("ca", out var ca) ? new FileInfo(ca) : null,
            offset, seed, values["commit"], uncommitted, output, start, duration, warmUp, late,
            values.TryGetValue("pool", out var pool) ? new FileInfo(pool) : null, rate, kind);
        error = string.Empty;
        return true;
    }

    private static bool TrySeconds(Dictionary<string, string> values, string name, out TimeSpan? seconds)
    {
        seconds = null;
        if (!values.TryGetValue(name, out var text))
        {
            return true;
        }

        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count <= 0)
        {
            return false;
        }

        seconds = TimeSpan.FromSeconds(count);
        return true;
    }
}
