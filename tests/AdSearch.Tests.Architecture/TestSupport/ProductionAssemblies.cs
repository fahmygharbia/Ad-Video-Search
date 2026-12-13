namespace AdSearch.Tests.Architecture.TestSupport;

/// <summary>
/// The compiled solution assemblies that ship: everything named AdSearch.* in the test output
/// except the test projects themselves.
/// </summary>
internal static class ProductionAssemblies
{
    internal static IReadOnlyList<string> Files() =>
        Directory
            .EnumerateFiles(AppContext.BaseDirectory, "AdSearch.*.dll", SearchOption.TopDirectoryOnly)
            .Where(file => !System.IO.Path.GetFileName(file).StartsWith("AdSearch.Tests.", StringComparison.Ordinal))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToArray();
}
