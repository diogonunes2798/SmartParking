using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Tariffs;
using Parking.Domain.Tariffs;

namespace Parking.IntegrationTests.Seeder;

/// <summary>
/// Moves the simulated clock ten seconds forward at each tariff written, as a slow machine would,
/// without the test taking that long.
/// </summary>
internal static class SlowTariffWrites
{
    private static readonly TimeSpan PerWrite = TimeSpan.FromSeconds(10);

    public static void Apply(IServiceCollection services)
    {
        var clockDescriptor = services.Last(service => service.ServiceType == typeof(TimeProvider));
        var clock = new SkewedClock((TimeProvider)clockDescriptor.ImplementationInstance!);
        services.Remove(clockDescriptor);
        services.AddSingleton<TimeProvider>(clock);

        var descriptor = services.Last(service => service.ServiceType == typeof(ITariffRepository));
        services.Remove(descriptor);
        services.Add(new ServiceDescriptor(
            typeof(ITariffRepository),
            provider => new SlowRepository(
                (ITariffRepository)(descriptor.ImplementationFactory?.Invoke(provider)
                    ?? ActivatorUtilities.CreateInstance(provider, descriptor.ImplementationType!)),
                clock),
            descriptor.Lifetime));
    }

    private sealed class SkewedClock(TimeProvider inner) : TimeProvider
    {
        private long skewTicks;

        public void Advance(TimeSpan by) => Interlocked.Add(ref skewTicks, by.Ticks);

        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow().AddTicks(Interlocked.Read(ref skewTicks));
    }

    private sealed class SlowRepository(ITariffRepository inner, SkewedClock clock) : ITariffRepository
    {
        public Task<Tariff?> GetAsync(Guid id, CancellationToken cancellationToken) => inner.GetAsync(id, cancellationToken);

        public Task<Tariff?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
            inner.GetForUpdateAsync(id, cancellationToken);

        public Task<Tariff?> FindValidAtAsync(Guid zoneId, DateTimeOffset instant, CancellationToken cancellationToken) =>
            inner.FindValidAtAsync(zoneId, instant, cancellationToken);

        public Task<IReadOnlyList<Tariff>> ListByZoneAsync(Guid zoneId, CancellationToken cancellationToken) =>
            inner.ListByZoneAsync(zoneId, cancellationToken);

        public void Add(Tariff tariff)
        {
            inner.Add(tariff);
            clock.Advance(PerWrite);
        }
    }
}
