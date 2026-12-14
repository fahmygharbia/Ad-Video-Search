using System.ComponentModel.DataAnnotations;

namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>
/// The TikTok adapter's own configuration (design Appendix B, section 5.4). The salt lives here
/// rather than in a constant because it rotates on any deploy: changing it is a configuration
/// change, not a code change.
/// </summary>
public sealed class TikTokOptions
{
    public const string SectionName = "Sources:TikTok";

    /// <summary>
    /// The salt the <c>user-sign</c> header is built from. Empty means "read it from the site
    /// bundle", which costs one page fetch and one chunk fetch before the first search.
    /// </summary>
    public string Salt { get; set; } = string.Empty;

    /// <summary>
    /// The <c>web-id</c> header. Any stable id string is accepted (measured); the value only has
    /// to stay the same between requests, because it is part of the signed material.
    /// </summary>
    public string WebId { get; set; } = "advideosearch-web-id";

    /// <summary>
    /// Whether a salt refresh may read the site's bundle. On by default: it is the only way the
    /// adapter can follow a rotation without a deploy.
    /// </summary>
    public bool ExtractSaltFromBundle { get; set; } = true;

    /// <summary>How long a resolved salt is trusted before it is resolved again (design: one hour).</summary>
    [Range(1, 1440)]
    public int SaltTtlMinutes { get; set; } = 60;

    /// <summary>How long a failed extraction is remembered, so a broken bundle is not refetched per search.</summary>
    [Range(1, 1440)]
    public int FailedExtractionRetryMinutes { get; set; } = 5;

    public TimeSpan SaltTtl => TimeSpan.FromMinutes(SaltTtlMinutes);

    public TimeSpan FailedExtractionRetry => TimeSpan.FromMinutes(FailedExtractionRetryMinutes);

    /// <summary>
    /// Fails the deploy rather than the first search: a salt that is neither configured nor
    /// readable cannot sign anything, and an empty web id cannot be part of a signature.
    /// </summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Salt) && !ExtractSaltFromBundle)
        {
            throw new InvalidOperationException(
                $"{SectionName}:Salt is empty and {nameof(ExtractSaltFromBundle)} is off, so no signature can be computed.");
        }

        if (string.IsNullOrWhiteSpace(WebId))
        {
            throw new InvalidOperationException($"{SectionName}:WebId must not be empty.");
        }
    }
}
