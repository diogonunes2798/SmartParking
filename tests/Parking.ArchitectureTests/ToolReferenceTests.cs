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

        Assert.DoesNotContain(references, name => name is "Parking.Migrator" or "Parking.Simulator");
    }

    private static List<string> ProjectReferences(string path) =>
        [.. XDocument.Load(path).Descendants("ProjectReference")
            .Select(element => (string?)element.Attribute("Include"))
            .OfType<string>()
            .Select(include => Path.GetFileNameWithoutExtension(include.Replace('\\', '/')))];
}
