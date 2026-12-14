namespace AdVideoSearch.Application.Accounts;

/// <summary>
/// Which documents are current and whether a set of acceptances covers them. An acceptance counts
/// only when its version is the current version, so publishing a new version puts every user back
/// through the gate on their next search instead of silently keeping the old consent.
/// </summary>
public sealed class TermsPolicy
{
    private readonly IReadOnlyList<TermsDocument> _documents;

    public TermsPolicy(IEnumerable<TermsDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);

        _documents = documents
            .OrderBy(document => document.Name, StringComparer.Ordinal)
            .ToArray();

        if (_documents.Count == 0)
        {
            throw new ArgumentException("At least one terms document must be configured.", nameof(documents));
        }

        var duplicate = _documents
            .GroupBy(document => document.Name, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);

        if (duplicate is not null)
        {
            throw new ArgumentException($"Two current documents are named '{duplicate.Key}'.", nameof(documents));
        }
    }

    public IReadOnlyList<TermsDocument> Documents => _documents;

    /// <summary>The current document with this name, or null when the name is not one of ours.</summary>
    public TermsDocument? Current(string name) =>
        _documents.FirstOrDefault(document => string.Equals(document.Name, name, StringComparison.Ordinal));

    /// <summary>
    /// The documents still missing at their current version. Empty means the caller has accepted
    /// everything in force.
    /// </summary>
    public IReadOnlyList<TermsDocument> Unaccepted(IEnumerable<TermsAcceptance> accepted)
    {
        ArgumentNullException.ThrowIfNull(accepted);

        var covered = accepted
            .GroupBy(acceptance => acceptance.Document, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(acceptance => acceptance.Version).Max(StringComparer.Ordinal) ?? string.Empty,
                StringComparer.Ordinal);

        return _documents
            .Where(document => !covered.TryGetValue(document.Name, out var version)
                || !string.Equals(version, document.Version, StringComparison.Ordinal))
            .ToArray();
    }
}
