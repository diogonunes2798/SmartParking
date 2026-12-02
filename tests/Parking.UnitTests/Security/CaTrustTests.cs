using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Parking.Application.Security;

namespace Parking.UnitTests.Security;

/// <summary>
/// The server certificate validation of the application's own CA (RNF-06, F3 step 12d). The MongoDB
/// C# driver silently drops <c>tlsCAFile</c> from the connection string, and StackExchange.Redis
/// has no CA file option, so both validate through this one callback. Each case is a real TLS
/// handshake against a local server: the right CA connects, a wrong CA is refused, a right CA with a
/// wrong host name is refused, and an unreadable CA file stops the host at startup.
/// </summary>
[Trait("Scenario", "L2")]
public sealed class CaTrustTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("parking-ca-");

    [Fact]
    public async Task Handshake_ServerSignedByTheCa_Succeeds()
    {
        using var ca = NewCa("Parking Test CA");
        using var server = NewServerCertificate(ca, "redis-primary");
        var trust = CaTrust.FromFile(WriteCa(ca));

        var result = await HandshakeAsync(server, "redis-primary", trust);

        Assert.Null(result);
    }

    [Fact]
    public async Task Handshake_ServerSignedByAnotherCa_IsRefused()
    {
        using var ca = NewCa("Parking Test CA");
        using var other = NewCa("Some Other CA");
        using var server = NewServerCertificate(other, "redis-primary");
        var trust = CaTrust.FromFile(WriteCa(ca));

        var result = await HandshakeAsync(server, "redis-primary", trust);

        Assert.IsType<AuthenticationException>(result);
    }

    [Fact]
    public async Task Handshake_RightCaButWrongHostName_IsRefused()
    {
        using var ca = NewCa("Parking Test CA");
        using var server = NewServerCertificate(ca, "redis-primary");
        var trust = CaTrust.FromFile(WriteCa(ca));

        var result = await HandshakeAsync(server, "redis-replica", trust);

        Assert.IsType<AuthenticationException>(result);
    }

    [Fact]
    public void FromFile_MissingFile_ThrowsAtStartup()
    {
        var missing = Path.Combine(directory.FullName, "missing.crt");

        Assert.Throws<FileNotFoundException>(() => CaTrust.FromFile(missing));
    }

    [Fact]
    public void FromFile_NotACertificate_ThrowsAtStartup()
    {
        var path = Path.Combine(directory.FullName, "garbage.crt");
        File.WriteAllText(path, "not a certificate");

        Assert.ThrowsAny<CryptographicException>(() => CaTrust.FromFile(path));
    }

    public void Dispose() => directory.Delete(recursive: true);

    /// <summary>A TLS handshake with the client validating through the trust; null when it succeeds.</summary>
    private static async Task<Exception?> HandshakeAsync(X509Certificate2 serverCertificate, string targetHost, CaTrust trust)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serverTask = Task.Run(async () =>
        {
            using var accepted = await listener.AcceptTcpClientAsync();
            await using var tls = new SslStream(accepted.GetStream());
            try
            {
                await tls.AuthenticateAsServerAsync(serverCertificate);
                await tls.ReadExactlyAsync(new byte[1]);
            }
            catch (Exception exception) when (exception is AuthenticationException or IOException)
            {
                // The client refused the certificate: the server sees the connection drop.
            }
        });

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        await using var stream = new SslStream(client.GetStream(), false, trust.Validate);
        Exception? failure = null;
        try
        {
            await stream.AuthenticateAsClientAsync(targetHost);
        }
        catch (Exception exception) when (exception is AuthenticationException or IOException)
        {
            failure = exception is AuthenticationException ? exception : new AuthenticationException(exception.Message, exception);
        }

        client.Close();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(10));
        return failure;
    }

    private string WriteCa(X509Certificate2 ca)
    {
        var path = Path.Combine(directory.FullName, $"{Guid.NewGuid():N}.crt");
        File.WriteAllText(path, ca.ExportCertificatePem());
        return path;
    }

    private static X509Certificate2 NewCa(string name)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
    }

    private static X509Certificate2 NewServerCertificate(X509Certificate2 ca, string host)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={host}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(host);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using var issued = request.Create(ca, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(12), RandomNumberGenerator.GetBytes(16));
        return X509CertificateLoader.LoadPkcs12(issued.CopyWithPrivateKey(key).Export(X509ContentType.Pfx), null);
    }
}
