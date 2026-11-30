using System.Xml.Linq;

namespace Parking.ArchitectureTests;

/// <summary>
/// Declared dependencies of a project, read from its .csproj.
/// The compiler drops unused references from assembly metadata, so the
/// project file is the only place where an unused forbidden reference shows.
/// </summary>
internal sealed record ProjectFile(
    string Name,
    string Sdk,
    IReadOnlyList<string> ProjectReferences,
    IReadOnlyList<string> PackageReferences,
    IReadOnlyList<string> FrameworkReferences)
{
    public static ProjectFile Load(string projectName)
    {
        var path = Path.Combine(RepositoryRoot.Path, "src", projectName, $"{projectName}.csproj");
        var document = XDocument.Load(path);
        var root = document.Root ?? throw new InvalidOperationException($"Empty project file: {path}");

        return new ProjectFile(
            projectName,
            (string?)root.Attribute("Sdk") ?? string.Empty,
            [.. Includes(root, "ProjectReference").Select(Path.GetFileNameWithoutExtension).OfType<string>()],
            [.. Includes(root, "PackageReference")],
            [.. Includes(root, "FrameworkReference")]);
    }

    private static IEnumerable<string> Includes(XElement root, string itemName) =>
        root.Descendants(itemName)
            .Select(item => (string?)item.Attribute("Include"))
            .OfType<string>()
            .Select(include => include.Replace('\\', '/'));
}
