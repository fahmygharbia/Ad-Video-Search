using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;

namespace AdVideoSearch.Tests.Relay.Support;

/// <summary>
/// The source side of a batch, faked: every ad resolves to the local media host unless the test
/// says that ad has no file, which is the labelled gap a batch has to survive.
/// </summary>
internal sealed class FakeMediaResolver : IMediaResolver
{
    private readonly Dictionary<string, string> _refusals = new(StringComparer.Ordinal);

    /// <summary>Every internal key the runner asked about, in order, which proves the queue order.</summary>
    public List<string> Resolved { get; } = [];

    public bool SupportsRange { get; set; } = true;

    public Uri MediaUrl { get; set; } = new("https://cdn.example.com/media/creative.mp4");

    /// <summary>Blocks a resolution until the test releases it, so a pause can be aimed at an item.</summary>
    public Func<AdRef, Task>? Before { get; set; }

    public FakeMediaResolver Refuse(string internalKey, string sentence)
    {
        _refusals[internalKey] = sentence;

        return this;
    }

    public async Task<ResolvedMedia> ResolveAsync(AdRef adRef, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(adRef);

        if (Before is not null)
        {
            await Before(adRef).ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
        Resolved.Add(adRef.InternalKey);

        return _refusals.TryGetValue(adRef.InternalKey, out var sentence)
            ? throw new MediaNotAvailableException(sentence)
            : new ResolvedMedia(MediaUrl, "video/mp4", SupportsRange, null);
    }
}
