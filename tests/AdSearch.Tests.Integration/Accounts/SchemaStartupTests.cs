using AdSearch.Api;
using AdSearch.Infrastructure.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace AdSearch.Tests.Integration.Accounts;

/// <summary>
/// Starting the schema up more than once at the same moment has to work. The design puts two app
/// containers behind one database, and this suite starts several hosts at once, so the initialiser
/// is a concurrent code path rather than a theoretical one.
/// </summary>
/// <remarks>
/// It used to check whether a role existed and then create it. Two callers both find it missing and
/// both insert it, and the loser gets a duplicate key on RoleNameIndex. CI caught that on the first
/// push; this test is what keeps it caught, on a database of its own so the race is not left to
/// timing on the shared one.
/// </remarks>
public sealed class SchemaStartupTests
{
    private const string RaceDatabase = "adsearch_test_schema_race";

    private const string DefaultAdmin =
        "Host=127.0.0.1;Port=5432;Database=postgres;Username=adsearch;Password=local-development-only";

    private static readonly string[] ExpectedRoles = [AccountRoles.Administrator, AccountRoles.Member];

    [Fact]
    public async Task Eight_initialisers_starting_at_once_all_succeed_and_leave_exactly_two_roles()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var admin = new NpgsqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("ADSEARCH_TEST_DB") ?? DefaultAdmin)
        { Database = "postgres" };

        await RecreateAsync(admin.ConnectionString, cancellationToken);

        try
        {
            var target = new NpgsqlConnectionStringBuilder(admin.ConnectionString) { Database = RaceDatabase };

            await using var provider = BuildProvider(target.ConnectionString);

            // Migrate and seed once, so the only thing the concurrent run can race on is the roles.
            await AccountsSchema.InitializeAsync(provider, cancellationToken);
            await ExecuteAsync(target.ConnectionString, "DELETE FROM roles;", cancellationToken);

            var starters = Enumerable.Range(0, 8)
                .Select(_ => Task.Run(() => AccountsSchema.InitializeAsync(provider, cancellationToken), cancellationToken))
                .ToArray();

            await Task.WhenAll(starters);

            Assert.Equal(ExpectedRoles, await RoleNamesAsync(target.ConnectionString, cancellationToken));
        }
        finally
        {
            await ExecuteAsync(
                admin.ConnectionString,
                $"DROP DATABASE IF EXISTS {RaceDatabase} WITH (FORCE);",
                CancellationToken.None);
        }
    }

    private static ServiceProvider BuildProvider(string connectionString)
    {
        var services = new ServiceCollection();

        services.AddLogging();

        // The shipped registration, not a hand-built one: the initialiser now seeds the plan catalogue
        // and backfills subscriptions as well as the roles, so a provider that only knows about
        // Identity would fail on the first service it cannot resolve.
        services.AddAccountsInfrastructure(connectionString);
        services.AddSingleton(new PlanOptions().ToSeed());

        return services.BuildServiceProvider();
    }

    private static async Task RecreateAsync(string adminConnectionString, CancellationToken cancellationToken) =>
        await ExecuteAsync(
            adminConnectionString,
            $"DROP DATABASE IF EXISTS {RaceDatabase} WITH (FORCE); CREATE DATABASE {RaceDatabase};",
            cancellationToken);

    private static async Task<string[]> RoleNamesAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT \"Name\" FROM roles ORDER BY \"Name\";";

        var names = new List<string>();

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            names.Add(reader.GetString(0));
        }

        return [.. names];
    }

    private static async Task ExecuteAsync(string connectionString, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
