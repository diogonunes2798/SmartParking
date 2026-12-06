using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Parking.Domain.Common;

namespace Parking.Seeder;

/// <summary>
/// <c>catalogue</c> and <c>history</c>, configured by environment variables like the hosts. Each
/// prints a JSON summary of counts (and, for the history, a hash), never the data. Exit code 1 when
/// the tool refuses to write.
/// </summary>
internal static class SeederCommand
{
    public static RootCommand Create()
    {
        var seed = Number("--seed", "Generator seed (record it with the copy)", 20261203);
        var zones = Number("--zones", "Zones", 10);
        var parks = Number("--parks-per-zone", "Parks in each zone", 5);
        var slots = Number("--slots-per-park", "Slots in each park", 100);

        var drivers = Number("--drivers", "Drivers, each with a vehicle and a payment method", 5000);
        var sessions = Number("--open-sessions", "Sessions left open", 2000);
        Command catalogue = new("catalogue", "Create the reference catalogue in an empty database") { seed, zones, parks, slots, drivers, sessions };
        catalogue.SetAction((parseResult, cancellationToken) => RunAsync(
            parseResult,
            services => services.GetRequiredService<CatalogueSeeder>().RunAsync(
                new CatalogueOptions(
                    parseResult.GetValue(seed), parseResult.GetValue(zones), parseResult.GetValue(parks),
                    parseResult.GetValue(slots), parseResult.GetValue(drivers), parseResult.GetValue(sessions)),
                cancellationToken),
            cancellationToken));

        Option<string> windowEnd = new("--window-end") { Description = "The UTC day the history ends at, yyyy-MM-dd", Required = true };
        var days = Number("--days", "Length of the history in days", 120);
        var reportMs = Number("--report-ms", "Milliseconds between a sensor's reports (3000000: the 10 % history)", 3_000_000);
        Command history = new("history", "Load a history on the catalogue") { seed, zones, parks, slots, windowEnd, days, reportMs };
        history.SetAction((parseResult, cancellationToken) =>
        {
            var end = DateTimeOffset.ParseExact(
                parseResult.GetValue(windowEnd)!, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            var options = new HistoryLoadOptions(
                new CatalogueOptions(
                    parseResult.GetValue(seed), parseResult.GetValue(zones), parseResult.GetValue(parks),
                    parseResult.GetValue(slots), Drivers: 0, OpenSessions: 0),
                end,
                parseResult.GetValue(days),
                TimeSpan.FromMilliseconds(parseResult.GetValue(reportMs)));
            return RunAsync(
                parseResult, services => services.GetRequiredService<HistoryLoader>().RunAsync(options, cancellationToken), cancellationToken);
        });

        return new RootCommand("Seeds the catalogue and the history of the evaluation datasets") { catalogue, history };
    }

    private static async Task<int> RunAsync<T>(
        ParseResult parseResult, Func<IServiceProvider, Task<Result<T>>> run, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        await using var services = new ServiceCollection().AddSeeder(configuration).BuildServiceProvider();

        var result = await run(services);
        if (!result.IsSuccess)
        {
            await parseResult.InvocationConfiguration.Error.WriteLineAsync($"{result.Error!.Code}: {result.Error.Detail}");
            return 1;
        }

        await parseResult.InvocationConfiguration.Output.WriteLineAsync(JsonSerializer.Serialize(result.Value, JsonSerializerOptions.Web));
        return 0;
    }

    private static Option<int> Number(string name, string description, int fallback) =>
        new(name) { Description = description, DefaultValueFactory = _ => fallback };
}
