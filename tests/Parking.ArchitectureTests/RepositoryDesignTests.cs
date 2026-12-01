using System.Reflection;

namespace Parking.ArchitectureTests;

/// <summary>
/// .claude/rules/data-access.md: specific repositories only, never a generic one, and
/// Application interfaces that expose no IQueryable, DbContext or store client types.
/// </summary>
[Trait("Category", "Architecture")]
public sealed class RepositoryDesignTests
{
    private static readonly string[] StoreNamespacePrefixes =
        ["Microsoft.EntityFrameworkCore", "Npgsql", "MongoDB", "StackExchange.Redis"];

    [Fact]
    public void Interfaces_Application_AreNotGeneric()
    {
        var generic = ApplicationInterfaces()
            .Where(type => type.IsGenericTypeDefinition)
            .Select(type => type.FullName);

        Assert.Empty(generic);
    }

    [Fact]
    public void Interfaces_Application_ExposeNoQueryableOrStoreTypes()
    {
        var offending = ApplicationInterfaces()
            .SelectMany(type => type.GetMethods().Select(method => (Type: type, Method: method)))
            .Where(pair => SignatureTypes(pair.Method).SelectMany(Flatten).Any(IsForbidden))
            .Select(pair => $"{pair.Type.FullName}.{pair.Method.Name}");

        Assert.Empty(offending);
    }

    [Fact]
    public void Repositories_Infrastructure_HaveNoGenericTypes()
    {
        var generic = Assembly.Load(new AssemblyName(Layers.Postgres)).GetTypes()
            .Where(type => type.IsGenericTypeDefinition && type.Namespace?.StartsWith("Parking", StringComparison.Ordinal) == true)
            .Select(type => type.FullName);

        Assert.Empty(generic);
    }

    private static IEnumerable<Type> ApplicationInterfaces() =>
        Assembly.Load(new AssemblyName(Layers.Application)).GetExportedTypes().Where(type => type.IsInterface);

    private static IEnumerable<Type> SignatureTypes(MethodInfo method) =>
        [method.ReturnType, .. method.GetParameters().Select(parameter => parameter.ParameterType)];

    private static IEnumerable<Type> Flatten(Type type)
    {
        yield return type;

        var inner = type.HasElementType ? [type.GetElementType()!] : type.GetGenericArguments();
        foreach (var argument in inner.SelectMany(Flatten))
        {
            yield return argument;
        }
    }

    private static bool IsForbidden(Type type) =>
        (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IQueryable<>))
        || type == typeof(IQueryable)
        || StoreNamespacePrefixes.Any(prefix => type.Namespace?.StartsWith(prefix, StringComparison.Ordinal) == true);
}
