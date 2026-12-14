using System.Text.Json;

namespace AdVideoSearch.Tests.Integration;

/// <summary>
/// Reads the captured responses the API tests run on, from the same fixture set the adapter tests
/// use.
/// </summary>
internal sealed record Fixture(string RequestForm, string ResponseBody);

internal static class Fixtures
{
    private const string Root = "tests/Fixtures/google/transparency-center/EG";

    public static Fixture Load(string name)
    {
        var path = Path.Combine(RepositoryRoot.Path, Root.Replace('/', Path.DirectorySeparatorChar), name + ".json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;

        var request = root.TryGetProperty("req", out var req) ? req.GetString() ?? string.Empty : string.Empty;

        return new Fixture(request, root.GetProperty("resp").GetString() ?? string.Empty);
    }
}

/// <summary>The solution directory, found by walking up from the test binaries.</summary>
internal static class RepositoryRoot
{
    private static readonly string[] SolutionFiles = ["AdVideoSearch.slnx", "AdVideoSearch.sln"];

    internal static string Path { get; } = Find();

    private static string Find()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (SolutionFiles.Any(file => File.Exists(System.IO.Path.Combine(directory.FullName, file))))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException($"No solution file above {AppContext.BaseDirectory}.");
    }
}
