namespace AdVideoSearch.Infrastructure.Browser;

/// <summary>
/// How a browser fetch failed, in the browser's own vocabulary. AdVideoSearch.Infrastructure.Browser may not
/// reference the adapter contract (design 3.2), so the mapping from these to the adapter's six
/// faults lives in the Meta adapter, in one place, where it can be tested.
/// </summary>
public enum BrowserFault
{
    /// <summary>A wall: the challenge never cleared, a login wall, or a CAPTCHA.</summary>
    Blocked = 1,

    /// <summary>The document came back but was not the page the caller asked for.</summary>
    UnexpectedDocument = 2,

    /// <summary>The pool had no session to give inside the lease window.</summary>
    Busy = 3,

    /// <summary>The navigation itself ran out of time.</summary>
    Timeout = 4,

    /// <summary>The browser answered with an error status, or the driver failed.</summary>
    Upstream = 5,

    /// <summary>The host is draining or has been disposed, so it takes no new work.</summary>
    ShutDown = 6,
}

/// <summary>One browser failure, carrying the status that produced it when there was one.</summary>
public sealed class BrowserFaultException : Exception
{
    public BrowserFaultException(BrowserFault fault, string message, int? statusCode = null)
        : base(message)
    {
        Fault = fault;
        StatusCode = statusCode;
    }

    public BrowserFaultException(BrowserFault fault, string message, Exception innerException)
        : base(message, innerException) => Fault = fault;

    public BrowserFault Fault { get; }

    /// <summary>The HTTP status the browser saw, when the failure came from one.</summary>
    public int? StatusCode { get; }
}
