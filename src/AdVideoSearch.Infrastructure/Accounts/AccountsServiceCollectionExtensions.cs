using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Application.Billing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// Wires the account surface: the database context, Identity's user manager with this product's
/// password and lockout policy, and the ports the application layer talks to.
/// </summary>
public static class AccountsServiceCollectionExtensions
{
    /// <summary>How many failed passwords lock an account, and for how long.</summary>
    public const int MaxFailedAccessAttempts = 5;

    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    /// <summary>The shortest password the product accepts. Length does more than character classes.</summary>
    public const int MinimumPasswordLength = 12;

    public static IServiceCollection AddAccountsInfrastructure(
        this IServiceCollection services,
        string connectionString,
        AccountsProvider provider = AccountsProvider.SqlServer)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        // One setting, two engines. Each engine has its own context type, and that is what keeps its
        // migration set apart from the other one now that both sets live in this assembly. Everything
        // above this point asks for the shared type and gets the engine's own context behind it.
        if (provider == AccountsProvider.Postgres)
        {
            services.AddDbContext<PostgresAccountsDbContext>(options =>
                AccountsProviders.Configure(options, connectionString, provider));
            services.AddScoped<AccountsDbContext>(sp => sp.GetRequiredService<PostgresAccountsDbContext>());
        }
        else
        {
            services.AddDbContext<SqlServerAccountsDbContext>(options =>
                AccountsProviders.Configure(options, connectionString, provider));
            services.AddScoped<AccountsDbContext>(sp => sp.GetRequiredService<SqlServerAccountsDbContext>());
        }

        services
            .AddIdentityCore<AccountUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = MinimumPasswordLength;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredUniqueChars = 4;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = MaxFailedAccessAttempts;
                options.Lockout.DefaultLockoutTimeSpan = LockoutDuration;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AccountsDbContext>()
            .AddDefaultTokenProviders();

        services.AddScoped<IAccountStore, IdentityAccountStore>();
        services.AddScoped<IUsageLedger, EfUsageLedger>();
        services.AddScoped<ITermsRegister, EfTermsRegister>();
        services.AddSingleton<IAccountMailer, LoggingAccountMailer>();

        // The plan catalogue and the subscriptions built on it. The resolver is the only thing the
        // quota gate asks, so a plan change reaches enforcement without touching the gate.
        services.AddScoped<IPlanStore, EfPlanStore>();
        services.AddScoped<ISubscriptionStore, EfSubscriptionStore>();
        services.AddScoped<IPlanResolver, PlanResolver>();
        services.AddScoped<PlanService>();
        services.AddScoped<ISubscriptionChangeSink>(provider => provider.GetRequiredService<PlanService>());
        services.AddScoped<IAccountPlanStarter>(provider => provider.GetRequiredService<PlanService>());

        return services;
    }
}
