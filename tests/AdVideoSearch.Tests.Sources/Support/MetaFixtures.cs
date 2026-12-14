using System.Globalization;
using System.Text.Json.Nodes;

namespace AdVideoSearch.Tests.Sources.Support;

/// <summary>
/// The Meta responses recorded on 13 December 2026: one real library document, the real 403
/// challenge, and one real mp4. Nothing here is synthesized; the small documents used by the
/// browser tests are built separately, and are only there to keep a multi-search loop fast.
/// </summary>
internal static class MetaFixtures
{
    private const string Root = "tests/Fixtures/meta/ad-library/EG";

    public static string RequestUrl { get; } =
        "https://www.facebook.com/ads/library/?active_status=active&ad_type=all&country=EG&q=nike&search_type=keyword_unordered&media_type=video";

    public static string DocumentHtml { get; } = File.ReadAllText(Path.Combine(RepositoryRoot.Path, Root, "keyword-nike-video.html"));

    public static string ChallengeHtml { get; } = File.ReadAllText(Path.Combine(RepositoryRoot.Path, Root, "challenge-403-sample.html"));

    public static string CaptureJson { get; } = File.ReadAllText(Path.Combine(RepositoryRoot.Path, Root, "capture.json"));

    public static byte[] Media { get; } = File.ReadAllBytes(Path.Combine(RepositoryRoot.Path, Root, "media", "1683875283373637-sd.mp4"));

    public const string MediaContentType = "video/mp4";

    /// <summary>A video ad id from the recorded document, whose mp4 is the committed fixture.</summary>
    public const string VideoAdId = "1683875283373637";

    /// <summary>A DPA record from the recorded document: several cards, image urls, no video.</summary>
    public const string CarouselAdId = "1588153329760669";
}

/// <summary>
/// Small documents in the measured shape, for the browser tests: a relay JSON at
/// ad_library_main.search_results_connection and an entry-point echo of the country and query.
/// </summary>
internal static class MetaDocuments
{
    public static string Small(int records, string country = "EG", string query = "nike", bool withVideo = true)
    {
        var edges = new JsonArray();

        for (var index = 0; index < records; index++)
        {
            var snapshot = new JsonObject
            {
                ["body"] = new JsonObject { ["text"] = $"body {index}" },
                ["title"] = $"advertiser {index}",
                ["cta_text"] = "Shop now",
                ["link_url"] = "https://example.test/product",
                ["caption"] = "example.test",
                ["display_format"] = withVideo ? "VIDEO" : "DPA",
            };

            if (withVideo)
            {
                snapshot["videos"] = new JsonArray(new JsonObject
                {
                    ["video_hd_url"] = "https://video.example.test/hd.mp4",
                    ["video_sd_url"] = "https://video.example.test/sd.mp4",
                    ["video_preview_image_url"] = "https://image.example.test/preview.jpg",
                });
            }
            else
            {
                snapshot["cards"] = new JsonArray(new JsonObject
                {
                    ["title"] = $"card {index}",
                    ["original_image_url"] = "https://image.example.test/card.jpg",
                    ["link_url"] = "https://example.test/product",
                });
            }

            edges.Add(new JsonObject
            {
                ["node"] = new JsonObject
                {
                    ["collated_results"] = new JsonArray(new JsonObject
                    {
                        ["ad_archive_id"] = (1000 + index).ToString(CultureInfo.InvariantCulture),
                        ["page_id"] = "42",
                        ["page_name"] = $"advertiser {index}",
                        ["start_date"] = 1_788_073_200,
                        ["end_date"] = 1_797_148_800,
                        ["is_active"] = true,
                        ["snapshot"] = snapshot,
                    }),
                },
            });
        }

        var relay = new JsonObject
        {
            ["count"] = records,
            ["edges"] = edges,
            ["page_info"] = new JsonObject { ["has_next_page"] = false, ["end_cursor"] = null },
        };

        var entryPoint = new JsonObject
        {
            ["country"] = country,
            ["query"] = query,
            ["mediaType"] = withVideo ? "video" : "all",
        };

        var echoPayload = "{\"otherProps\":" + entryPoint.ToJsonString() + "}";
        var relayPayload = "{\"ad_library_main\":{\"search_results_connection\":" + relay.ToJsonString() + "}}";

        return $$"""
            <!DOCTYPE html>
            <html><head><title>Ad Library</title>
            <style>@font-face{font-family:blocked;src:url('/fonts/blocked.woff2')}</style>
            </head>
            <body>
            <div style="font-family:blocked">ad library</div>
            <img src="/media/blocked.jpg" alt="">
            <script type="application/json" data-sjs>{{echoPayload}}</script>
            <script type="application/json" data-sjs>{{relayPayload}}</script>
            </body></html>
            """;
    }
}
