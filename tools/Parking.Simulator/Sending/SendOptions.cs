namespace Parking.Simulator.Sending;

/// <summary>
/// One run of <c>send</c> (F4-I1): events at a fixed rate on <see cref="OldSlots"/> magnetic-v1
/// sensors and, after <see cref="ChangeAfter"/>, <see cref="NewSensors"/> multi-v2 sensors on new
/// slots registered through the API, with a probe every <see cref="ProbeInterval"/>.
/// </summary>
internal sealed record SendOptions(
    double EventsPerSecond,
    TimeSpan Duration,
    TimeSpan ChangeAfter,
    int OldSlots,
    int NewSensors,
    TimeSpan ProbeInterval,
    TimeSpan Timeout);
