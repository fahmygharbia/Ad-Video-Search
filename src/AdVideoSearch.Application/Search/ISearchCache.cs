namespace AdVideoSearch.Application.Search;

/// <summary>
/// The merged window and its per-source outcomes, stored for the search TTL (design 7.1). M1
/// ships the in-process implementation; the Redis one is M4, and this interface is the seam.
/// </summary>
public interface ISearchCache
{
    bool TryGet(string key, out SearchOutcome? outcome);

    void Set(string key, SearchOutcome outcome, TimeSpan ttl);
}
