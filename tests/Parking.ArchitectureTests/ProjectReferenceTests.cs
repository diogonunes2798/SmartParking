namespace Parking.ArchitectureTests;

[Trait("Category", "Architecture")]
public sealed class ProjectReferenceTests
{
    public static TheoryData<string> SourceProjects => [.. Layers.SourceProjects];

    public static TheoryData<string> CoreProjects => [.. Layers.CoreProjects];

    [Theory]
    [MemberData(nameof(SourceProjects))]
    public void ProjectReferences_SourceProject_OnlyAllowedLayers(string projectName)
    {
        var project = ProjectFile.Load(projectName);

        var forbidden = project.ProjectReferences.Except(Layers.AllowedProjectReferences[projectName]);

        Assert.Empty(forbidden);
    }

    [Fact]
    public void ProjectReferences_Domain_None()
    {
        var project = ProjectFile.Load(Layers.Domain);

        Assert.Empty(project.ProjectReferences);
        Assert.Empty(project.PackageReferences);
        Assert.Empty(project.FrameworkReferences);
    }

    [Theory]
    [MemberData(nameof(CoreProjects))]
    public void PackageReferences_CoreProject_NoPersistenceOrWebPackages(string projectName)
    {
        var project = ProjectFile.Load(projectName);

        var forbidden = project.PackageReferences.Where(IsPersistenceOrWeb);

        Assert.Empty(forbidden);
    }

    [Theory]
    [MemberData(nameof(CoreProjects))]
    public void Sdk_CoreProject_PlainSdkWithoutAspNetFramework(string projectName)
    {
        var project = ProjectFile.Load(projectName);

        Assert.Equal("Microsoft.NET.Sdk", project.Sdk);
        Assert.DoesNotContain("Microsoft.AspNetCore.App", project.FrameworkReferences);
    }

    private static bool IsPersistenceOrWeb(string name) =>
        Layers.PersistenceAndWebPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
}
