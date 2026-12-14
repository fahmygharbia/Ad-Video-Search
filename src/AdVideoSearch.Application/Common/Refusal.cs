namespace AdVideoSearch.Application.Common;

/// <summary>
/// A refusal, described as a stable code plus the values a message needs, never as a finished
/// sentence. The product ships in three languages, so the sentence a person reads is built by the
/// client from the code and these values; <see cref="Detail"/> exists for logs, curl and older
/// clients, and nothing user-facing should render it.
/// </summary>
/// <param name="Code">The stable machine key, from <see cref="ErrorCodes"/>.</param>
/// <param name="Values">The numbers, names and documents the message needs.</param>
/// <param name="Detail">An English explanation for developers, not for the screen.</param>
public sealed record Refusal(string Code, IReadOnlyDictionary<string, object?> Values, string Detail)
{
    public static Refusal Of(string code, string detail, IReadOnlyDictionary<string, object?>? values = null) =>
        new(code, values ?? Empty, detail);

    private static IReadOnlyDictionary<string, object?> Empty { get; } = new Dictionary<string, object?>(StringComparer.Ordinal);
}
