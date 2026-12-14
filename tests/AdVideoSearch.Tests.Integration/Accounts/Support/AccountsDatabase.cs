using System.Globalization;
using AdVideoSearch.Infrastructure.Accounts;

namespace AdVideoSearch.Tests.Integration.Accounts;

/// <summary>
/// The database the account tests run against (design 11.4: the integration suite runs against a real
/// database), on whichever engine the run is pointed at.
/// </summary>
/// <remarks>
/// <para>
/// One database is migrated once per run and then copied. The copies matter because the free plan is
/// seeded from configuration when a host starts: a test that asks for different numbers needs its
/// own database, or the first host to start would decide the numbers for every test after it.
/// </para>
/// <para>
/// How a copy is made is the one thing that differs by engine. Postgres copies a template database in
/// a single statement, from a template no test ever connects to, because Postgres refuses to copy a
/// database with a session attached. SQL Server has no such statement, so a copy is created empty and
/// migrated; it costs a migration and gives the same isolation.
/// </para>
/// <para>
/// The connection string comes from <c>ADVIDEOSEARCH_TEST_DB</c> and the engine from
/// <c>ADVIDEOSEARCH_TEST_PROVIDER</c>, defaulting to SQL Server because that is the product's default. A
/// machine without the engine running fails the suite loudly rather than skipping it.
/// </para>
/// </remarks>
public static class AccountsDatabase
{
    private const string SharedDatabase = "advideosearch_test";

    private const string TemplateDatabase = "advideosearch_template";

    private static readonly Lock Gate = new();

    private static readonly Dictionary<string, string> Copies = new(StringComparer.Ordinal);

    private static string? _shared;

    /// <summary>Which engine this run is testing, so a factory can tell the host.</summary>
    public static AccountsProvider Provider => TestDatabases.Provider;

    /// <summary>The shared database, for the tests that do not configure the free plan.</summary>
    public static string ConnectionString
    {
        get
        {
            lock (Gate)
            {
                return _shared ??= Prepare();
            }
        }
    }

    /// <summary>
    /// A database of its own for one factory. A factory isolates the free plan it seeds, the plans an
    /// admin test creates and the accounts it registers, so each one gets a copy of the migrated
    /// database rather than sharing state with the test beside it.
    /// </summary>
    public static string New()
    {
        lock (Gate)
        {
            _shared ??= Prepare();

            var created = string.Create(CultureInfo.InvariantCulture, $"advideosearch_test_{Copies.Count + 1}");
            Copies[created] = created;

            if (Provider == AccountsProvider.Postgres)
            {
                TestDatabases.Copy(TemplateDatabase, created);
            }
            else
            {
                TestDatabases.Create(created);
                TestDatabases.Migrate(created);
            }

            return TestDatabases.For(created);
        }
    }

    /// <summary>
    /// Points a host at this run's database and engine. Every host the suite starts goes through here,
    /// so a test cannot end up on the default engine while holding the other engine's connection
    /// string, which is exactly the mistake a second provider invites.
    /// </summary>
    public static void ApplyTo(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder, string? database = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseSetting("ConnectionStrings:Accounts", database ?? ConnectionString);
        builder.UseSetting("Database:Provider", Provider.ToString());
    }

    /// <summary>Drops what a previous run left, migrates once, and prepares the shared database.</summary>
    private static string Prepare()
    {
        foreach (var stale in TestDatabases.StaleDatabases(SharedDatabase))
        {
            TestDatabases.Drop(stale);
        }

        foreach (var stale in TestDatabases.StaleDatabases(TemplateDatabase))
        {
            TestDatabases.Drop(stale);
        }

        if (Provider == AccountsProvider.Postgres)
        {
            TestDatabases.Create(TemplateDatabase);
            TestDatabases.Migrate(TemplateDatabase);

            // The template is never connected to again: Postgres refuses to copy a database a session
            // is attached to, and every copy comes from here.
            TestDatabases.ClearPools();
            TestDatabases.Copy(TemplateDatabase, SharedDatabase);
        }
        else
        {
            TestDatabases.Create(SharedDatabase);
            TestDatabases.Migrate(SharedDatabase);
        }

        return TestDatabases.For(SharedDatabase);
    }
}
