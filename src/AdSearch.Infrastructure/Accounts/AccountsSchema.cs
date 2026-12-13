using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Identity;

namespace AdSearch.Infrastructure.Accounts;

/// <summary>
/// The design-time context, so <c>dotnet ef migrations</c> can build a migration without starting
/// the web host. The connection string comes from the environment: no credential is stored in the
/// repository.
/// </summary>
public sealed class AccountsDbContextFactory : IDesignTimeDbContextFactory<AccountsDbContext>
{
    public const string ConnectionVariable = "ADSEARCH_DB";

    public AccountsDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable(ConnectionVariable);

        if (string.IsNullOrWhiteSpace(connection))
        {
            throw new InvalidOperationException(
                $"Set {ConnectionVariable} to a Postgres connection string before running the design-time tools.");
        }

        var options = new DbContextOptionsBuilder<AccountsDbContext>()
            .UseNpgsql(connection)
            .Options;

        return new AccountsDbContext(options);
    }
}

/// <summary>
/// Brings the schema up and makes sure the two roles exist. It runs once at startup, before the
/// first request, so a missing table is a failed deploy rather than a failed search.
/// </summary>
public static class AccountsSchema
{
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        await db.Database.MigrateAsync(ct).ConfigureAwait(false);

        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        foreach (var name in AccountRoles.All)
        {
            if (!await roles.RoleExistsAsync(name).ConfigureAwait(false))
            {
                await roles.CreateAsync(new IdentityRole<Guid>(name)).ConfigureAwait(false);
            }
        }
    }
}
