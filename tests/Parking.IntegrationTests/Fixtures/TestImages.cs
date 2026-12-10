namespace Parking.IntegrationTests.Fixtures;

/// <summary>
/// Engine images for the Testcontainers fixtures: the same tags and digests as
/// the compose files in deploy/ and docs/versions.md, so tests run on the measured engines.
/// </summary>
internal static class TestImages
{
    public const string PostgreSql =
        "postgis/postgis:18-3.7@sha256:6c3614d782094a536017671547fa94db99ab02b6df28ca8a50eaaacffe9bfdcf";

    public const string MongoDb =
        "mongo:9.0.8@sha256:b0c835c26e5997413e985000f1013c275377cd9607761c1784d486f6dd620b7f";

    public const string Redis =
        "redis:8.12.0@sha256:56a1737794e36c3ebe8a4544a8ab421af3ab1a6488fb2238aec228c404933fed";

    // The observability backend (deploy/compose.observability.yml).
    public const string Prometheus =
        "prom/prometheus:v3.16.0@sha256:e04987641b57704f408e31f6373ba4138ecf27cb4a165d24aabb6c38fddd0f06";
}
