using System.Globalization;
using AdSearch.Infrastructure.Accounts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AdSearch.Tests.Integration.Accounts;

/// <summary>
/// The Postgres database the account tests run against (design 11.4: the integration suite runs
/// against a real database).
/// </summary>
/// <remarks>
/// <para>
/// One database is migrated once per run and then copied. The copies matter because the free plan is
/// seeded from configuration when a host starts: a test that asks for different numbers needs its
/// own database, or the first host to start would decide the numbers for every test after it.
/// </para>
/// <para>
/// Copies are taken from a template no test ever connects to. Postgres will not copy a database that
/// has a session attached, so copying from the database the other tests use would block until that
/// session closed.
/// </para>
/// <para>
/// The connection string comes from <c>ADSEARCH_TEST_DB</c>. The default is the development
/// database from docker-compose, which is where these tests are meant to run; a machine without
/// Postgres fails the suite loudly rather than skipping it.
/// </para>
/// </remarks>
public static class AccountsDatabase
{
    private const string DefaultAdmin = "Host=127.0.0.1;Port=5432;Database=postgres;Username=adsearch;Password=local-development-only";

    private const string SharedDatabase = "adsearch_test";

    private const string TemplateDatabase = "adsearch_template";

    private static readonly Lock Gate = new();

    private static readonly Dictionary<string, string> Copies = new(StringComparer.Ordinal);

    /// <summary>How many connections one test's host may hold. The run creates a database per factory.</summary>
    private const int PoolSize = 6;

    private static string? _shared;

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
    /// A database of its own for one factory. A factory isolates the free plan it seeds, the plans
    /// an admin test creates and the accounts it registers, so each one gets a copy of the migrated
    /// template rather than sharing state with the test beside it.
    /// </summary>
    /// <remarks>
    /// The pool is small on purpose: a run creates one of these per factory and the server has to
    /// hold them all at once.
    /// </remarks>
    public static string New()
    {
        lock (Gate)
        {
            _shared ??= Prepare();

            var created = Copy(TemplateDatabase, string.Create(CultureInfo.InvariantCulture, $"adsearch_test_{Copies.Count + 1}"));
            Copies[created] = created;

            return created;
        }
    }

    /// <summary>Drops what a previous run left, migrates the template, and copies the shared database from it.</summary>
    private static string Prepare()
    {
        var admin = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ADSEARCH_TEST_DB") ?? DefaultAdmin) { Database = "postgres" };

        using (var connection = new NpgsqlConnection(admin.ConnectionString))
        {
            connection.Open();

            using var list = connection.CreateCommand();
            list.CommandText =
                "SELECT datname FROM pg_database WHERE datname IN ('adsearch_test', 'adsearch_template') OR datname LIKE 'adsearch\\_test\\_%'";
            var stale = new List<string>();

            using (var reader = list.ExecuteReader())
            {
                while (reader.Read())
                {
                    stale.Add(reader.GetString(0));
                }
            }

            foreach (var database in stale)
            {
                using var drop = connection.CreateCommand();
                drop.CommandText = $"DROP DATABASE IF EXISTS {database} WITH (FORCE);";
                drop.ExecuteNonQuery();
            }

            using var create = connection.CreateCommand();
            create.CommandText = $"CREATE DATABASE {TemplateDatabase};";
            create.ExecuteNonQuery();
        }

        var template = new NpgsqlConnectionStringBuilder(admin.ConnectionString) { Database = TemplateDatabase }.ConnectionString;

        var options = new DbContextOptionsBuilder<AccountsDbContext>()
            .UseNpgsql(template)
            .Options;

        using (var db = new AccountsDbContext(options))
        {
            db.Database.Migrate();
        }

        // The template is never connected to again: Postgres refuses to copy a database a session is
        // attached to, and every copy comes from here.
        NpgsqlConnection.ClearAllPools();

        return Copy(TemplateDatabase, SharedDatabase);
    }

    private static string Copy(string source, string name)
    {
        var admin = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ADSEARCH_TEST_DB") ?? DefaultAdmin) { Database = "postgres" };

        using (var connection = new NpgsqlConnection(admin.ConnectionString))
        {
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE {name} TEMPLATE {source};";
            command.ExecuteNonQuery();
        }

        return new NpgsqlConnectionStringBuilder(admin.ConnectionString) { Database = name, MaxPoolSize = PoolSize }.ConnectionString;
    }
}
