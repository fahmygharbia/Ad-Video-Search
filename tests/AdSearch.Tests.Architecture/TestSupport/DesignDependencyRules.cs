namespace AdSearch.Tests.Architecture.TestSupport;

/// <summary>
/// Design section 3.2 as data: for each project, the only projects it may reference. This table
/// is the single statement of the dependency rules; both the project-file test and the compiled
/// assembly test read it.
/// </summary>
/// <remarks>
/// Two entries are wider than design 3.2's diagram, for one reason each, and both were forced by
/// the code rather than chosen:
/// AdSearch.Infrastructure may reference AdSearch.Sources.Abstractions, because the shared fetcher
/// implements an interface the adapters have to call, and an adapter may not reference Application.
/// AdSearch.Api may reference AdSearch.Sources.Abstractions for the same registration line: the
/// composition root registers adapters by their contract type.
/// </remarks>
internal static class DesignDependencyRules
{
    internal static readonly IReadOnlyDictionary<string, string[]> AllowedReferences =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["AdSearch.Domain"] = [],
            ["AdSearch.Browser"] = [],
            ["AdSearch.Sources.Abstractions"] = ["AdSearch.Domain"],
            ["AdSearch.Sources.Meta"] = ["AdSearch.Domain", "AdSearch.Sources.Abstractions", "AdSearch.Browser"],
            ["AdSearch.Sources.Google"] = ["AdSearch.Domain", "AdSearch.Sources.Abstractions"],
            ["AdSearch.Sources.TikTok"] = ["AdSearch.Domain", "AdSearch.Sources.Abstractions"],
            ["AdSearch.Sources.Testing"] = ["AdSearch.Domain", "AdSearch.Sources.Abstractions", "AdSearch.Browser"],
            ["AdSearch.Application"] = ["AdSearch.Domain", "AdSearch.Sources.Abstractions"],
            ["AdSearch.Infrastructure"] = ["AdSearch.Domain", "AdSearch.Application", "AdSearch.Sources.Abstractions"],
            // One migration set per engine. They reference the context and nothing else, so a
            // migration cannot reach into the application layer or the API.
            ["AdSearch.Infrastructure.Migrations.Postgres"] = ["AdSearch.Infrastructure"],
            ["AdSearch.Infrastructure.Migrations.SqlServer"] = ["AdSearch.Infrastructure"],
            ["AdSearch.Relay"] = ["AdSearch.Domain"],
            ["AdSearch.BrowserHost"] = ["AdSearch.Browser"],
            ["AdSearch.Api"] =
            [
                "AdSearch.Domain",
                "AdSearch.Application",
                "AdSearch.Infrastructure",
                "AdSearch.Relay",
                "AdSearch.Sources.Abstractions",
                "AdSearch.Sources.Meta",
                "AdSearch.Sources.Google",
                "AdSearch.Sources.TikTok",
                "AdSearch.Browser",
                // The composition root carries both migration sets, because the engine is a setting
                // rather than a build: EF loads the one the configured provider names.
                "AdSearch.Infrastructure.Migrations.Postgres",
                "AdSearch.Infrastructure.Migrations.SqlServer",
            ],
        };

    /// <summary>
    /// Packages no source project may reference (design 3.2: no relay, EF Core, no cache).
    /// </summary>
    internal static readonly string[] ForbiddenSourcePackages =
    [
        "Microsoft.EntityFrameworkCore",
        "StackExchange.Redis",
        "Microsoft.Extensions.Caching.StackExchangeRedis",
    ];

    internal static bool Allows(string project, string referencedProject) =>
        AllowedReferences.TryGetValue(project, out var allowed)
        && Array.Exists(allowed, candidate => string.Equals(candidate, referencedProject, StringComparison.Ordinal));
}
