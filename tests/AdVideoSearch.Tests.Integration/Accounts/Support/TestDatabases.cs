using System.Globalization;
using AdVideoSearch.Infrastructure.Accounts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AdVideoSearch.Tests.Integration.Accounts;

/// <summary>
/// The engine-specific half of the integration harness: creating, dropping and migrating databases
/// on whichever engine the run is pointed at.
/// </summary>
/// <remarks>
/// The suite runs on both engines, and this is the only place that knows how either one spells
/// "create a database" or "drop one that is still in use". Everything above it, including every
/// test, is the same code on both.
/// </remarks>
internal static class TestDatabases
{
    private const string DefaultPostgres =
        "Host=127.0.0.1;Port=5432;Database=postgres;Username=advideosearch;Password=local-development-only";

    private const string DefaultSqlServer =
        "Server=127.0.0.1,1433;Database=master;User Id=sa;Password=Local-dev-only-2026;TrustServerCertificate=True";

    /// <summary>Which engine this run is testing. SQL Server is the product's default, so it is the default here.</summary>
    internal static AccountsProvider Provider { get; } =
        AccountsProviders.Parse(Environment.GetEnvironmentVariable("ADVIDEOSEARCH_TEST_PROVIDER") ?? "SqlServer");

    /// <summary>The maintenance connection: the database a server always has, and no test data.</summary>
    internal static string AdminConnectionString()
    {
        var configured = Environment.GetEnvironmentVariable("ADVIDEOSEARCH_TEST_DB");

        if (Provider == AccountsProvider.Postgres)
        {
            return new NpgsqlConnectionStringBuilder(configured ?? DefaultPostgres) { Database = "postgres" }.ConnectionString;
        }

        return new SqlConnectionStringBuilder(configured ?? DefaultSqlServer) { InitialCatalog = "master" }.ConnectionString;
    }

    /// <summary>A connection string for one named database, with a pool small enough to hold many at once.</summary>
    internal static string For(string database, int poolSize = 6) =>
        Provider == AccountsProvider.Postgres
            ? new NpgsqlConnectionStringBuilder(AdminConnectionString()) { Database = database, MaxPoolSize = poolSize }.ConnectionString
            : new SqlConnectionStringBuilder(AdminConnectionString()) { InitialCatalog = database, MaxPoolSize = poolSize }.ConnectionString;

    internal static void Execute(string connectionString, string sql)
    {
        if (Provider == AccountsProvider.Postgres)
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
            return;
        }

        using var sqlConnection = new SqlConnection(connectionString);
        sqlConnection.Open();
        using var sqlCommand = sqlConnection.CreateCommand();
        sqlCommand.CommandText = sql;
        sqlCommand.ExecuteNonQuery();
    }

    internal static string[] Query(string connectionString, string sql)
    {
        var values = new List<string>();

        if (Provider == AccountsProvider.Postgres)
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                values.Add(reader.GetString(0));
            }

            return [.. values];
        }

        using var sqlConnection = new SqlConnection(connectionString);
        sqlConnection.Open();
        using var sqlCommand = sqlConnection.CreateCommand();
        sqlCommand.CommandText = sql;
        using var sqlReader = sqlCommand.ExecuteReader();
        while (sqlReader.Read())
        {
            values.Add(sqlReader.GetString(0));
        }

        return [.. values];
    }

    /// <summary>Every database a previous run may have left behind, by prefix.</summary>
    internal static string[] StaleDatabases(string prefix) =>
        Provider == AccountsProvider.Postgres
            ? Query(AdminConnectionString(), string.Create(
                CultureInfo.InvariantCulture,
                $"SELECT datname FROM pg_database WHERE datname = '{prefix}' OR datname LIKE '{prefix}\\_%'"))
            : Query(AdminConnectionString(), string.Create(
                CultureInfo.InvariantCulture,
                $"SELECT name FROM sys.databases WHERE name = '{prefix}' OR name LIKE '{prefix}\\_%'"));

    /// <summary>Drops a database even while a pooled connection still points at it.</summary>
    internal static void Drop(string database)
    {
        var admin = AdminConnectionString();

        if (Provider == AccountsProvider.Postgres)
        {
            Execute(admin, $"DROP DATABASE IF EXISTS {database} WITH (FORCE);");
            return;
        }

        // SQL Server will not drop a database that any session is using, and the pooled connections
        // from a finished test are exactly that.
        Execute(admin, $"""
                        IF DB_ID('{database}') IS NOT NULL
                        BEGIN
                            ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                            DROP DATABASE [{database}];
                        END
                        """);
    }

    internal static void Create(string database)
    {
        if (Provider == AccountsProvider.Postgres)
        {
            Execute(AdminConnectionString(), $"CREATE DATABASE {database};");
            return;
        }

        Execute(AdminConnectionString(), $"CREATE DATABASE [{database}];");
    }

    /// <summary>
    /// A copy of an existing database. Postgres copies a template in one statement; SQL Server has no
    /// such statement, so its copy is created empty and migrated, which costs a migration and buys
    /// the same isolation.
    /// </summary>
    internal static void Copy(string source, string database)
    {
        if (Provider == AccountsProvider.Postgres)
        {
            Execute(AdminConnectionString(), $"CREATE DATABASE {database} TEMPLATE {source};");
            return;
        }

        Create(database);
        Migrate(database);
    }

    /// <summary>Brings one database up to the schema this engine's migrations describe.</summary>
    internal static void Migrate(string database)
    {
        using var db = new AccountsDbContext(AccountsProviders.OptionsFor(For(database), Provider));
        db.Database.Migrate();
    }

    /// <summary>Closes pooled connections so a Postgres template can be copied.</summary>
    internal static void ClearPools()
    {
        if (Provider == AccountsProvider.Postgres)
        {
            NpgsqlConnection.ClearAllPools();
        }
        else
        {
            SqlConnection.ClearAllPools();
        }
    }
}
