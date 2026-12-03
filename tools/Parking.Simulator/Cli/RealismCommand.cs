using System.CommandLine;
using System.Text.Json;
using Parking.Simulator.Realism;

namespace Parking.Simulator.Cli;

/// <summary>
/// <c>realism</c>: checks the generated data against the criteria of decision F5-6 and writes the
/// result to a new file. Exit code 1 when a criterion fails, after the result is written.
/// </summary>
internal static class RealismCommand
{
    private static readonly JsonSerializerOptions ResultJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static Command Create()
    {
        Option<int> seed = new("--seed") { Description = "Generator seed", Required = true };
        Option<FileInfo> output = new("--out") { Description = "Result file; must not exist", Required = true };
        Option<string> commit = new("--commit") { Description = "Commit of the generator", Required = true };
        Option<bool> uncommitted = new("--uncommitted") { Description = "The working tree had changes" };

        Command command = new("realism", "Check the generated data against report section 7.1.3") { seed, output, commit, uncommitted };
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;
            var file = parseResult.GetValue(output)!;
            if (file.Exists)
            {
                await stderr.WriteLineAsync("--out must not exist.");
                return ExitCodes.ValidationFailed;
            }

            var report = RealismCheck.Run(
                parseResult.GetValue(seed), parseResult.GetValue(commit)!, parseResult.GetValue(uncommitted), cancellationToken);
            file.Directory?.Create();
            await using (var stream = new FileStream(file.FullName, FileMode.CreateNew))
            {
                await JsonSerializer.SerializeAsync(stream, report, ResultJson, cancellationToken);
            }

            foreach (var criterion in report.Criteria)
            {
                await stdout.WriteLineAsync($"{criterion.Id} {(criterion.Passed ? "pass" : "FAIL")}: {criterion.Rule} -> {criterion.Measured}");
            }

            return report.Criteria.All(criterion => criterion.Passed) ? ExitCodes.Success : ExitCodes.Failure;
        });
        return command;
    }
}
