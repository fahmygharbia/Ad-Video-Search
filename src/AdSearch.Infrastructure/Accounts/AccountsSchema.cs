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
            await EnsureRoleAsync(roles, name).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Makes one role exist, and treats "it already exists" as success.
    /// </summary>
    /// <remarks>
    /// The check and the create are two statements, so two instances starting at the same moment can
    /// both find the role missing and both insert it. The database keeps one and refuses the other
    /// with a duplicate key on RoleNameIndex. That refusal is the outcome we wanted, so it is not a
    /// failure: the role exists afterwards, which is all this method promises. Anything that leaves
    /// the role missing is a failure and is raised.
    /// </remarks>
    private static async Task EnsureRoleAsync(RoleManager<IdentityRole<Guid>> roles, string name)
    {
        if (await roles.RoleExistsAsync(name).ConfigureAwait(false))
        {
            return;
        }

        var created = await roles.CreateAsync(new IdentityRole<Guid>(name)).ConfigureAwait(false);

        if (created.Succeeded || await roles.RoleExistsAsync(name).ConfigureAwait(false))
        {
            return;
        }

        throw new InvalidOperationException(
            $"The role '{name}' could not be created: {string.Join("; ", created.Errors.Select(error => error.Description))}");
    }
}
