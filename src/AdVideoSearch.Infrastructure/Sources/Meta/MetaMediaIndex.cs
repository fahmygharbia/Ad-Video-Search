using System.Globalization;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.Meta;

/// <summary>A media link captured from a search, and when it stops being worth trying.</summary>
public sealed record MetaMediaHint(Uri Url, string ContentType, bool SupportsRange, DateTimeOffset ExpiresAt);

/// <summary>
/// The media links the adapter saw while parsing (design 8.1). Meta publishes no per-ad endpoint:
/// the mp4 URL exists only inside a search document, and it is signed with an expiry. So the
/// adapter remembers the links it just parsed, for the design's own ten-minute media TTL, and
/// resolves a download from that memory rather than re-searching.
/// </summary>
/// <remarks>
/// This is adapter state, not a cache: it lives in the adapter's own process, is never shared, and
/// holds only what a search already returned. A link that has aged out is refused with a sentence
/// that says so, because a swept hint is gone and pretending otherwise would fail at the CDN.
/// </remarks>
public sealed class MetaMediaIndex
{
    private readonly Dictionary<string, MetaMediaHint> _hints = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private readonly TimeProvider _clock;
    private readonly TimeSpan _ttl;
    private readonly int _capacity;

    public MetaMediaIndex(TimeProvider clock, TimeSpan? ttl = null, int capacity = 4096)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _ttl = ttl ?? TimeSpan.FromSeconds(MetaEndpoints.MediaHintTtlSeconds);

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

    /// <summary>Records the media a parsed record carries, if it carries any.</summary>
    public void Record(MetaRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var now = _clock.GetUtcNow();
        var hint = HintFor(record, now);

        if (hint is null)
        {
            return;
        }

        lock (_gate)
        {
            Prune(now);

            if (_hints.Count >= _capacity && !_hints.ContainsKey(record.AdArchiveId))
            {
                var oldest = _hints.MinBy(pair => pair.Value.ExpiresAt);

                if (oldest.Key is not null)
                {
                    _hints.Remove(oldest.Key);
                }
            }

            _hints[record.AdArchiveId] = hint;
        }
    }

    /// <summary>The link for one ad, when it was seen recently enough to still be alive.</summary>
    public bool TryFind(string adArchiveId, out MetaMediaHint hint)
    {
        ArgumentNullException.ThrowIfNull(adArchiveId);

        var now = _clock.GetUtcNow();

        lock (_gate)
        {
            if (_hints.TryGetValue(adArchiveId, out var found) && found.ExpiresAt > now)
            {
                hint = found;

                return true;
            }

            _hints.Remove(adArchiveId);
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

    private MetaMediaHint? HintFor(MetaRecord record, DateTimeOffset now)
    {
        var ttlExpiry = now + _ttl;

        if (record.VideoHdUrl is { Length: > 0 } hd && Uri.TryCreate(hd, UriKind.Absolute, out var hdUri))
        {
            return new MetaMediaHint(hdUri, "video/mp4", SupportsRange: true, ExpiryOf(hdUri, ttlExpiry));
        }

        if (record.VideoSdUrl is { Length: > 0 } sd && Uri.TryCreate(sd, UriKind.Absolute, out var sdUri))
        {
            return new MetaMediaHint(sdUri, "video/mp4", SupportsRange: true, ExpiryOf(sdUri, ttlExpiry));
        }

        if (record.ImageUrl is { Length: > 0 } image && Uri.TryCreate(image, UriKind.Absolute, out var imageUri))
        {
            return new MetaMediaHint(imageUri, "image/jpeg", SupportsRange: false, ExpiryOf(imageUri, ttlExpiry));
        }

        return null;
    }

    /// <summary>
    /// The signed URL carries its own expiry in the <c>oe</c> query parameter, as hex unix seconds.
    /// The hint dies at whichever comes first, that expiry or the design's TTL.
    /// </summary>
    private static DateTimeOffset ExpiryOf(Uri url, DateTimeOffset ttlExpiry)
    {
        var query = url.Query;

        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=', StringComparison.Ordinal);

            if (separator <= 0 || !pair.AsSpan(0, separator).SequenceEqual("oe"))
            {
                continue;
            }

            if (long.TryParse(pair[(separator + 1)..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var seconds)
                && seconds > 0)
            {
                var signed = DateTimeOffset.FromUnixTimeSeconds(seconds);

                return signed < ttlExpiry ? signed : ttlExpiry;
            }
        }

        return ttlExpiry;
    }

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
