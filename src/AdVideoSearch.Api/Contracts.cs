using AdVideoSearch.Application.Search;
using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Api;

/// <summary>What a browser posts to search.</summary>
public sealed record SearchRequestDto(
    string? Keyword,
    string? Country,
    DateOnly? From,
    DateOnly? To,
    int? ResultsPerSource,
    bool? VideoOnly,
    IReadOnlyList<SourceId>? Sources);

/// <summary>One card as the grid renders it.</summary>
public sealed record AdCardDto(
    string Source,
    string? AdId,
    string InternalKey,
    string Advertiser,
    bool AdvertiserVerified,
    string? Title,
    string? BodyText,
    string? ThumbnailUrl,
    string MediaType,
    DateOnly? FirstShown,
    DateOnly? LastShown,
    double? DurationSeconds,
    string? LanguageCode,
    string? DestinationDomain,
    string SourceUrl,
    bool Downloadable,
    string? DownloadNote);

/// <summary>
/// One source's outcome. <see cref="State"/> and <see cref="Reason"/> are what the chip shows; a
/// source that returned nothing never renders as "no results".
/// </summary>
public sealed record SourceOutcomeDto(
    string Source,
    string State,
    int Returned,
    int? TotalAvailable,
    string? Fault,
    double ElapsedMs,
    string? Reason);

/// <summary>The whole answer to one search.</summary>
public sealed record SearchOutcomeDto(
    Guid SearchId,
    IReadOnlyList<AdCardDto> Cards,
    IReadOnlyList<SourceOutcomeDto> Sources,
    int FetchedWindowSize,
    DateTimeOffset CompletedAt,
    IReadOnlyList<string> Rejected)
{
    public static SearchOutcomeDto From(SearchOutcome outcome, IReadOnlyDictionary<SourceId, MediaAvailability> media) => new(
        outcome.SearchId,
        outcome.Cards.Select(card => ToDto(card, media[card.Source])).ToArray(),
        outcome.Sources
            .Select(pair => new SourceOutcomeDto(
                pair.Key.ToString(),
                pair.Value.State.ToString(),
                pair.Value.Returned,
                pair.Value.TotalAvailable,
                pair.Value.Fault?.ToString(),
                Math.Round(pair.Value.Elapsed.TotalMilliseconds, 1),
                pair.Value.Reason))
            .OrderBy(dto => dto.Source, StringComparer.Ordinal)
            .ToArray(),
        outcome.FetchedWindowSize,
        outcome.CompletedAt,
        []);

    private static AdCardDto ToDto(AdCard card, MediaAvailability availability) => new(
        card.Source.ToString(),
        card.AdId,
        card.InternalKey,
        card.Advertiser,
        card.AdvertiserVerified,
        card.Title,
        card.BodyText,
        card.ThumbnailUrl,
        card.MediaType.ToString(),
        card.FirstShown,
        card.LastShown,
        card.Duration?.TotalSeconds,
        card.LanguageCode,
        card.DestinationDomain,
        card.SourceUrl.ToString(),
        availability == MediaAvailability.DirectFile,
        availability switch
        {
            MediaAvailability.DirectFile => null,
            MediaAvailability.PreviewOnly => "This ad plays in a preview only. There is no file to download.",
            _ => "This source has no media for this ad.",
        });
}

/// <summary>A source's declared capabilities, which is how the UI greys a chip or a button.</summary>
public sealed record SourceCapabilitiesDto(
    string Source,
    string Surface,
    string DisplayName,
    bool SupportsKeyword,
    bool SupportsCountry,
    bool SupportsDateRangePush,
    bool SupportsPaging,
    int MaxRecordsPerFetch,
    string Media,
    IReadOnlyDictionary<string, string> Fields,
    IReadOnlyList<string> Countries,
    double RequestsPerSecond,
    int Burst,
    int DailyRequestCeiling)
{
    public static SourceCapabilitiesDto From(SourceCapabilities capabilities) => new(
        capabilities.Source.ToString(),
        capabilities.Surface.ToString(),
        capabilities.DisplayName,
        capabilities.SupportsKeyword,
        capabilities.SupportsCountry,
        capabilities.SupportsDateRangePush,
        capabilities.SupportsPaging,
        capabilities.MaxRecordsPerFetch,
        capabilities.Media.ToString(),
        capabilities.Fields.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value.ToString(), StringComparer.Ordinal),
        capabilities.Countries.Select(country => country.ToString()).ToArray(),
        capabilities.Rate.RequestsPerSecond,
        capabilities.Rate.Burst,
        capabilities.Rate.DailyRequestCeiling);
}

/// <summary>One job's live progress, which is what the queue panel polls.</summary>
public sealed record DownloadStatusDto(string State, long BytesWritten, long? BytesExpected, string? Fault);

/// <summary>A request to start one download.</summary>
public sealed record DownloadRequestDto(SourceId Source, string InternalKey);

/// <summary>What the client gets back when a download starts.</summary>
public sealed record DownloadStartedDto(Guid JobId, string Token, string State, string Url);

/// <summary>Why a download did not start: the labelled gap, in a sentence.</summary>
public sealed record DownloadRefusedDto(string Source, string Reason);
