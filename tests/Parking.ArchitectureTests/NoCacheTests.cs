using System.Text.RegularExpressions;

namespace Parking.ArchitectureTests;

/// <summary>
/// .claude/rules/performance.md, project exception: no cache of any kind (HybridCache,
/// IMemoryCache, IDistributedCache, output or response caching) over availability or occupancy
/// state, in any variant; in H, availability is read straight from Redis (F3 step 11). The code
/// has no cache at all, so the rule is checked on the whole source tree, not on one feature: the
/// enrichment map (Q11) is configuration held in a plain dictionary, not a cache library.
/// </summary>
[Trait("Category", "Architecture")]
public sealed partial class NoCacheTests
{
    [Fact]
    public void Source_NoCacheTypesOrMiddleware()
    {
        var offending = SourceFiles()
            .Where(file => CacheUsage().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(RepositoryRoot.Path, file));

        Assert.Empty(offending);
    }

    [Fact]
    public void Projects_NoCachingPackages()
    {
        var offending = Directory.EnumerateFiles(Path.Combine(RepositoryRoot.Path, "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(project => CachingPackage().IsMatch(File.ReadAllText(project)))
            .Select(project => Path.GetRelativePath(RepositoryRoot.Path, project));

        Assert.Empty(offending);
    }

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(Path.Combine(RepositoryRoot.Path, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    [GeneratedRegex(@"\b(IMemoryCache|MemoryCache|HybridCache|IDistributedCache|AddOutputCache|UseOutputCache|CacheOutput|AddResponseCaching|UseResponseCaching|ResponseCache)\b")]
    private static partial Regex CacheUsage();

    [GeneratedRegex(@"Include=""(Microsoft\.Extensions\.Caching|Microsoft\.AspNetCore\.OutputCaching|ZiggyCreatures|EasyCaching)")]
    private static partial Regex CachingPackage();
}
