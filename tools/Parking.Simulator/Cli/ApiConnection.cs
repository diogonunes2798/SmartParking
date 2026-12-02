using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Parking.Simulator.Cli;

/// <summary>The HTTP handler of the commands that call a running API.</summary>
internal static class ApiConnection
{
    /// <summary>Trusts only <paramref name="authority"/> when given; the system's roots otherwise.</summary>
    public static SocketsHttpHandler Handler(FileInfo? authority)
    {
        var handler = new SocketsHttpHandler();
        if (authority is not null)
        {
            var policy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
            policy.CustomTrustStore.Add(X509CertificateLoader.LoadCertificateFromFile(authority.FullName));
            handler.SslOptions = new SslClientAuthenticationOptions { CertificateChainPolicy = policy };
        }

        return handler;
    }
}
