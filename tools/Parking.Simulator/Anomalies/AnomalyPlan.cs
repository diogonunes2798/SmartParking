namespace Parking.Simulator.Anomalies;

/// <summary>The deliveries of a run, in send order.</summary>
internal sealed record AnomalyPlan(IReadOnlyList<Delivery> Deliveries)
{
    public int Count(DeliveryKind kind) => Deliveries.Count(delivery => delivery.Kind == kind);
}
