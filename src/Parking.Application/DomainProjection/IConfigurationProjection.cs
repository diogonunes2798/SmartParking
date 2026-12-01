namespace Parking.Application.DomainProjection;

/// <summary>Applies park and slot changes to the availability state (Q14); idempotent, version-checked.</summary>
public interface IConfigurationProjection
{
    Task<ConfigurationOutcome> ApplyAsync(DomainStreamMessage message, CancellationToken cancellationToken);
}
