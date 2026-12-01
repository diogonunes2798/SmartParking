using Parking.Application.Republishing;

namespace Parking.Application.Messaging;

public sealed record OutboxReconcileResult(int Republished, int Deleted, RepublishStop Stop);
