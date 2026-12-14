namespace AdVideoSearch.Domain.Ads;

/// <summary>Two-level confidence plus "not detected" (design 14, decision 9).</summary>
public enum LanguageConfidence
{
    Unknown = 1,
    Low = 2,
    High = 3,
}
