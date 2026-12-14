namespace AdVideoSearch.Domain.Ads;

/// <summary>
/// A search keyword. The invariants are the request rules from design 6, step 1: 2 to 200
/// characters, and the platform operators (OR, -) rejected rather than silently searched for.
/// </summary>
public sealed record Keyword
{
    public const int MinLength = 2;
    public const int MaxLength = 200;

    private Keyword(string value) => Value = value;

    public string Value { get; }

    public static Keyword Create(string? text)
    {
        var trimmed = text?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            throw new ArgumentException("A keyword is required.", nameof(text));
        }

        if (trimmed.Length < MinLength)
        {
            throw new ArgumentException(
                $"A keyword needs at least {MinLength} characters.", nameof(text));
        }

        if (trimmed.Length > MaxLength)
        {
            throw new ArgumentException(
                $"A keyword cannot be longer than {MaxLength} characters.", nameof(text));
        }

        foreach (var token in trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(token, "OR", StringComparison.Ordinal) || token.StartsWith('-'))
            {
                throw new ArgumentException(
                    "Search operators are not supported. Enter plain keywords.", nameof(text));
            }
        }

        return new Keyword(trimmed);
    }

    public override string ToString() => Value;
}
