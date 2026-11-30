using System.Reflection;

namespace Parking.ArchitectureTests;

[Trait("Category", "Architecture")]
public sealed class AssemblyReferenceTests
{
    public static TheoryData<string> SourceProjects => [.. Layers.SourceProjects];

    public static TheoryData<string> CoreProjects => [.. Layers.CoreProjects];

    [Theory]
    [MemberData(nameof(SourceProjects))]
    public void ReferencedAssemblies_SourceAssembly_OnlyAllowedLayers(string assemblyName)
    {
        var references = ReferencedNames(assemblyName);

        var forbidden = references
            .Where(name => name.StartsWith("Parking.", StringComparison.Ordinal))
            .Except(Layers.AllowedProjectReferences[assemblyName]);

        Assert.Empty(forbidden);
    }

    [Fact]
    public void ReferencedAssemblies_Domain_OnlyBaseLibrary()
    {
        var references = ReferencedNames(Layers.Domain);

        var forbidden = references.Where(name => !IsBaseLibrary(name));

        Assert.Empty(forbidden);
    }

    [Theory]
    [MemberData(nameof(CoreProjects))]
    public void ReferencedAssemblies_CoreAssembly_NoPersistenceOrWeb(string assemblyName)
    {
        var references = ReferencedNames(assemblyName);

        var forbidden = references.Where(name =>
            Layers.PersistenceAndWebPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)));

        Assert.Empty(forbidden);
    }

    private static IEnumerable<string> ReferencedNames(string assemblyName) =>
        Assembly.Load(new AssemblyName(assemblyName))
            .GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .OfType<string>();

    private static bool IsBaseLibrary(string name) =>
        name is "netstandard" or "mscorlib" || name.StartsWith("System", StringComparison.Ordinal);
}
