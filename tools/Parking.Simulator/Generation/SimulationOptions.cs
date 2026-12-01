namespace Parking.Simulator.Generation;

/// <summary>
/// Generation parameters. Each slot gets <paramref name="EventsPerSlot"/> events, spaced by a
/// uniform whole-millisecond dwell in [1 ms, 2 x <paramref name="MeanDwell"/>]. The rates perturb
/// delivery, not the events: <paramref name="ReorderRate"/> delays an event by up to
/// <paramref name="ReorderWindow"/> (A3), <paramref name="DuplicateRate"/> delivers it again later
/// (A2, G3) and <paramref name="RepeatRate"/> repeats the previous state (the Lua repeated-state case).
/// </summary>
internal sealed record SimulationOptions(
    int Seed,
    DateTimeOffset Start,
    int EventsPerSlot,
    TimeSpan MeanDwell,
    double DuplicateRate,
    double ReorderRate,
    TimeSpan ReorderWindow,
    double RepeatRate,
    string SensorType = "magnetic-v1");
