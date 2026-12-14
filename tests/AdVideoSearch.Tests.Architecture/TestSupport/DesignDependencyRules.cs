namespace AdVideoSearch.Tests.Architecture.TestSupport;

/// <summary>
/// The layering as data: for each project, the only projects it may reference. This table is the
/// single statement of the dependency rules; both the project-file test and the compiled assembly
/// test read it.
/// </summary>
/// <remarks>
/// One project per layer, plus the two hosts the product needs: the API and the loopback worker
/// that owns Chrome. Infrastructure holds the adapters, split into folders by responsibility
/// (Accounts, Search, Browser, Relay, Sources), and it is the only layer allowed to reach a
/// technology. Application holds the ports those adapters implement, so nothing above it names a
/// technology.
/// </remarks>
internal static class DesignDependencyRules
{
    internal static readonly IReadOnlyDictionary<string, string[]> AllowedReferences =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["AdVideoSearch.Domain"] = [],
            ["AdVideoSearch.Application"] = ["AdVideoSearch.Domain"],
            ["AdVideoSearch.Infrastructure"] = ["AdVideoSearch.Domain", "AdVideoSearch.Application"],
            // One migration set per engine. They reference the context and nothing else, so a
            // migration cannot reach into the application layer or the API.
            ["AdVideoSearch.Infrastructure.Migrations.Postgres"] = ["AdVideoSearch.Infrastructure"],
            ["AdVideoSearch.Infrastructure.Migrations.SqlServer"] = ["AdVideoSearch.Infrastructure"],
            // The worker host runs the browser adapters, so it sits above Infrastructure like any
            // other host and knows nothing of the API.
            ["AdVideoSearch.BrowserHost"] = ["AdVideoSearch.Infrastructure"],
            ["AdVideoSearch.Api"] =
            [
                "AdVideoSearch.Domain",
                "AdVideoSearch.Application",
                "AdVideoSearch.Infrastructure",
                // The composition root carries both migration sets, because the engine is a setting
                // rather than a build: EF loads the one the configured provider names.
                "AdVideoSearch.Infrastructure.Migrations.Postgres",
                "AdVideoSearch.Infrastructure.Migrations.SqlServer",
            ],
        };

    /// <summary>
    /// Packages the source adapters may not reference: an adapter reads a platform and returns
    /// cards, and it never stores anything or reaches a cache (design 3.2).
    /// </summary>
    internal static readonly string[] ForbiddenSourcePackages =
    [
        "Microsoft.EntityFrameworkCore",
        "Microsoft.EntityFrameworkCore.Relational",
        "Microsoft.EntityFrameworkCore.SqlServer",
        "Npgsql.EntityFrameworkCore.PostgreSQL",
        "StackExchange.Redis",
        "Microsoft.Extensions.Caching.StackExchangeRedis",
    ];

    internal static bool Allows(string project, string referencedProject) =>
        AllowedReferences.TryGetValue(project, out var allowed)
        && Array.Exists(allowed, candidate => string.Equals(candidate, referencedProject, StringComparison.Ordinal));
}
