using Dapper;
using Npgsql;

namespace StorageManager.Api.Images;

/// <summary>Which images a space or box has, and in what order.</summary>
public static class ImageLinks
{
    public enum Parent { Space, Box }

    private const int MaxImages = 50;

    /// <summary>
    /// Makes these the images of the space or box. New ones must be the caller's own uploads
    /// that aren't used anywhere. Returns the ones that were removed, whose files should be
    /// deleted after the transaction. The caller must have checked that the user can edit.
    /// </summary>
    public static async Task<Guid[]> Set(NpgsqlConnection db, Parent parent, Guid id, Guid[]? images)
    {
        Guid[] wanted = [.. (images ?? []).Distinct()];
        if (wanted.Length > MaxImages) throw Refusal.Invalid($"At most {MaxImages} images");
        string column = parent == Parent.Space ? "space_id" : "box_id";

        var current = (await db.QueryAsync<Guid>($"select id from images where {column} = @id", new { id })).ToHashSet();
        Guid[] added = [.. wanted.Where(i => !current.Contains(i))];
        Guid[] removed = [.. current.Except(wanted)];

        if (added.Length > 0)
        {
            int linked = await db.ExecuteAsync(
                $"update images set {column} = @id where id = any (@added) and space_id is null and box_id is null",
                new { id, added });
            // The same answer whether the image belongs to someone else or doesn't exist
            if (linked != added.Length) throw Refusal.Invalid("An image doesn't exist or is already used");
        }
        if (removed.Length > 0) await db.ExecuteAsync("delete from images where id = any (@removed)", new { removed });
        await db.ExecuteAsync("""
            update images i set position = w.position
            from unnest(@wanted) with ordinality as w (id, position) where i.id = w.id and i.position <> w.position
            """, new { wanted });
        return removed;
    }
}
