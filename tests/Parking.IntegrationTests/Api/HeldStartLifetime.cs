using Microsoft.Extensions.Hosting;

namespace Parking.IntegrationTests.Api;

/// <summary>Holds the application's start until <see cref="Release"/> is called; the start waits here before anything else.</summary>
internal sealed class HeldStartLifetime : IHostLifetime
{
    private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Release() => released.TrySetResult();

    public Task WaitForStartAsync(CancellationToken cancellationToken) => released.Task.WaitAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
