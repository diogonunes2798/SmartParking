namespace Parking.Domain.Sensors;

/// <summary>A slot sensor. At most one active sensor per slot (enforced by the database).</summary>
public sealed class Sensor
{
    private Sensor()
    {
    }

    public Guid Id { get; private set; }

    public Guid SlotId { get; private set; }

    public string Model { get; private set; } = string.Empty;

    public string Firmware { get; private set; } = string.Empty;

    public SensorStatus Status { get; private set; }

    public long Version { get; private set; }

    public static Sensor Create(Guid slotId, string model, string firmware)
    {
        var sensor = new Sensor { Id = Guid.CreateVersion7() };
        sensor.Apply(slotId, model, firmware, SensorStatus.Active);
        return sensor;
    }

    public void Update(Guid slotId, string model, string firmware, SensorStatus status) =>
        Apply(slotId, model, firmware, status);

    private void Apply(Guid slotId, string model, string firmware, SensorStatus status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(firmware);

        SlotId = slotId;
        Model = model;
        Firmware = firmware;
        Status = status;
        Version++;
    }
}
