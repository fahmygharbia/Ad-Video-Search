using AdVideoSearch.Domain.Ads;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.Google;

/// <summary>What a creatives search is scoped to. The measured endpoint accepts no free text.</summary>
public sealed record GoogleSearchTarget
{
    private GoogleSearchTarget(IReadOnlyList<string> advertiserIds, string? domain)
    {
        AdvertiserIds = advertiserIds;
        Domain = domain;
    }

    public IReadOnlyList<string> AdvertiserIds { get; }

    public string? Domain { get; }

    public static GoogleSearchTarget ForAdvertisers(IEnumerable<string> advertiserIds)
    {
        ArgumentNullException.ThrowIfNull(advertiserIds);

        var ids = advertiserIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (ids.Length == 0)
        {
            throw new ArgumentException("A target needs at least one advertiser id.", nameof(advertiserIds));
        }

        return new GoogleSearchTarget(ids, domain: null);
    }

    public static GoogleSearchTarget ForDomain(string domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
        {
            throw new ArgumentException("A target needs a domain.", nameof(domain));
        }

        return new GoogleSearchTarget([], domain.Trim());
    }
}

/// <summary>
/// Builds the form-encoded <c>f.req</c> body the RPC reads (design 5.3, step 1). The field
/// numbers come from <see cref="GoogleFieldMap"/>; the fixture tests compare what this builds
/// with the body the site's own client sent.
/// </summary>
public static class GoogleRequestBuilder
{
    /// <summary>
    /// The creatives search body. No served-date bounds are ever sent: setting
    /// servedDateLowerBound or servedDateUpperBound returns zero records, which the site's own
    /// client reproduces (measured 13 December 2026).
    /// </summary>
    public static string BuildSearchForm(GoogleSearchTarget target, AdQuery query, string? pageToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(query);

        var protoQuery = new JsonObject
        {
            [GoogleFieldMap.Query.GeoCriteriaId.ToString(CultureInfo.InvariantCulture)] =
                new JsonArray(JsonValue.Create(GoogleEndpoints.GeoCriteriaId(query.Country))),
        };

        if (query.VideoOnly)
        {
            protoQuery[GoogleFieldMap.Query.AdFormat.ToString(CultureInfo.InvariantCulture)] =
                JsonValue.Create(GoogleFieldMap.CreativeFormat.Video);
        }

        if (target.Domain is not null)
        {
            protoQuery[GoogleFieldMap.Query.Domain.ToString(CultureInfo.InvariantCulture)] = new JsonObject
            {
                [GoogleFieldMap.DomainFilter.Domain.ToString(CultureInfo.InvariantCulture)] = target.Domain,
                [GoogleFieldMap.DomainFilter.Unique.ToString(CultureInfo.InvariantCulture)] = true,
            };
        }
        else
        {
            var ids = new JsonArray();
            foreach (var id in target.AdvertiserIds)
            {
                ids.Add(JsonValue.Create(id));
            }

            protoQuery[GoogleFieldMap.Query.AdvertiserIds.ToString(CultureInfo.InvariantCulture)] = new JsonObject
            {
                [GoogleFieldMap.Advertisers.AdvertiserIds.ToString(CultureInfo.InvariantCulture)] = ids,
            };
        }

        var request = new JsonObject
        {
            [GoogleFieldMap.Request.NumResults.ToString(CultureInfo.InvariantCulture)] =
                JsonValue.Create(GoogleEndpoints.RecordsPerPage),
            [GoogleFieldMap.Request.Query.ToString(CultureInfo.InvariantCulture)] = protoQuery,
        };

        if (!string.IsNullOrEmpty(pageToken))
        {
            request[GoogleFieldMap.Request.PageToken.ToString(CultureInfo.InvariantCulture)] =
                JsonValue.Create(pageToken);
        }

        request[GoogleFieldMap.Request.RequestContext.ToString(CultureInfo.InvariantCulture)] = new JsonObject
        {
            [GoogleFieldMap.RequestContext.ReportType.ToString(CultureInfo.InvariantCulture)] =
                JsonValue.Create(GoogleEndpoints.ReportType),
            [GoogleFieldMap.RequestContext.UserAge.ToString(CultureInfo.InvariantCulture)] = JsonValue.Create(0),
            [GoogleFieldMap.RequestContext.GeoCriteriaId.ToString(CultureInfo.InvariantCulture)] =
                JsonValue.Create(GoogleEndpoints.ContextGeoCriteriaId),
        };

        return FormEncode(request.ToJsonString());
    }

    /// <summary>
    /// The keyword resolution body. This is the only measured route from a keyword to records:
    /// the creatives RPC's adTextKeyword and candidateNameKeyword fields both return an empty
    /// response for every combination tried.
    /// </summary>
    public static string BuildSuggestionsForm(Keyword keyword, CountryCode country)
    {
        ArgumentNullException.ThrowIfNull(keyword);

        var request = new JsonObject
        {
            [GoogleFieldMap.SuggestionsRequest.Inquiry.ToString(CultureInfo.InvariantCulture)] = keyword.Value,
            [GoogleFieldMap.SuggestionsRequest.NumAdvertiserResults.ToString(CultureInfo.InvariantCulture)] =
                JsonValue.Create(GoogleEndpoints.AdvertiserSuggestions),
            [GoogleFieldMap.SuggestionsRequest.NumDomainResults.ToString(CultureInfo.InvariantCulture)] =
                JsonValue.Create(GoogleEndpoints.AdvertiserSuggestions),
            [GoogleFieldMap.SuggestionsRequest.GeoCriteriaId.ToString(CultureInfo.InvariantCulture)] =
                new JsonArray(JsonValue.Create(GoogleEndpoints.GeoCriteriaId(country))),
            [GoogleFieldMap.SuggestionsRequest.SortOptions.ToString(CultureInfo.InvariantCulture)] = new JsonObject
            {
                ["1"] = JsonValue.Create(1),
            },
        };

        return FormEncode(request.ToJsonString());
    }

    /// <summary>The one form field the RPC reads, encoded the way the site's own client encodes it.</summary>
    public static string FormEncode(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        var builder = new StringBuilder(GoogleEndpoints.FormField.Length + 1 + (json.Length * 3));
        builder.Append(GoogleEndpoints.FormField);
        builder.Append('=');
        builder.Append(Uri.EscapeDataString(json));

        return builder.ToString();
    }

    /// <summary>The absolute URL of one RPC call, with the region the site uses.</summary>
    public static Uri Url(string path, CountryCode country) =>
        new Uri(BaseUrl(country), path + "?authuser=");

    private static Uri BaseUrl(CountryCode country) =>
        new Uri(
            $"{GoogleEndpoints.BaseAddress.Scheme}://{GoogleEndpoints.BaseAddress.Host}" +
            $"{GoogleEndpoints.BaseAddress.AbsolutePath}?{GoogleEndpoints.RegionQueryKey}={GoogleEndpoints.RegionCode(country)}");
}
