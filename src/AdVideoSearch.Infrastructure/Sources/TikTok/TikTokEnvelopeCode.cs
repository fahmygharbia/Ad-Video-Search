namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>
/// The platform's own answer codes, as members rather than loose numbers (design 4.4). Every
/// measured answer arrived as HTTP 200 with one of these in the body, so the status line says
/// nothing and the envelope is the only thing worth classifying.
/// </summary>
public enum TikTokEnvelopeCode
{
    /// <summary>The request was served.</summary>
    Ok = 0,

    /// <summary>
    /// A parameter the endpoint no longer accepts (measured: <c>limit=25</c> answers this with a
    /// validation message naming the field). Our request shape is what changed.
    /// </summary>
    InvalidRequest = 40000,

    /// <summary>
    /// The platform's own throttle, and it says so: <c>{"code":40100,"msg":"too many requests"}</c>.
    /// Measured on 13 December 2026 at one request a second, after 15 to 27 requests, so this is
    /// the ceiling the bucket in section 7.3 was told it did not have. It is <c>Throttled</c>, the
    /// same fault as an HTTP 429 (design 4.4).
    /// </summary>
    TooManyRequests = 40100,

    /// <summary>
    /// The signature was refused: the salt or the header recipe no longer matches the site. This
    /// is the one fault that needs a human, and it is never allowed to look like an empty result.
    /// </summary>
    SignatureRejected = 40101,
}
