namespace AdVideoSearch.Application.Billing;

/// <summary>
/// Resolves the plan an account is held to right now. It is a port so the quota gate can ask the
/// question without knowing whether the answer comes from Postgres, and so a test can answer it
/// with a plan of its own.
/// </summary>
public interface IPlanResolver
{
    Task<EffectivePlan> ResolveAsync(Guid accountId, DateTimeOffset now, CancellationToken ct);
}
