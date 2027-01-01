using Dapper;
using Npgsql;

namespace StorageManager.Api.Spaces;

/// <summary>A person's role in a space. A higher role can do everything a lower one can.</summary>
public enum Role
{
    Viewer = 1,
    Editor,
    Admin,
    Owner
}

public static class Access
{
    /// <summary>
    /// Requires at least this role. Someone who can't see the space gets "not found", so the
    /// answer doesn't tell that it exists.
    /// </summary>
    public static async Task<Role> Require(this NpgsqlConnection db, Guid space, Role needed)
    {
        string? name = await db.QuerySingleAsync<string?>("select app.space_role(@space)", new { space });
        if (name is null) throw Refusal.NotFound();
        var role = Enum.Parse<Role>(name, ignoreCase: true);
        return role >= needed ? role : throw Refusal.Forbidden();
    }

    /// <summary>The same for the space that a box is in. Returns the space.</summary>
    public static async Task<Guid> RequireForBox(this NpgsqlConnection db, Guid box, Role needed)
    {
        var space = await db.QuerySingleOrDefaultAsync<Guid?>("select space_id from boxes where id = @box", new { box })
            ?? throw Refusal.NotFound();
        await db.Require(space, needed);
        return space;
    }

    /// <summary>A role that a member can have. The owner is not a member.</summary>
    public static string MemberRole(string? role) => role is "viewer" or "editor" or "admin"
        ? role
        : throw Refusal.Invalid("role must be viewer, editor or admin");
}
