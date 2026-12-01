using Parking.IntegrationTests.Fixtures;

// One container per engine for the whole test assembly (CLAUDE.md, Testes).
[assembly: AssemblyFixture(typeof(PostgresFixture))]
[assembly: AssemblyFixture(typeof(MongoFixture))]
[assembly: AssemblyFixture(typeof(RedisFixture))]
