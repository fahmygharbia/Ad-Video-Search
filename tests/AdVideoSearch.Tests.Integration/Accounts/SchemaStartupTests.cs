using AdVideoSearch.Api;
using AdVideoSearch.Infrastructure.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AdVideoSearch.Tests.Integration.Accounts;

/// <summary>
/// Starting the schema up more than once at the same moment has to work. The design puts two app
/// containers behind one database, and this suite starts several hosts at once, so the initialiser
/// is a concurrent code path rather than a theoretical one.
/// </summary>
/// <remarks>
/// It used to check whether a role existed and then create it. Two callers both find it missing and
/// both insert it, and the loser gets a duplicate key on the role name index. CI caught that on the
/// first push; this test is what keeps it caught, on a database of its own so the race is not left to
/// timing on the shared one. It runs on both engines, and the duplicate-key behaviour it depends on
/// is the one thing here that differs: both refuse the second insert, and both are treated the same.
/// </remarks>
public sealed class SchemaStartupTests
{
    private const string RaceDatabase = "advideosearch_test_schema_race";

    private static readonly string[] ExpectedRoles = [AccountRoles.Administrator, AccountRoles.Member];

    [Fact]
    public async Task Eight_initialisers_starting_at_once_all_succeed_and_leave_exactly_two_roles()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        TestDatabases.Drop(RaceDatabase);
        TestDatabases.Create(RaceDatabase);
        TestDatabases.Migrate(RaceDatabase);

        var connection = TestDatabases.For(RaceDatabase);

        try
        {
            await using var provider = BuildProvider(connection);

            // Seed once, so the only thing the concurrent run can race on is the roles.
            await AccountsSchema.InitializeAsync(provider, cancellationToken);
            TestDatabases.Execute(connection, "DELETE FROM roles;");

            var starters = Enumerable.Range(0, 8)
                .Select(_ => Task.Run(() => AccountsSchema.InitializeAsync(provider, cancellationToken), cancellationToken))
                .ToArray();

            await Task.WhenAll(starters);

            Assert.Equal(ExpectedRoles, RoleNames(connection));
        }
        finally
        {
            TestDatabases.ClearPools();
            TestDatabases.Drop(RaceDatabase);
        }
    }

    private static ServiceProvider BuildProvider(string connectionString)
    {
        var services = new ServiceCollection();

        services.AddLogging();

        // The shipped registration, not a hand-built one: the initialiser seeds the plan catalogue and
        // backfills subscriptions as well as the roles, so a provider that only knew about Identity
        // would fail on the first service it could not resolve.
        services.AddAccountsInfrastructure(connectionString, TestDatabases.Provider);
        services.AddSingleton(new PlanOptions().ToSeed());

        return services.BuildServiceProvider();
    }

    private static string[] RoleNames(string connectionString) =>
        TestDatabases.Provider == AccountsProvider.Postgres
            ? TestDatabases.Query(connectionString, "SELECT \"Name\" FROM roles ORDER BY \"Name\";")
            : TestDatabases.Query(connectionString, "SELECT [Name] FROM roles ORDER BY [Name];");
}
