using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Users;

namespace Parking.Infrastructure.PersonalData;

public static class PersonalDataComposition
{
    private const int MinimumKeyBytes = 32;

    /// <summary>
    /// Configuration section <c>PersonalData</c> (F4-D9, F4-SEC), the same in every variant. The key
    /// ring is persisted in <c>KeyDirectory</c> and encrypted with the certificate
    /// (<c>Certificate</c> and <c>CertificateKey</c>, PEM files). The application name is fixed: the
    /// default depends on the content root, and another instance could not decrypt. The host does
    /// not start without a usable certificate and a plate index key of at least 32 bytes.
    /// </summary>
    public static IServiceCollection AddPersonalDataProtection(this IServiceCollection services, IConfiguration configuration)
    {
        var directory = Required(configuration, "KeyDirectory");
        var certificate = X509Certificate2.CreateFromPemFile(Required(configuration, "Certificate"), Required(configuration, "CertificateKey"));
        var indexKey = Encoding.UTF8.GetBytes(Required(configuration, "PlateIndexKey"));
        if (indexKey.Length < MinimumKeyBytes)
        {
            throw new InvalidOperationException($"PersonalData:PlateIndexKey must have at least {MinimumKeyBytes} bytes.");
        }

        services.AddDataProtection()
            .SetApplicationName("parking")
            .PersistKeysToFileSystem(new DirectoryInfo(directory))
            .ProtectKeysWithCertificate(certificate)
            .UnprotectKeysWithAnyCertificate(certificate);
        services.AddSingleton<IPersonalDataProtector, DataProtectionPersonalData>();
        services.AddSingleton<IPlateIndex>(new HmacPlateIndex(indexKey));
        return services;
    }

    private static string Required(IConfiguration configuration, string name)
    {
        var value = configuration[$"PersonalData:{name}"];
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"PersonalData:{name} is required.")
            : value;
    }
}
