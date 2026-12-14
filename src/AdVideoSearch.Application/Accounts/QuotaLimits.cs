namespace AdVideoSearch.Application.Accounts;

/// <summary>
/// The limits one account is held to right now, after the ramp is applied, and the plan they came
/// from. Every enforcement point and the usage meter read this one record, so what a user is shown
/// and what the server enforces cannot drift apart.
/// </summary>
public sealed record QuotaLimits(
    int SearchesPerHour,
    int SearchesPerDay,
    int DownloadsPerDay,
    int ConcurrentSearches,
    int ConcurrentDownloads,
    string PlanCode,
    bool Ramped);
