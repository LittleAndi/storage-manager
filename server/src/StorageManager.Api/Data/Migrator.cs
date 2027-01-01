using System.Reflection;
using Npgsql;

namespace StorageManager.Api.Data;

/// <summary>
/// Applies the SQL files in Data/Migrations in order, each once. Runs as the owner of the
/// database with "dotnet StorageManager.Api.dll migrate", before the API starts.
/// </summary>
public static class Migrator
{
    public static async Task RunAsync(string ownerConnection, string appConnection, ILogger log)
    {
        await using var db = NpgsqlDataSource.Create(ownerConnection);
        await using var connection = await db.OpenConnectionAsync();

        // Only one at a time, also when two pods start together
        await Execute(connection, "select pg_advisory_lock(7306851)");
        await Execute(connection, """
            create table if not exists public.schema_migrations (
              name text primary key, applied_at timestamptz not null default now())
            """);

        var assembly = typeof(Migrator).Assembly;
        const string folder = "StorageManager.Api.Data.Migrations.";
        foreach (string resource in assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(folder, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            string name = resource[folder.Length..];
            await using var transaction = await connection.BeginTransactionAsync();
            await using var record = new NpgsqlCommand(
                "insert into public.schema_migrations (name) values ($1) on conflict do nothing", connection, transaction)
            {
                Parameters = { new() { Value = name } }
            };
            if (await record.ExecuteNonQueryAsync() == 0) continue;
            await Execute(connection, await Read(assembly, resource));
            await transaction.CommitAsync();
            log.LogInformation("Applied {Migration}", name);
        }

        await CreateLogin(connection, new NpgsqlConnectionStringBuilder(appConnection));
    }

    /// <summary>Creates or updates the login that the API uses, from its own connection string.</summary>
    private static async Task CreateLogin(NpgsqlConnection connection, NpgsqlConnectionStringBuilder login)
    {
        if (string.IsNullOrEmpty(login.Username) || string.IsNullOrEmpty(login.Password))
        {
            throw new InvalidOperationException("ConnectionStrings:App must have a username and a password");
        }
        // The owner would not be limited by the access rules. format() quotes the values.
        await using var command = new NpgsqlCommand("""
            select case when $1 = current_user then null
              when exists (select 1 from pg_roles where rolname = $1)
                then format('alter role %I login nosuperuser nobypassrls nocreatedb nocreaterole password %L', $1, $2)
              else format('create role %I login password %L', $1, $2) end
            """, connection)
        {
            Parameters = { new() { Value = login.Username }, new() { Value = login.Password } }
        };
        if (await command.ExecuteScalarAsync() is not string sql)
        {
            throw new InvalidOperationException("The API must not use the owner of the database");
        }
        await Execute(connection, sql);
        await using var grant = new NpgsqlCommand("select format('grant storage_manager_app to %I', $1)", connection)
        {
            Parameters = { new() { Value = login.Username } }
        };
        await Execute(connection, (string)(await grant.ExecuteScalarAsync())!);
    }

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string> Read(Assembly assembly, string resource)
    {
        using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
        return await reader.ReadToEndAsync();
    }
}
