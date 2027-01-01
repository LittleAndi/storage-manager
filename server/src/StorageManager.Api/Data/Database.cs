using Npgsql;

namespace StorageManager.Api.Data;

/// <summary>
/// Opens transactions for a user. The access rules in the database read app.user_id, so a
/// query outside of these sees no rows.
/// </summary>
public class Database(NpgsqlDataSource source)
{
    public async Task<T> AsUser<T>(Guid userId, Func<NpgsqlConnection, Task<T>> work, CancellationToken stop = default)
    {
        await using var connection = await source.OpenConnectionAsync(stop);
        await using var transaction = await connection.BeginTransactionAsync(stop);
        // "true" limits the setting to this transaction, so it can't follow a pooled connection
        await using (var set = new NpgsqlCommand("select set_config('app.user_id', $1, true)", connection)
        {
            Parameters = { new() { Value = userId.ToString() } }
        })
        {
            await set.ExecuteNonQueryAsync(stop);
        }
        var result = await work(connection);
        await transaction.CommitAsync(stop);
        return result;
    }

    /// <summary>For the functions that don't act for a signed-in user, such as signing in.</summary>
    public async Task<T> AsSystem<T>(Func<NpgsqlConnection, Task<T>> work, CancellationToken stop = default)
    {
        await using var connection = await source.OpenConnectionAsync(stop);
        return await work(connection);
    }
}
