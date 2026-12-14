namespace AdVideoSearch.Application.Ports;

/// <summary>
/// The only error vocabulary the orchestrator understands (design 4.4). Each member decides
/// the user's sentence, the breaker's behaviour and the metric.
/// </summary>
public enum AdapterFault
{
    /// <summary>HTTP 429 or a platform-specific "too many requests" body.</summary>
    Throttled = 1,

    /// <summary>403 after the challenge, a login wall, or a CAPTCHA. The hard boundary.</summary>
    Blocked = 2,

    /// <summary>A canary or country-echo mismatch, or a parse yield under 30% of expected.</summary>
    Changed = 3,

    /// <summary>No first page inside the per-source deadline.</summary>
    Timeout = 4,

    /// <summary>5xx, DNS, TLS or a malformed body.</summary>
    Upstream = 5,

    /// <summary>The request cannot be served at all: country outside coverage, media on a preview-only source.</summary>
    NotSupported = 6,
}
