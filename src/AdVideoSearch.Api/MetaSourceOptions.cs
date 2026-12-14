using System.ComponentModel.DataAnnotations;

namespace AdVideoSearch.Api;

/// <summary>
/// Where the API finds the browser host (design 3.1, 14 decision 2). Meta is the one source that
/// needs a browser, and the browser lives in its own process, so this is the only address the API
/// needs for it.
/// </summary>
public sealed class MetaSourceOptions
{
    public const string SectionName = "Sources:Meta";

    /// <summary>The kill switch for the source (design Appendix B).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The browser host's local endpoint. Loopback only, by design.</summary>
    public string BrowserHostBaseAddress { get; set; } = "http://127.0.0.1:5199";

    /// <summary>
    /// How long the API waits on the host for one document: longer than the host's own navigation
    /// ceiling, so the host's fault arrives before the API gives up on it.
    /// </summary>
    [Range(5, 120)]
    public int RequestTimeoutSeconds { get; set; } = 60;

    public TimeSpan RequestTimeout => TimeSpan.FromSeconds(RequestTimeoutSeconds);

    public void Validate()
    {
        if (!Enabled)
        {
            return;
        }

        if (!Uri.TryCreate(BrowserHostBaseAddress, UriKind.Absolute, out var address))
        {
            throw new InvalidOperationException($"{SectionName}:BrowserHostBaseAddress must be an absolute URL.");
        }

        if (!address.IsLoopback)
        {
            throw new InvalidOperationException($"{SectionName}:BrowserHostBaseAddress must be a loopback address: the browser host is a local worker.");
        }
    }
}
