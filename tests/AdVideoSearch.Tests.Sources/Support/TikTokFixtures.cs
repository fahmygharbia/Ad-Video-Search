using System.Text.Json;

namespace AdVideoSearch.Tests.Sources.Support;

/// <summary>
/// One recorded top-ads answer: the request URL that produced it and the body the endpoint sent.
/// </summary>
internal sealed record TikTokFixture(string Name, Uri RequestUrl, string ResponseBody);

/// <summary>
/// Reads the TikTok fixtures: real responses captured on 13 December 2026, each with the request
/// URL that produced it. The media fixture is a real 720p mp4 served by the platform's CDN.
/// </summary>
internal static class TikTokFixtures
{
    private const string Root = "tests/Fixtures/tiktok/creative-center";

    /// <summary>The recorded page size ceiling the capture proved: 20 records, and 25 refused.</summary>
    public const string CoffeeSaudiArabia = "SA/coffee-page1";

    public const string TopAdsSaudiArabiaPage1 = "SA/top-ads-page1";

    public const string TopAdsSaudiArabiaPage2 = "SA/top-ads-page2";

    public const string CoffeeUnitedArabEmirates = "AE/coffee-page1";

    public const string CoffeeEgypt = "EG/coffee-page1";

    public const string SignatureRejected = "SA/signature-rejected";

    public const string LimitRejected = "SA/limit-rejected";

    public const string TooManyRequests = "AU/too-many-requests";

    public const string BundleExcerpt = "SA/bundle-excerpt.js";

    public const string MediaFile = "media/7715010952388149266-720p.mp4";

    public static TikTokFixture Load(string relativePath)
    {
        var path = Path.Combine(RepositoryRoot.Path, Root.Replace('/', Path.DirectorySeparatorChar), relativePath + ".json");

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;

        return new TikTokFixture(
            relativePath,
            new Uri(root.GetProperty("url").GetString()!, UriKind.Absolute),
            root.GetProperty("resp").GetString() ?? string.Empty);
    }

    /// <summary>The real script excerpt that carries the signature salt.</summary>
    public static string Bundle() => File.ReadAllText(Path.Combine(
        RepositoryRoot.Path, Root.Replace('/', Path.DirectorySeparatorChar), BundleExcerpt));

    /// <summary>The real recorded mp4, for the relay test that runs without the network.</summary>
    public static byte[] Media() => File.ReadAllBytes(Path.Combine(
        RepositoryRoot.Path, Root.Replace('/', Path.DirectorySeparatorChar), MediaFile));
}
