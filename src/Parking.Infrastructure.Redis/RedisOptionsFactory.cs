using Parking.Application.Security;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis;

/// <summary>
/// The StackExchange.Redis options of the application (F3 step 12d). One factory, so the hosts and
/// the ACL tests connect the same way. Variant H has a single Redis primary, so the library's
/// primary-election and topology probing are switched off: they would need commands the
/// application users are not allowed (<c>GET</c> of the tie-break key, <c>SUBSCRIBE</c> to the
/// configuration channel, <c>CLUSTER NODES</c>, <c>CONFIG GET</c>, which can return the replication
/// password), and the application never uses them. <c>ECHO</c> is part of the handshake and is
/// granted in deploy/redis/users.acl.template.
/// </summary>
internal static class RedisOptionsFactory
{
    public static ConfigurationOptions Create(string connectionString, string? tlsCaFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var options = ConfigurationOptions.Parse(connectionString);
        options.AbortOnConnectFail = false;
        options.TieBreaker = string.Empty;
        options.ConfigurationChannel = string.Empty;
        options.CommandMap = CommandMap.Create(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CONFIG", "CLUSTER" }, available: false);

        if (!string.IsNullOrWhiteSpace(tlsCaFile))
        {
            // Redis:TlsCaFile (RNF-06): the server certificate must chain to our CA and match the host name.
            // FromFile throws when the file is missing, so the host does not start without the trust it was told to use.
            var trust = CaTrust.FromFile(tlsCaFile);
            options.CertificateValidation += (_, certificate, _, errors) => trust.Validate(certificate, errors);
        }

        return options;
    }
}
