using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Parking.Application.Security;

/// <summary>
/// Trust in the application's own certificate authority for connections to the engines (RNF-06,
/// F3 step 12d). The MongoDB C# driver silently ignores <c>tlsCAFile</c> in the connection string
/// and StackExchange.Redis has no CA option, so both validate the server certificate through
/// <see cref="Validate"/>. It uses only the BCL, and the infrastructures share it.
/// A certificate is accepted when the system already trusts it, or when its only fault is an
/// untrusted chain and that chain builds up to this CA. A host name mismatch, a missing
/// certificate or any other error is refused, so trusting the CA never switches the name check off.
/// </summary>
public sealed class CaTrust
{
    private readonly X509Certificate2 authority;

    private CaTrust(X509Certificate2 authority) => this.authority = authority;

    /// <summary>
    /// Loads the CA certificate (PEM). It throws when the file is missing or is not a certificate:
    /// a host configured with a CA file must not start, or silently fall back, without it.
    /// </summary>
    public static CaTrust FromFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"The CA certificate file configured for TLS does not exist: {path}", path);
        }

        return new CaTrust(X509CertificateLoader.LoadCertificateFromFile(path));
    }

    /// <summary>The <see cref="RemoteCertificateValidationCallback"/> shape (<c>SslStream</c>, the MongoDB driver, StackExchange.Redis).</summary>
    public bool Validate(object? sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors) =>
        Validate(certificate, errors);

    /// <summary>The validation of a server certificate; <paramref name="chain"/> is not needed, the CA builds its own.</summary>
    public bool Validate(X509Certificate? certificate, SslPolicyErrors errors)
    {
        if (certificate is null)
        {
            return false;
        }

        if (errors == SslPolicyErrors.None)
        {
            return true;
        }

        if (errors != SslPolicyErrors.RemoteCertificateChainErrors)
        {
            return false;
        }

        using var server = new X509Certificate2(certificate);
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(authority);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(server)
            && chain.ChainElements.Count > 0
            && chain.ChainElements[^1].Certificate.Thumbprint == authority.Thumbprint;
    }
}
