namespace AdVideoSearch.Tests.Architecture.TestSupport;

/// <summary>
/// The compiled solution assemblies that ship: everything named AdVideoSearch.* in the test output
/// except the test projects themselves.
/// </summary>
internal static class ProductionAssemblies
{
    internal static IReadOnlyList<string> Files() =>
        Directory
            .EnumerateFiles(AppContext.BaseDirectory, "AdVideoSearch.*.dll", SearchOption.TopDirectoryOnly)
            .Where(file => !System.IO.Path.GetFileName(file).StartsWith("AdVideoSearch.Tests.", StringComparison.Ordinal))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToArray();
}
