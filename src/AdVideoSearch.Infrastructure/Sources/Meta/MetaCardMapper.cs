using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.Meta;

/// <summary>
/// One relay record as the product's card (design 4.2). Derived fields are computed once here, on
/// the server: the internal key is the identity used for dedupe, selection and the cache, and the
/// source link is the library's own page for the ad, which PRD 5.2 makes mandatory on every card.
/// </summary>
public static class MetaCardMapper
{
    public static AdCard ToCard(MetaRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new AdCard(
            SourceId.Meta,
            SourceSurface.AdLibrary,
            record.AdArchiveId,
            record.PageName ?? "Unknown advertiser",
            AdvertiserVerified: false,
            record.Title,
            record.Body,
            record.ImageUrl ?? record.VideoPreviewImageUrl,
            MediaTypeFor(record),
            Date(record.StartDate),
            Date(record.EndDate),
            record.IsActive,
            Duration: null,
            LanguageCode: null,
            LanguageConfidence.Unknown,
            Countries: null,
            Engagement: null,
            record.CtaText,
            DomainOf(record.LinkUrl) ?? record.Caption,
            MetaEndpoints.AdDetailUrl(record.AdArchiveId),
            InternalKey(record.AdArchiveId));
    }

    /// <summary>{source}:{adId} (design 4.2), lower-case like the Google adapter's key.</summary>
    public static string InternalKey(string adArchiveId) => "meta:" + adArchiveId;

    /// <summary>The ad id inside an internal key, or null when the key belongs to another source.</summary>
    public static string? AdIdFrom(string internalKey)
    {
        ArgumentNullException.ThrowIfNull(internalKey);

        const string Prefix = "meta:";

        return internalKey.StartsWith(Prefix, StringComparison.Ordinal) && internalKey.Length > Prefix.Length
            ? internalKey[Prefix.Length..]
            : null;
    }

    /// <summary>
    /// A record with a video file is a video ad; a record that ships several cards is a carousel;
    /// everything else is a single image.
    /// </summary>
    public static MediaType MediaTypeFor(MetaRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.HasVideo)
        {
            return MediaType.Video;
        }

        return record.CardCount > 1 ? MediaType.Carousel : MediaType.Image;
    }

    /// <summary>The link's host without a www prefix, which is what the card shows as its destination.</summary>
    public static string? DomainOf(string? linkUrl)
    {
        if (string.IsNullOrWhiteSpace(linkUrl) || !Uri.TryCreate(linkUrl, UriKind.Absolute, out var uri))
        {
            return null;
        }

        return uri.Host.StartsWith("www.", StringComparison.Ordinal) ? uri.Host[4..] : uri.Host;
    }

    private static DateOnly? Date(DateTimeOffset? value) =>
        value is null ? null : DateOnly.FromDateTime(value.Value.UtcDateTime);
}
