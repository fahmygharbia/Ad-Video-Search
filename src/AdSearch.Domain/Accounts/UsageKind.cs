namespace AdSearch.Domain;

/// <summary>What a counter counts. Searches and downloads carry separate allowances.</summary>
public enum UsageKind
{
    Search,
    Download,
}
