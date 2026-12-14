using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using System.Security.Cryptography;
using System.Text;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>
/// Maps one parsed record onto the contract's card (design 4.2, 5.4 step 3). Pure: no clock, no
/// network, no state.
/// </summary>
/// <remarks>
/// The capability map is what makes this honest. A Creative Center record carries no run dates, no
/// ad id, no country and no engagement band, so every one of those fields is null here and the map
/// says why. The advertiser name is empty on most records (measured: 9 of 48), and an empty name is
/// shown as "Unknown advertiser" rather than as a blank cell.
/// </remarks>
public static class TikTokCardMapper
{
    /// <summary>What a record with no brand name shows, matching the Meta adapter's own fallback.</summary>
    public const string UnknownAdvertiser = "Unknown advertiser";

    /// <summary>The internal key prefix design 4.2 gives a Creative Center record.</summary>
    public const string InternalKeyPrefix = "tiktok:cc:";

    /// <summary>How many hex characters of the media URL hash the key keeps.</summary>
    public const int InternalKeyHashLength = 16;

    /// <summary>
    /// The card for one record. <paramref name="country"/> and <paramref name="keyword"/> are what
    /// the source link is built from, because the site has no per-ad route.
    /// </summary>
    public static AdCard ToCard(TikTokTopAd ad, CountryCode country, string? keyword)
    {
        ArgumentNullException.ThrowIfNull(ad);

        return new AdCard(
            SourceId.TikTok,
            SourceSurface.CreativeCenter,
            AdId: null,
            string.IsNullOrWhiteSpace(ad.BrandName) ? UnknownAdvertiser : ad.BrandName,
            AdvertiserVerified: false,
            ad.Title,
            BodyText: null,
            ad.Cover?.ToString(),
            ad.VideoUrl is null ? MediaType.Image : MediaType.Video,
            FirstShown: null,
            LastShown: null,
            IsActive: null,
            ad.Duration,
            LanguageCode: null,
            LanguageConfidence.Unknown,
            Countries: null,
            Engagement: null,
            CtaLabel: null,
            DestinationDomain: null,
            TikTokEndpoints.SourceUrl(country, keyword),
            ad.VideoUrl is null ? FallbackKey(ad) : InternalKey(ad.VideoUrl));
    }

    /// <summary>
    /// The identity design 4.2 gives a record with no ad id: the media URL's hash. Measured on
    /// 13 December 2026: the mp4 URL is signed and its query rotates on every request, so this key
    /// is stable within one search and not across two. The README records what that costs.
    /// </summary>
    public static string InternalKey(Uri mediaUrl)
    {
        ArgumentNullException.ThrowIfNull(mediaUrl);

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(mediaUrl.AbsoluteUri)));

        return InternalKeyPrefix + hash[..InternalKeyHashLength];
    }

    /// <summary>
    /// A record with no playable file still needs a key. It uses the same recipe over the cover
    /// image, which is the only stable address such a record has.
    /// </summary>
    private static string FallbackKey(TikTokTopAd ad)
    {
        var material = ad.Cover?.AbsoluteUri ?? ad.MaterialId;

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(material)));

        return InternalKeyPrefix + hash[..InternalKeyHashLength];
    }
}
