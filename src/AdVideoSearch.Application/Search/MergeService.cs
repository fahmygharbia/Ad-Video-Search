using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Application.Search;

/// <summary>
/// Dedupe and ordering, both server-side (design 6, "How the merged result is ordered").
/// Ordering is deterministic: ties break on the internal key, so a re-render never reshuffles the
/// grid.
/// </summary>
public static class MergeService
{
    /// <summary>
    /// One card per (source, ad id). The same creative on two sources does not collapse, because
    /// the records differ. Longest running first; cards without a first-shown date sort last;
    /// equal dates interleave across sources before falling back to the internal key.
    /// </summary>
    public static IReadOnlyList<AdCard> Merge(IReadOnlyList<AdCard> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);

        var seen = new HashSet<(SourceId, string)>();
        var deduped = new List<AdCard>(cards.Count);

        foreach (var card in cards)
        {
            if (seen.Add((card.Source, card.InternalKey)))
            {
                deduped.Add(card);
            }
        }

        var sourceRank = deduped
            .Select(card => card.Source)
            .Distinct()
            .OrderBy(source => source)
            .Select((source, index) => (source, index))
            .ToDictionary(pair => pair.source, pair => pair.index);

        return deduped
            .OrderBy(card => card.FirstShown.HasValue ? 0 : 1)
            .ThenBy(card => card.FirstShown ?? DateOnly.MaxValue)
            .ThenBy(card => sourceRank[card.Source])
            .ThenBy(card => card.InternalKey, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// The date window, applied here for a source that cannot push it upstream (design 6 counts
    /// the window the product actually showed). A card with no run dates is kept, because its
    /// window is unknown rather than outside the range.
    /// </summary>
    public static IReadOnlyList<AdCard> WithinWindow(IReadOnlyList<AdCard> cards, DateRange range)
    {
        ArgumentNullException.ThrowIfNull(cards);

        return cards
            .Where(card => card.FirstShown is null
                || card.LastShown is null
                || (card.FirstShown <= range.To && card.LastShown >= range.From))
            .ToArray();
    }
}
