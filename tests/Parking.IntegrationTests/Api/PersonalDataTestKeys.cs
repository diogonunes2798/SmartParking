using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting;

namespace Parking.IntegrationTests.Api;

/// <summary>
/// A key ring directory, a self-signed Data Protection certificate and a plate index key for this
/// test run, in a temporary directory. Every API of the run shares them, as the instances of one
/// deployment would.
/// </summary>
internal static class PersonalDataTestKeys
{
    private static readonly Lazy<(string Keys, string Certificate, string Key, string Index)> Material = new(Create);

    public static void Apply(IWebHostBuilder builder)
    {
        var (keys, certificate, key, index) = Material.Value;
        builder.UseSetting("PersonalData:KeyDirectory", keys);
        builder.UseSetting("PersonalData:Certificate", certificate);
        builder.UseSetting("PersonalData:CertificateKey", key);
        builder.UseSetting("PersonalData:PlateIndexKey", index);
    }

    /// <summary>The same settings, for a host that is not an API.</summary>
    public static IReadOnlyDictionary<string, string?> Settings()
    {
        var (keys, certificate, key, index) = Material.Value;
        return new Dictionary<string, string?>
        {
            ["PersonalData:KeyDirectory"] = keys,
            ["PersonalData:Certificate"] = certificate,
            ["PersonalData:CertificateKey"] = key,
            ["PersonalData:PlateIndexKey"] = index,
        };
    }

    private static (string, string, string, string) Create()
    {
        var directory = Directory.CreateTempSubdirectory("parking-personal-data-").FullName;
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Parking Data Protection Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        var certificateFile = Path.Combine(directory, "dp.crt");
        var keyFile = Path.Combine(directory, "dp.key");
        File.WriteAllText(certificateFile, certificate.ExportCertificatePem());
        File.WriteAllText(keyFile, rsa.ExportPkcs8PrivateKeyPem());
        return (Path.Combine(directory, "keys"), certificateFile, keyFile, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    }
}
