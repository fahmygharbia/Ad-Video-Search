using System.Text.Json;

namespace AdVideoSearch.Tests.Sources.Support;

/// <summary>
/// Reads the captured responses the adapter tests run on. Each fixture is the pair the capture
/// wrote: the request body the site's own client sent, and the response body it received.
/// </summary>
internal sealed record Fixture(string Name, string RequestForm, string ResponseBody)
{
    public string RequestJson => RequestForm.StartsWith("f.req=", StringComparison.Ordinal)
        ? Uri.UnescapeDataString(RequestForm["f.req=".Length..])
        : RequestForm;
}

internal static class Fixtures
{
    private const string Root = "tests/Fixtures/google/transparency-center/EG";

    public static Fixture Load(string name)
    {
        var path = Path.Combine(RepositoryRoot.Path, Root.Replace('/', Path.DirectorySeparatorChar), name + ".json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;

        var request = root.TryGetProperty("req", out var req) ? req.GetString() ?? string.Empty : string.Empty;
        var response = root.GetProperty("resp").GetString() ?? string.Empty;

        return new Fixture(name, request, response);
    }

    /// <summary>The real thumbnail captured alongside the records, for the relay's own tests.</summary>
    public static string ThumbnailPath =>
        Path.Combine(RepositoryRoot.Path, Root.Replace('/', Path.DirectorySeparatorChar), "thumbnail-simgad-2511038379301775514.png");
}
