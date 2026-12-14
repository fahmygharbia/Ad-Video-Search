using Microsoft.EntityFrameworkCore;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// Which database engine the account surface runs on. SQL Server is the product's default; Postgres
/// stays supported and selectable, because the two paths are meant to be equals rather than one being
/// a leftover.
/// </summary>
public enum AccountsProvider
{
    /// <summary>Microsoft SQL Server, including LocalDB on a developer's machine.</summary>
    SqlServer,

    /// <summary>PostgreSQL.</summary>
    Postgres,
}

/// <summary>Reads the provider out of configuration, and out of a live context.</summary>
public static class AccountsProviders
{
    /// <summary>The configuration key that chooses the engine, under the <c>Database</c> section.</summary>
    public const string ProviderSetting = "Database:Provider";

    public static AccountsProvider Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return AccountsProvider.SqlServer;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "sqlserver" or "mssql" or "localdb" => AccountsProvider.SqlServer,
            "postgres" or "postgresql" or "npgsql" => AccountsProvider.Postgres,
            _ => throw new InvalidOperationException(
                $"{ProviderSetting} is '{value}'. Use SqlServer or Postgres."),
        };
    }

    /// <summary>
    /// Which engine a live context is talking to. The connection itself is the authority here, so a
    /// context built by a test or a tool is never asked to agree with a setting.
    /// </summary>
    public static AccountsProvider FromDatabase(string? providerName) =>
        providerName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true
            ? AccountsProvider.Postgres
            : AccountsProvider.SqlServer;

    /// <summary>
    /// The assembly holding the migrations. Both sets live in this one, in a folder per engine, and
    /// each set is bound to that engine's own context type, so EF reads only the set it can apply.
    /// </summary>
    public static string MigrationsAssembly() => typeof(AccountsDbContext).Assembly.GetName().Name!;

    /// <summary>
    /// The one place that knows how to configure the account context for an engine. The host, the
    /// design-time factories and the test harness all come through here, so a provider change cannot
    /// reach one of them and miss another.
    /// </summary>
    public static void Configure(
        Microsoft.EntityFrameworkCore.DbContextOptionsBuilder builder,
        string connectionString,
        AccountsProvider provider)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var migrations = MigrationsAssembly();

        if (provider == AccountsProvider.Postgres)
        {
            builder.UseNpgsql(connectionString, npgsql => npgsql
                .EnableRetryOnFailure(3)
                .MigrationsAssembly(migrations));
        }
        else
        {
            builder.UseSqlServer(connectionString, sql => sql
                .EnableRetryOnFailure(3)
                .MigrationsAssembly(migrations));
        }
    }

    /// <summary>Options for one engine's context, built outside the host: tests, tools, one-off work.</summary>
    public static Microsoft.EntityFrameworkCore.DbContextOptions<TContext> OptionsFor<TContext>(
        string connectionString,
        AccountsProvider provider)
        where TContext : AccountsDbContext
    {
        var builder = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<TContext>();
        Configure(builder, connectionString, provider);
        return builder.Options;
    }

    /// <summary>
    /// A context for one engine, built outside the host. The type is the engine's own, because that
    /// is what binds the migration set: EF reads the set that targets the context it was given.
    /// </summary>
    public static AccountsDbContext Create(string connectionString, AccountsProvider provider) =>
        provider == AccountsProvider.Postgres
            ? new PostgresAccountsDbContext(OptionsFor<PostgresAccountsDbContext>(connectionString, provider))
            : new SqlServerAccountsDbContext(OptionsFor<SqlServerAccountsDbContext>(connectionString, provider));
}
