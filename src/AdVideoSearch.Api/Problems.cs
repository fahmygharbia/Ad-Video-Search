using AdVideoSearch.Application.Common;
using AdVideoSearch.Domain.Accounts;
using System.Globalization;
using AdVideoSearch.Application;
using AdVideoSearch.Application.Search;

namespace AdVideoSearch.Api;

/// <summary>
/// The one place an error leaves this API: an RFC 7807 problem document carrying a stable
/// <c>code</c> and the <c>values</c> a message needs. The product ships in Arabic, English and
/// Spanish, so a client builds the sentence it shows from the code; <c>detail</c> is an English
/// explanation for logs and curl and is not meant to be rendered.
/// </summary>
/// <remarks>
/// Every refusal goes through here rather than through a hand-built body at the endpoint, so a
/// client has one shape to read and one list of codes to translate.
/// </remarks>
internal static class Problems
{
    private const string TypeBase = "https://advideosearch.invalid/problems/";

    private static readonly Dictionary<string, object?> NoValues = new(StringComparer.Ordinal);

    /// <summary>An application-level refusal, which already names its code and its values.</summary>
    public static IResult From(HttpContext http, Refusal refusal, int status, TimeSpan? retryAfter = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(refusal);

        return Of(http, status, refusal.Code, refusal.Detail, refusal.Values, retryAfter);
    }

    public static IResult Of(
        HttpContext http,
        int status,
        string code,
        string detail,
        IReadOnlyDictionary<string, object?>? values = null,
        TimeSpan? retryAfter = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(code);

        if (retryAfter is { } wait)
        {
            http.Response.Headers.RetryAfter = ((int)Math.Ceiling(Math.Max(0, wait.TotalSeconds)))
                .ToString(CultureInfo.InvariantCulture);
        }

        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["code"] = code,
            ["values"] = values ?? NoValues,
            ["traceId"] = http.TraceIdentifier,
        };

        return Results.Problem(
            detail: detail,
            statusCode: status,
            title: TitleFor(code),
            type: TypeBase + code,
            extensions: extensions);
    }

    /// <summary>A quota refusal, which is a problem document like every other refusal.</summary>
    public static IResult Quota(HttpContext http, Domain.Accounts.QuotaDecision decision, int? requested = null)
    {
        ArgumentNullException.ThrowIfNull(http);

        var refusal = requested is { } count
            ? Application.Accounts.QuotaRefusal.DescribeBatch(decision, count)
            : Application.Accounts.QuotaRefusal.Describe(decision);

        return From(http, refusal, StatusCodes.Status429TooManyRequests, decision.RetryAfter);
    }

    /// <summary>
    /// A request that did not validate. The field messages stay for developers, and each field also
    /// carries a code, which is what a client translates.
    /// </summary>
    public static IResult Validation(HttpContext http, IReadOnlyList<ValidationFailure> failures)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(failures);

        var errors = failures
            .GroupBy(failure => failure.Field, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(failure => failure.Message).ToArray(),
                StringComparer.Ordinal);

        var fields = failures
            .Select(failure => new { field = failure.Field, code = failure.Code })
            .ToArray();

        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["code"] = ErrorCodes.SearchInvalid,
            ["values"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["fields"] = fields },
            ["traceId"] = http.TraceIdentifier,
        };

        return Results.ValidationProblem(
            errors,
            detail: "The search was refused before any source was called.",
            statusCode: StatusCodes.Status400BadRequest,
            title: TitleFor(ErrorCodes.SearchInvalid),
            type: TypeBase + ErrorCodes.SearchInvalid,
            extensions: extensions);
    }

    /// <summary>
    /// The short English category of a code. A client shows its own text; this is the part of a
    /// problem document a developer reads first.
    /// </summary>
    private static string TitleFor(string code) => code.Split('.')[0] switch
    {
        "auth" => "Sign in required",
        "account" => "Account",
        "confirmation" => "Confirmation link",
        "terms" => "Terms not accepted",
        "search" => "Search refused",
        "quota" => "Allowance used up",
        "download" => "Download refused",
        "batch" => "Batch refused",
        "plan" => "Plan refused",
        "subscription" => "Subscription refused",
        _ => "Request refused",
    };
}
