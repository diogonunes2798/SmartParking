namespace Parking.Simulator.Cli;

/// <summary>The simulator's exit codes; scripts branch on these, not on the error text.</summary>
internal static class ExitCodes
{
    public const int Success = 0;

    /// <summary>Also what System.CommandLine returns for parse and option validation errors.</summary>
    public const int Failure = 1;

    /// <summary>The slots file exists but its content is invalid.</summary>
    public const int ValidationFailed = 2;

    public const int Cancelled = 130;
}
