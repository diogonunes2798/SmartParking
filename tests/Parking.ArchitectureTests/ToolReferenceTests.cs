using System.Xml.Linq;

namespace Parking.ArchitectureTests;

/// <summary>
/// The migration tool (F3 step 12c, decision F2-MIG) runs as the schema owner, whose password the API
/// and the workers must never hold: it references the PostgreSQL infrastructure and nothing else, and
/// no source project references it.
/// </summary>
[Trait("Category", "Architecture")]
public sealed class ToolReferenceTests
{
    [Fact]
    public void Migrator_ReferencesOnlyTheNpgsqlInfrastructure()
    {
        var references = ProjectReferences(Path.Combine(RepositoryRoot.Path, "tools", "Parking.Migrator", "Parking.Migrator.csproj"));

        Assert.Equal([Layers.Postgres], references);
    }

    [Theory]
    [MemberData(nameof(Layers.SourceProjectNames), MemberType = typeof(Layers))]
    public void SourceProjects_DoNotReferenceTools(string projectName)
    {
        var references = ProjectReferences(Path.Combine(RepositoryRoot.Path, "src", projectName, $"{projectName}.csproj"));

        Assert.DoesNotContain(references, name => name is "Parking.Migrator" or "Parking.Seeder" or "Parking.Simulator" or "Parking.LoadTests");
    }

    /// <summary>
    /// The simulator computes the expected results (guião F5, step 5): it must not share code with
    /// the prototype, or a defect would agree with itself.
    /// </summary>
    [Fact]
    public void Simulator_ReferencesNoProject()
    {
        var references = ProjectReferences(Path.Combine(RepositoryRoot.Path, "tools", "Parking.Simulator", "Parking.Simulator.csproj"));

        Assert.Empty(references);
    }

    /// <summary>The seeding tool writes through the application, never through a host or the availability state (F5-H).</summary>
    [Fact]
    public void Seeder_ReferencesNoHostNorRedis()
    {
        var references = ProjectReferences(Path.Combine(RepositoryRoot.Path, "tools", "Parking.Seeder", "Parking.Seeder.csproj"));

        Assert.NotEmpty(references);
        Assert.DoesNotContain(references, name => name is Layers.Api or Layers.Workers or Layers.Redis);
    }

    /// <summary>
    /// The load generator calls the API from outside, like any client: it shares the simulator's profiles and anomaly planner
    /// and no source project, so what it measures is the API, not code it shares with it (F5, step 8).
    /// </summary>
    [Fact]
    public void LoadTests_ReferenceOnlyTheSimulator()
    {
        var references = ProjectReferences(Path.Combine(RepositoryRoot.Path, "load", "Parking.LoadTests", "Parking.LoadTests.csproj"));

        Assert.Equal(["Parking.Simulator"], references);
    }

    private static List<string> ProjectReferences(string path) =>
        [.. XDocument.Load(path).Descendants("ProjectReference")
            .Select(element => (string?)element.Attribute("Include"))
            .OfType<string>()
            .Select(include => Path.GetFileNameWithoutExtension(include.Replace('\\', '/')))];
}
