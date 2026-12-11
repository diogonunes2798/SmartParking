using System.Net;
using System.Security.Cryptography;
using System.Text;
using Parking.Simulator.Anomalies;
using Parking.Simulator.Generation;
using Parking.Simulator.Profiles;

namespace Parking.LoadTests;

/// <summary>
/// The deliveries of a run, in send order, with their bodies built. The events start at
/// <paramref name="Start"/> on the simulated clock and are spaced as the run sends them, so each
/// carries the time the API's clock has when it arrives. The plan depends on the seed, the start and
/// the catalogue only; its sha256 identifies it.
/// </summary>
internal sealed record RunPlan(DateTimeOffset Start, IReadOnlyList<PlannedDelivery> Deliveries, string Sha256)
{
    /// <summary>More than the run needs, so a late tick does not find the plan empty.</summary>
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(1);

    public static RunPlan Build(
        int seed, IReadOnlyList<LoadSlot> slots, decimal eventsPerSecond, TimeSpan runLength, DateTimeOffset start,
        int latePerMille = LoadArguments.DefaultLatePerMille)
    {
        ArgumentOutOfRangeException.ThrowIfZero(slots.Count);
        var midnight = new DateTimeOffset(start.UtcDateTime.Date, TimeSpan.Zero);
        var untilEnd = start - midnight + runLength + Margin;
        var zones = slots.Max(slot => slot.Zone) + 1;

        // The profile begins at midnight: its events before the start are drawn and dropped, never kept.
        var profile = DemandProfiles.Generate(new ProfileOptions(seed, midnight, (int)Math.Ceiling(untilEnd.TotalDays), zones));
        var reports = ReportOptions.ForRate(seed, slots.Count, eventsPerSecond) with { Duration = untilEnd };
        var profiled = slots.Select(slot => new ProfiledSlot(new SimulatedSlot(slot.SlotId, slot.SensorId), slot.Zone)).ToList();
        IReadOnlyList<SimulatedEvent> events = [.. ProfiledHistory.Events(profile, profiled, reports).Where(e => e.OccurredAt >= start)];

        var plan = AnomalyPlanner.Plan(events, new AnomalyOptions(seed, LatePerMille: latePerMille));
        var deliveries = plan.Deliveries
            .Select(delivery => new PlannedDelivery(delivery.Kind, DeliveryBody.Write(delivery, TimeSpan.Zero), Expected(delivery.Kind), delivery.Event.EventId))
            .ToList();

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var delivery in deliveries)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(delivery.Kind + "|" + delivery.Body + "\n"));
        }

        return new RunPlan(start, deliveries, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }

    /// <summary>The events that are sent twice: their two answers are judged together.</summary>
    public IReadOnlySet<Guid> DuplicatedIds => field ??= Deliveries.Where(delivery => delivery.Kind == DeliveryKind.Duplicate).Select(delivery => delivery.EventId).ToHashSet();

    public int Count(DeliveryKind kind) => Deliveries.Count(delivery => delivery.Kind == kind);

    /// <summary>
    /// What is sent for each event the API accepts: the duplicates and the invalid messages go on top of the target rate (F5-RATE),
    /// so each event is also sent at the time it carries.
    /// </summary>
    public double DeliveriesPerEvent => (double)Deliveries.Count / (Count(DeliveryKind.Valid) + Count(DeliveryKind.Late));

    private static HttpStatusCode Expected(DeliveryKind kind) => kind switch
    {
        DeliveryKind.Valid or DeliveryKind.Late => HttpStatusCode.Accepted,
        DeliveryKind.Duplicate => HttpStatusCode.OK,
        _ => HttpStatusCode.BadRequest,
    };
}
