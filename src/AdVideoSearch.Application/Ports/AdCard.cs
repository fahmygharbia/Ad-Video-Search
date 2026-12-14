using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Ports;

/// <summary>
/// The normalized ad record (design 4.2). Every field a source may not expose is nullable, and
/// a null is always explained by the source's capability map, never guessed.
/// </summary>
public sealed record AdCard(
    SourceId Source,
    SourceSurface Surface,
    string? AdId,
    string Advertiser,
    bool AdvertiserVerified,
    string? Title,
    string? BodyText,
    string? ThumbnailUrl,
    MediaType MediaType,
    DateOnly? FirstShown,
    DateOnly? LastShown,
    bool? IsActive,
    TimeSpan? Duration,
    string? LanguageCode,
    LanguageConfidence LanguageConfidence,
    IReadOnlyList<string>? Countries,
    EngagementRange? Engagement,
    string? CtaLabel,
    string? DestinationDomain,
    Uri SourceUrl,
    string InternalKey);
