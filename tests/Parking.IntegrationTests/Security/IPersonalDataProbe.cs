namespace Parking.IntegrationTests.Security;

/// <summary>What scenario L2 reads from the primary store of the variant.</summary>
public interface IPersonalDataProbe
{
    /// <summary>The vehicles of the user that still carry a plate or its index.</summary>
    Task<long> PlatesOfAsync(Guid userId);

    Task<(string? Name, string? Email)> UserRowAsync(Guid id);

    Task<(string? Plate, string? Index)> VehicleRowAsync(Guid id);

    /// <summary>"type:consumers" of each message about a user or a vehicle.</summary>
    Task<IReadOnlyList<string>> UserMessageReceiptsAsync();

    /// <summary>Sessions and payments, which erasing keeps.</summary>
    Task<string> FinancialRecordsAsync();

    /// <summary>Everything the store holds, as text.</summary>
    Task<string> DumpAsync();
}
