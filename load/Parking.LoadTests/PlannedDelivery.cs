using System.Net;
using Parking.Simulator.Anomalies;

namespace Parking.LoadTests;

/// <summary>The request of a delivery and the status the API owes it (spec section 7.1 and A4).</summary>
internal sealed record PlannedDelivery(DeliveryKind Kind, string Body, HttpStatusCode Expected);
