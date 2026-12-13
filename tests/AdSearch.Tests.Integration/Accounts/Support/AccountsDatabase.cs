using AdSearch.Infrastructure.Accounts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AdSearch.Tests.Integration.Accounts;

/// <summary>
/// The Postgres database the account tests run against (design 11.4: the integration suite runs
/// against a real database). It is created once per test run, from a connection string the machine
/// supplies, and dropped first so a failed run cannot leave state behind.
/// </summary>
/// <remarks>
/// The connection string comes from <c>ADSEARCH_TEST_DB</c>. The default is the development
/// database from docker-compose, which is where these tests are meant to run; a machine without
/// Postgres fails the suite loudly rather than skipping it.
/// </remarks>
public static class AccountsDatabase
{
    private const string DefaultAdmin = "Host=127.0.0.1;Port=5432;Database=postgres;Username=adsearch;Password=local-development-only";

    private const string TestDatabase = "adsearch_test";

    private static readonly Lock Gate = new();

    private static string? _connectionString;

    /// <summary>The connection string of the migrated test database.</summary>
    public static string ConnectionString
    {
        get
        {
            lock (Gate)
            {
                return _connectionString ??= Create();
            }
        }
    }

    private static string Create()
    {
        var admin = Environment.GetEnvironmentVariable("ADSEARCH_TEST_DB") ?? DefaultAdmin;
        var builder = new NpgsqlConnectionStringBuilder(admin) { Database = "postgres" };

        using (var connection = new NpgsqlConnection(builder.ConnectionString))
        {
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = $"DROP DATABASE IF EXISTS {TestDatabase} WITH (FORCE); CREATE DATABASE {TestDatabase};";
            command.ExecuteNonQuery();
        }

        builder.Database = TestDatabase;
        var connectionString = builder.ConnectionString;

        var options = new DbContextOptionsBuilder<AccountsDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        using var db = new AccountsDbContext(options);
        db.Database.Migrate();

        return connectionString;
    }
}
