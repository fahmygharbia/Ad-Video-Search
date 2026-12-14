using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>
/// The signature stopped working, and the adapter says so with its own type rather than with an
/// empty page (design 5.4, step 4).
/// </summary>
/// <remarks>
/// The orchestrator's vocabulary is the six faults in design 4.4, so this carries
/// <see cref="AdapterFault.Changed"/>: a rotated salt is a page change that needs a human, not a
/// block and not a retry loop. The dedicated type is what lets a test, a log line or an operator
/// tell "TikTok changed its signature" apart from "TikTok's layout changed" without reading prose.
/// </remarks>
public sealed class TikTokSignatureRejectedException : AdapterFaultException
{
    public TikTokSignatureRejectedException(string message, bool saltRefreshed)
        : base(AdapterFault.Changed, message) => SaltRefreshed = saltRefreshed;

    /// <summary>Whether a fresh salt was read from the site bundle before the last attempt.</summary>
    public bool SaltRefreshed { get; }
}
