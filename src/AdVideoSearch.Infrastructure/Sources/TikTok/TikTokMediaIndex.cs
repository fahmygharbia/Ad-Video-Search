using System.Globalization;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>A signed mp4 link captured from a search, and when it stops being worth trying.</summary>
public sealed record TikTokMediaHint(Uri Url, string ContentType, bool SupportsRange, DateTimeOffset ExpiresAt);

/// <summary>
/// The mp4 links the adapter saw while parsing (design 8.1, 5.4 step 5). TikTok publishes no
/// per-ad endpoint that a card can be resolved from, and the URL is signed and time-limited, so
/// the adapter remembers what the search just returned, for the design's ten-minute media TTL, and
/// resolves a download from that memory. A link that has aged out is refused in a sentence that
/// says to search again, because a swept hint is gone and pretending otherwise fails at the CDN.
/// </summary>
public sealed class TikTokMediaIndex
{
    private readonly Dictionary<string, TikTokMediaHint> _hints = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private readonly TimeProvider _clock;
    private readonly TimeSpan _ttl;
    private readonly int _capacity;

    public TikTokMediaIndex(TimeProvider clock, TimeSpan? ttl = null, int capacity = 4096)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _ttl = ttl ?? TimeSpan.FromSeconds(TikTokEndpoints.MediaHintTtlSeconds);

        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "The media index needs room for at least one link.");
        }

        _capacity = capacity;
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _hints.Count;
            }
        }
    }

    /// <summary>Records the media one parsed record carries, if it carries any.</summary>
    public void Record(string internalKey, Uri? videoUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(internalKey);

        if (videoUrl is null || !videoUrl.IsAbsoluteUri)
        {
            return;
        }

        var now = _clock.GetUtcNow();

        lock (_gate)
        {
            Prune(now);

            if (_hints.Count >= _capacity && !_hints.ContainsKey(internalKey))
            {
                var oldest = _hints.MinBy(pair => pair.Value.ExpiresAt);

                if (oldest.Key is not null)
                {
                    _hints.Remove(oldest.Key);
                }
            }

            _hints[internalKey] = new TikTokMediaHint(videoUrl, "video/mp4", SupportsRange: true, now + _ttl);
        }
    }

    /// <summary>The link for one card, when it was seen recently enough to still be alive.</summary>
    public bool TryFind(string internalKey, out TikTokMediaHint hint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(internalKey);

        var now = _clock.GetUtcNow();

        lock (_gate)
        {
            if (_hints.TryGetValue(internalKey, out var found) && found.ExpiresAt > now)
            {
                hint = found;

                return true;
            }

            _hints.Remove(internalKey);
        }

        hint = null!;

        return false;
    }

    public void Clear()
    {
        lock (_gate)
        {
            _hints.Clear();
        }
    }

    public override string ToString() => string.Format(CultureInfo.InvariantCulture, "TikTokMediaIndex({0} links)", Count);

    private void Prune(DateTimeOffset now)
    {
        foreach (var (key, hint) in _hints.ToArray())
        {
            if (hint.ExpiresAt <= now)
            {
                _hints.Remove(key);
            }
        }
    }
}
