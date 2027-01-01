using System.Security.Claims;
using Dapper;
using Npgsql;
using StorageManager.Api.Auth;
using StorageManager.Api.Data;

namespace StorageManager.Api.Spaces;

public record Person
{
    public Guid UserId { get; init; }
    public string? DisplayName { get; init; }
    public string? AvatarUrl { get; init; }
    public string Role { get; init; } = "";
}

public record Invitation(string? Email, string? Role);
public record RoleChange(string? Role);

public static class MemberEndpoints
{
    public static void MapMembers(this IEndpointRouteBuilder app)
    {
        var members = app.MapGroup("/api/spaces/{space:guid}/members");

        members.MapGet("/", (Guid space, ClaimsPrincipal user, Database db, CancellationToken stop) =>
            db.AsUser(user.UserId(), async c =>
            {
                await c.Require(space, Role.Viewer);
                return await People(c, space);
            }, stop));

        members.MapPost("/", (Guid space, Invitation invitation, ClaimsPrincipal user, Database db,
            CancellationToken stop) => db.AsUser(user.UserId(), async c =>
        {
            await c.Require(space, Role.Owner);
            string email = Text.Required(invitation.Email, "email", 320);
            string role = Access.MemberRole(invitation.Role);
            string result = await c.QuerySingleAsync<string>("select app.share_space(@space, @email, @role)",
                new { space, email, role });
            return result switch
            {
                "shared" => await People(c, space),
                "yourself" => throw Refusal.Invalid("You already own this space"),
                _ => throw new Refusal(StatusCodes.Status422UnprocessableEntity, "Nobody has signed in with that email")
            };
        }, stop));

        members.MapPatch("/{member:guid}", (Guid space, Guid member, RoleChange change, ClaimsPrincipal user,
            Database db, CancellationToken stop) => db.AsUser(user.UserId(), async c =>
        {
            await c.Require(space, Role.Admin);
            if (member == user.UserId()) throw Refusal.Forbidden();
            int changed = await c.ExecuteAsync(
                "update space_members set role = @role where space_id = @space and user_id = @member",
                new { space, member, role = Access.MemberRole(change.Role) });
            return changed == 1 ? await People(c, space) : throw Refusal.NotFound();
        }, stop));

        members.MapDelete("/{member:guid}", (Guid space, Guid member, ClaimsPrincipal user, Database db,
            CancellationToken stop) => db.AsUser(user.UserId(), async c =>
        {
            await c.Require(space, Role.Admin);
            int removed = await c.ExecuteAsync(
                "delete from space_members where space_id = @space and user_id = @member", new { space, member });
            return removed == 1 ? Results.NoContent() : throw Refusal.NotFound();
        }, stop));
    }

    private static Task<IEnumerable<Person>> People(NpgsqlConnection db, Guid space) =>
        db.QueryAsync<Person>("select * from app.space_people(@space)", new { space });
}
