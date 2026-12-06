using Microsoft.AspNetCore.DataProtection;
using Parking.Application.Users;

namespace Parking.Infrastructure.PersonalData;

/// <summary>Personal data encrypted with the Data Protection API under one purpose (Q7, F4-SEC).</summary>
internal sealed class DataProtectionPersonalData(IDataProtectionProvider provider) : IPersonalDataProtector
{
    private readonly IDataProtector protector = provider.CreateProtector("parking.personal-data.v1");

    public string Protect(string value) => protector.Protect(value);

    public string Unprotect(string protectedValue) => protector.Unprotect(protectedValue);
}
