namespace Parking.Application.Lifecycle;

/// <summary>One run: events set to expire, and whether a file failed verification.</summary>
public sealed record LifecycleResult(long Archived, bool VerificationFailed);
