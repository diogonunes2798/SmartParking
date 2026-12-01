using Parking.Application.Ingestion;

namespace Parking.Api.Ingestion;

/// <summary>
/// Reloads the enrichment map at startup and every <see cref="IngestionSettings.TopologyRefreshInterval"/>
/// (Q11, F3-D3, decision 7a). A failed reload keeps the previous map; requests still look up
/// missing slots one by one.
/// </summary>
internal sealed partial class TopologyRefreshWorker(
    IngestionTopology topology,
    IngestionSettings settings,
    TimeProvider clock,
    ILogger<TopologyRefreshWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(settings.TopologyRefreshInterval, clock);
        do
        {
            try
            {
                await topology.RefreshAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Outermost boundary of the loop (error-handling.md): e.g. PostgreSQL unreachable.
                LogRefreshFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Enrichment map reload failed; keeping the previous map")]
    private static partial void LogRefreshFailed(ILogger logger, Exception exception);
}
