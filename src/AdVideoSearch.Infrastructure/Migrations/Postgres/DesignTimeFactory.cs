using AdVideoSearch.Infrastructure.Accounts;
using Microsoft.EntityFrameworkCore.Design;

namespace AdVideoSearch.Infrastructure.Migrations.Postgres;

/// <summary>
/// How <c>dotnet ef</c> builds the Postgres context without starting the web host. The connection
/// string comes from <c>ADVIDEOSEARCH_DB</c>; the design-time tools never need a live database to
/// write a migration, only to apply one.
/// </summary>
public sealed class PostgresAccountsDbContextFactory : IDesignTimeDbContextFactory<PostgresAccountsDbContext>
{
    public PostgresAccountsDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ADVIDEOSEARCH_DB");

        if (string.IsNullOrWhiteSpace(connection))
        {
            throw new InvalidOperationException(
                "Set ADVIDEOSEARCH_DB to a Postgres connection string before running the design-time tools.");
        }

        return new PostgresAccountsDbContext(
            AccountsProviders.OptionsFor<PostgresAccountsDbContext>(connection, AccountsProvider.Postgres));
    }
}
