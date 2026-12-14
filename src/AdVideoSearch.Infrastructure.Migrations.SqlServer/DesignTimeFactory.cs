using AdVideoSearch.Infrastructure.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AdVideoSearch.Infrastructure.Migrations.SqlServer;

/// <summary>
/// How <c>dotnet ef</c> builds a context for this engine's migrations without starting the web host.
/// The connection string comes from <c>ADVIDEOSEARCH_DB</c>; the design-time tools never need a live
/// database to write a migration, only to apply one.
/// </summary>
public sealed class AccountsDbContextSqlServerFactory : IDesignTimeDbContextFactory<AccountsDbContext>
{
    public AccountsDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ADVIDEOSEARCH_DB");

        if (string.IsNullOrWhiteSpace(connection))
        {
            throw new InvalidOperationException(
                "Set ADVIDEOSEARCH_DB to a SqlServer connection string before running the design-time tools.");
        }

        var options = AccountsProviders.OptionsFor(connection, AccountsProvider.SqlServer);

        return new AccountsDbContext(options);
    }
}
