using System.Net;
using Parking.Simulator.Anomalies;

namespace Parking.LoadTests;

/// <summary>
/// The request of a delivery and the status the API owes it (spec section 7.1 and A4). An event sent twice is owed one 202 and one
/// 200, but not in a fixed order: under load the copy can arrive before the original, so the pair is judged together.
/// </summary>
internal sealed record PlannedDelivery(DeliveryKind Kind, string Body, HttpStatusCode Expected, Guid EventId);
