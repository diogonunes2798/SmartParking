using System.Reflection;
using System.Runtime.CompilerServices;

namespace Parking.ArchitectureTests;

[Trait("Category", "Architecture")]
public sealed class TypeDesignTests
{
    public static TheoryData<string> SourceProjects => [.. Layers.SourceProjects];

    [Theory]
    [MemberData(nameof(SourceProjects))]
    public void ConcreteClasses_SourceAssembly_AreSealed(string assemblyName)
    {
        var types = Assembly.Load(new AssemblyName(assemblyName)).GetTypes();

        var unsealed = types
            .Where(type => type is { IsClass: true, IsAbstract: false, IsSealed: false })
            .Where(IsHandWritten)
            .Select(type => type.FullName);

        Assert.Empty(unsealed);
    }

    // Compiler-generated types (closures; the top-level Program lives in the global
    // namespace), types emitted by source generators into framework namespaces and the
    // migrations and model snapshot that dotnet-ef generates (decision F2-SEALED) are not
    // ours to seal.
    private static bool IsHandWritten(Type type) =>
        !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
        && type.Namespace?.StartsWith("Parking", StringComparison.Ordinal) == true
        && !IsEfCoreGenerated(type);

    // By base type name, so this project needs no EF Core reference.
    private static bool IsEfCoreGenerated(Type type) =>
        type.BaseType?.FullName is "Microsoft.EntityFrameworkCore.Migrations.Migration"
            or "Microsoft.EntityFrameworkCore.Infrastructure.ModelSnapshot";
}
