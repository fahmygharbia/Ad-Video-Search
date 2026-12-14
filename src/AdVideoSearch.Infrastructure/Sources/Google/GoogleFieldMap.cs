namespace AdVideoSearch.Infrastructure.Sources.Google;

/// <summary>
/// The proto field numbers of the two RPCs, read from the site's own descriptor on
/// 13 December 2026. They are constants, not magic numbers, because a shape change must fail one
/// named assertion rather than silently move a value into the wrong field.
/// </summary>
public static class GoogleFieldMap
{
    /// <summary>SearchCreativesRequest.</summary>
    public static class Request
    {
        public const int NumResults = 2;
        public const int Query = 3;
        public const int PageToken = 4;
        public const int RequestContext = 7;
    }

    /// <summary>SearchCreativesRequest.RequestContext.</summary>
    public static class RequestContext
    {
        public const int ReportType = 1;
        public const int UserAge = 2;
        public const int GeoCriteriaId = 3;
    }

    /// <summary>CreativeSearchQuery, the request's protoQuery.</summary>
    public static class Query
    {
        public const int AdvertiserId = 1;
        public const int AdTextKeyword = 3;
        public const int AdFormat = 4;
        public const int ServedDateLowerBound = 6;
        public const int ServedDateUpperBound = 7;
        public const int GeoCriteriaId = 8;
        public const int CandidateNameKeyword = 11;
        public const int Domain = 12;
        public const int AdvertiserIds = 13;
    }

    /// <summary>The wrapper message the advertiser id list travels in.</summary>
    public static class Advertisers
    {
        public const int AdvertiserIds = 1;
    }

    /// <summary>The domain filter message.</summary>
    public static class DomainFilter
    {
        public const int Domain = 1;
        public const int Unique = 2;
    }

    /// <summary>SearchCreativesResponse.</summary>
    public static class Response
    {
        public const int Creative = 1;
        public const int NextPageToken = 2;
        public const int NumMatchedResults = 3;
        public const int NumMatchedResultsLowerBound = 4;
        public const int NumMatchedResultsUpperBound = 5;
    }

    /// <summary>CreativePreview.</summary>
    public static class Creative
    {
        public const int AdvertiserId = 1;
        public const int CreativeId = 2;
        public const int RenderingVariation = 3;
        public const int CreativeFormat = 4;
        public const int ReportedByUser = 5;
        public const int ActivityStart = 6;
        public const int ActivityEnd = 7;
        public const int ImpressionsLowerBound = 8;
        public const int ImpressionsUpperBound = 9;
        public const int AdvertiserName = 12;
        public const int NumServedDays = 13;
        public const int MatchedDomain = 14;
        public const int PoliticalRegion = 15;
        public const int IsAdvertiserUnverified = 16;
    }

    /// <summary>CreativePreview.RenderingVariation: the preview loader and the image fragment.</summary>
    public static class RenderingVariation
    {
        /// <summary>Video and rich media: a preview loader URL, never a file.</summary>
        public const int PreviewLoader = 1;

        public const int PreviewLoaderUrl = 4;

        /// <summary>Image ads: an HTML img tag as a string, not a clean URL.</summary>
        public const int ImageFragment = 3;

        public const int ImageFragmentHtml = 2;
    }

    /// <summary>google.protobuf.Timestamp, the shape activityStart and activityEnd arrive in.</summary>
    public static class Timestamp
    {
        public const int Seconds = 1;
        public const int Nanos = 2;
    }

    /// <summary>The creativeFormat enum, confirmed from the site's own enum table.</summary>
    public static class CreativeFormat
    {
        public const int Unknown = 0;
        public const int Text = 1;
        public const int Image = 2;
        public const int Video = 3;
    }

    /// <summary>SearchSuggestionsRequest.</summary>
    public static class SuggestionsRequest
    {
        public const int Inquiry = 1;
        public const int NumAdvertiserResults = 2;
        public const int NumDomainResults = 3;
        public const int GeoCriteriaId = 4;
        public const int SortOptions = 5;
    }

    /// <summary>SearchSuggestionsResponse.</summary>
    public static class SuggestionsResponse
    {
        public const int Suggestion = 1;
        public const int AdvertiserSuggestion = 1;
        public const int DomainSuggestion = 2;
    }

    /// <summary>SearchSuggestionsResponse.AdvertiserSuggestion.</summary>
    public static class AdvertiserSuggestion
    {
        public const int Name = 1;
        public const int Id = 2;
        public const int GeoCode = 3;
    }

    /// <summary>SearchSuggestionsResponse.DomainSuggestion.</summary>
    public static class DomainSuggestion
    {
        public const int Domain = 1;
    }
}
