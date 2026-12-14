using AdVideoSearch.Api.Accounts;
using AdVideoSearch.Application.Ports;
using AdVideoSearch.Infrastructure.Sources.Google;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AdVideoSearch.Tests.Integration.Accounts;

/// <summary>
/// The free plan's numbers a test wants, when it wants something other than the shipped ones. They
/// seed the plan the factory's own database starts with, which is the only place the numbers live
/// now; a null member leaves the shipped value in place.
/// </summary>
public sealed record AccountsApiOptions(
    int? SearchesPerHour = null,
    int? SearchesPerDay = null,
    int? DownloadsPerDay = null,
    int? ConcurrentSearches = null,
    int? ConcurrentDownloads = null,
    int? RampDays = 0,
    string? AdministratorEmail = null);

/// <summary>
/// The API hosted the way production hosts it, with the substitutions a test needs: a real
/// Postgres database of its own, a clock it can move, and upstream responses from fixtures instead
/// of the network. Everything else, including Identity, the cookie, the policies and the quota
/// ledger, is the shipped code.
/// </summary>
/// <remarks>
/// The ramp is off by default here. It is a real rule with its own tests, and leaving it on would
/// make every other test quietly assert against half the limits.
/// </remarks>
public sealed class AccountsApiFactory : WebApplicationFactory<Program>
{
    public const string AdministratorEmail = "admin@advideosearch.test";

    public const string TestPepper = "test-pepper-0123456789abcdef";

    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "advideosearch-m6-tests", Guid.NewGuid().ToString("N"));
    private readonly string _database;
    private readonly AccountsApiOptions _options;
    private readonly StubMediaAdapter? _media;

    public AccountsApiFactory()
        : this(new AccountsApiOptions(), Recorded(), media: null)
    {
    }

    internal AccountsApiFactory(AccountsApiOptions options, IUpstreamFetcher? fetcher = null, StubMediaAdapter? media = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        Fetcher = fetcher ?? Recorded();
        _media = media;
        _database = AccountsDatabase.New();
    }

    /// <summary>What the API calls for upstream data. A test can hold it, count it or replace it.</summary>
    public IUpstreamFetcher Fetcher { get; }

    public TestClock Clock { get; } = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));

    public string TempRoot => _tempRoot;

    /// <summary>The Google fixtures the search tests run on, cycling so a test can search many times.</summary>
    public static CyclingFetcher Recorded()
    {
        var suggestions = Fixtures.Load("keyword-nike-suggestions");
        var page1 = Fixtures.Load("nike-com-page1");
        var page2 = Fixtures.Load("nike-com-page2");

        return new CyclingFetcher()
            .With(GoogleEndpoints.SearchSuggestionsPath, suggestions.ResponseBody)
            .With(GoogleEndpoints.SearchCreativesPath, page1.ResponseBody, page2.ResponseBody);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseSetting("Relay:TempRoot", _tempRoot);
        // The host chooses its engine from this setting, exactly as a deployment does.
        builder.UseSetting("Database:Provider", AccountsDatabase.Provider.ToString());
        builder.UseSetting("ConnectionStrings:Accounts", _database);
        builder.UseSetting("Accounts:IpHashPepper", TestPepper);
        builder.UseSetting("Accounts:AdministratorEmails:0", _options.AdministratorEmail ?? AdministratorEmail);
        builder.UseSetting("Accounts:PublicBaseUrl", "http://localhost/");

        Set(builder, "Plans:Free:SearchesPerHour", _options.SearchesPerHour);
        Set(builder, "Plans:Free:SearchesPerDay", _options.SearchesPerDay);
        Set(builder, "Plans:Free:DownloadsPerDay", _options.DownloadsPerDay);
        Set(builder, "Search:ConcurrentSearches", _options.ConcurrentSearches);
        Set(builder, "Search:ConcurrentDownloads", _options.ConcurrentDownloads);
        Set(builder, "Search:NewAccountRampDays", _options.RampDays);

        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IStartupFilter, LoopbackAddressFilter>();

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            services.RemoveAll<IUpstreamFetcher>();
            services.AddSingleton(Fetcher);

            if (_media is not null)
            {
                services.RemoveAll<IAdSourceAdapter>();
                services.AddSingleton<IAdSourceAdapter>(_media);
            }
        });
    }

    private static void Set(IWebHostBuilder builder, string key, int? value)
    {
        if (value is not null)
        {
            builder.UseSetting(key, value.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
