using AdSearch.Application.Billing;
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
/// Brings the schema up, makes sure the two roles exist, and makes sure the plan catalogue has its
/// free plan and every account has a subscription. It runs once at startup, before the first
/// request, so a missing table or a missing fallback plan is a failed deploy rather than a failed
/// search.
/// </summary>
public static class AccountsSchema
{
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        await db.Database.MigrateAsync(ct).ConfigureAwait(false);

        foreach (var name in AccountRoles.All)
        {
            await EnsureRoleAsync(services, name).ConfigureAwait(false);
        }

        // The free plan is the fallback every account resolves to, so it has to exist before the
        // first request can be priced. Its numbers are the ones this product shipped with, read
        // from configuration once; after this the row is the truth.
        var seed = scope.ServiceProvider.GetRequiredService<FreePlanSeed>();
        var plans = scope.ServiceProvider.GetRequiredService<IPlanStore>();
        var free = await plans.EnsureSeedAsync(seed, ct).ConfigureAwait(false);

        // A database that predates plans has accounts with no subscription. They get the free plan,
        // which is exactly where they were before, rather than a refusal.
        var subscriptions = scope.ServiceProvider.GetRequiredService<ISubscriptionStore>();
        await subscriptions.BackfillAsync(free.Id, DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Makes one role exist, and treats "it exists now" as success however that came about.
    /// </summary>
    /// <remarks>
    /// Two instances can start at the same moment. Both find the role missing, both insert it, and
    /// the database keeps one and refuses the other with a duplicate key on RoleNameIndex. That
    /// refusal is the state we were asking for, so it is not a failure. It arrives as an exception
    /// rather than a result: <see cref="RoleManager{TUser}.CreateAsync"/> does not catch the store's
    /// save. The decision is therefore made after the attempt, by asking the database whether the
    /// role is there, and the original refusal is only reported when it is not.
    /// </remarks>
    private static async Task EnsureRoleAsync(IServiceProvider services, string name)
    {
        if (await RoleExistsAsync(services, name).ConfigureAwait(false))
        {
            return;
        }

        string? refusal = null;

        try
        {
            // A scope of its own, so a refused insert cannot leave a context behind for the check below.
            await using var scope = services.CreateAsyncScope();

            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            var created = await roles.CreateAsync(new IdentityRole<Guid>(name)).ConfigureAwait(false);

            if (created.Succeeded)
            {
                return;
            }

            refusal = string.Join("; ", created.Errors.Select(error => error.Description));
        }
        catch (DbUpdateException refused)
        {
            refusal = refused.InnerException?.Message ?? refused.Message;
        }

        if (await RoleExistsAsync(services, name).ConfigureAwait(false))
        {
            return;
        }

        throw new InvalidOperationException($"The role '{name}' could not be created: {refusal}");
    }

    private static async Task<bool> RoleExistsAsync(IServiceProvider services, string name)
    {
        await using var scope = services.CreateAsyncScope();

        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        return await roles.RoleExistsAsync(name).ConfigureAwait(false);
    }
}
