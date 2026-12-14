using AdSearch.Infrastructure.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AdSearch.Infrastructure.Migrations.SqlServer;

/// <summary>
/// How <c>dotnet ef</c> builds a context for this engine's migrations without starting the web host.
/// The connection string comes from <c>ADSEARCH_DB</c>; the design-time tools never need a live
/// database to write a migration, only to apply one.
/// </summary>
public sealed class AccountsDbContextSqlServerFactory : IDesignTimeDbContextFactory<AccountsDbContext>
{
    public AccountsDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ADSEARCH_DB");

        if (string.IsNullOrWhiteSpace(connection))
        {
            throw new InvalidOperationException(
                "Set ADSEARCH_DB to a SqlServer connection string before running the design-time tools.");
        }

        var options = AccountsProviders.OptionsFor(connection, AccountsProvider.SqlServer);

        return new AccountsDbContext(options);
    }
}
