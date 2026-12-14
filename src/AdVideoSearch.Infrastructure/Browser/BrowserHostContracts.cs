namespace AdVideoSearch.Infrastructure.Browser;

/// <summary>What the host answers when a session is leased.</summary>
public sealed record SessionLeaseDto(string SessionId, int SearchesUsed);

/// <summary>What a caller posts to fetch one document through a leased session.</summary>
public sealed record FetchRequestDto(string? Url, string? DocumentMarker, int? ChallengeTimeoutSeconds);

/// <summary>One document as the host returns it (design 3.1: the document HTML for a URL).</summary>
public sealed record FetchResponseDto(
    int StatusCode,
    string Html,
    string? FinalUrl,
    int RequestsIssued,
    int RequestsAborted,
    bool ChallengeHandled,
    double ElapsedMs);

/// <summary>A browser failure as the host reports it, in the browser's own vocabulary.</summary>
public sealed record BrowserFaultDto(string Fault, string Message, int? StatusCode);
