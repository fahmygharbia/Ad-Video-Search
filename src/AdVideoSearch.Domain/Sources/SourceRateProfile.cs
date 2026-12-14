namespace AdVideoSearch.Domain.Sources;

/// <summary>
/// The politeness numbers a source declares (design 4.3, Appendix B): refill rate, burst
/// capacity and the hard daily ceiling.
/// </summary>
public sealed record SourceRateProfile
{
    public SourceRateProfile(double requestsPerSecond, int burst, int dailyRequestCeiling)
    {
        if (requestsPerSecond <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requestsPerSecond), requestsPerSecond, "A refill rate must be positive.");
        }

        if (burst <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(burst), burst, "A burst capacity must be positive.");
        }

        if (dailyRequestCeiling <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dailyRequestCeiling), dailyRequestCeiling, "A daily ceiling must be positive.");
        }

        RequestsPerSecond = requestsPerSecond;
        Burst = burst;
        DailyRequestCeiling = dailyRequestCeiling;
    }

    public double RequestsPerSecond { get; }

    public int Burst { get; }

    public int DailyRequestCeiling { get; }
}
