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
    private static readonly Lazy<Dictionary<string, string?>> Material = new(Create);

    /// <summary>The <c>PersonalData</c> configuration of the run.</summary>
    public static IReadOnlyDictionary<string, string?> Settings => Material.Value;

    public static void Apply(IWebHostBuilder builder)
    {
        foreach (var (name, value) in Settings)
        {
            builder.UseSetting(name, value);
        }
    }

    private static Dictionary<string, string?> Create()
    {
        var directory = Directory.CreateTempSubdirectory("parking-personal-data-").FullName;
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Parking Data Protection Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        var certificateFile = Path.Combine(directory, "dp.crt");
        var keyFile = Path.Combine(directory, "dp.key");
        File.WriteAllText(certificateFile, certificate.ExportCertificatePem());
        File.WriteAllText(keyFile, rsa.ExportPkcs8PrivateKeyPem());
        return new Dictionary<string, string?>
        {
            ["PersonalData:KeyDirectory"] = Path.Combine(directory, "keys"),
            ["PersonalData:Certificate"] = certificateFile,
            ["PersonalData:CertificateKey"] = keyFile,
            ["PersonalData:PlateIndexKey"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
        };
    }
}
