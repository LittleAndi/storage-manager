using System.Security.Claims;
using Dapper;
using Npgsql;
using StorageManager.Api.Auth;
using StorageManager.Api.Data;
using StorageManager.Api.Images;

namespace StorageManager.Api.Spaces;

public record SpaceView
{
    public Guid Id { get; init; }
    public string Name { get; init; } = "";
    public string? Location { get; init; }
    public Guid OwnerId { get; init; }
    /// <summary>The owner's name.</summary>
    public string? Owner { get; init; }
    /// <summary>The caller's own role.</summary>
    public string Role { get; init; } = "";
    public int BoxCount { get; init; }
    public int MemberCount { get; init; }
    /// <summary>The first one is the main image.</summary>
    public Guid[] ImageIds { get; init; } = [];
    public DateTime CreatedAt { get; init; }
    public DateTime ModifiedAt { get; init; }
}

public record NewSpace(string? Name, string? Location, Guid[]? ImageIds);
public record SpaceChange(Optional<string?> Name, Optional<string?> Location, Optional<Guid[]?> ImageIds);
public record NewOwner(Guid UserId);

public static class SpaceEndpoints
{
    private const string Select = """
        select s.id, s.name, s.location, s.owner_id, s.created_at, s.modified_at,
          (select p.display_name from app.space_people(s.id) p where p.role = 'owner') as owner,
          app.space_role(s.id) as role,
          (select count(*)::int from boxes b where b.space_id = s.id) as box_count,
          (select count(*)::int from space_members m where m.space_id = s.id) as member_count,
          array(select i.id from images i where i.space_id = s.id order by i.position, i.created_at) as image_ids
        from spaces s
        """;

    public static void MapSpaces(this IEndpointRouteBuilder app)
    {
        var spaces = app.MapGroup("/api/spaces");

        spaces.MapGet("/", (ClaimsPrincipal user, Database db, CancellationToken stop) =>
            db.AsUser(user.UserId(), c => c.QueryAsync<SpaceView>($"{Select} order by s.created_at, s.id"), stop));

        spaces.MapGet("/{id:guid}", (Guid id, ClaimsPrincipal user, Database db, CancellationToken stop) =>
            db.AsUser(user.UserId(), c => Get(c, id), stop));

        spaces.MapPost("/", async (NewSpace space, ClaimsPrincipal user, Database db, CancellationToken stop) =>
        {
            string name = Text.Required(space.Name, "name");
            string? location = Text.Limited(space.Location, "location");
            var created = await db.AsUser(user.UserId(), async c =>
            {
                var id = await c.QuerySingleAsync<Guid>(
                    "insert into spaces (name, location, owner_id) values (@name, @location, @owner) returning id",
                    new { name, location, owner = user.UserId() });
                await ImageLinks.Set(c, ImageLinks.Parent.Space, id, space.ImageIds);
                return await Get(c, id);
            }, stop);
            return Results.Created($"/api/spaces/{created.Id}", created);
        });

        spaces.MapPatch("/{id:guid}", async (Guid id, SpaceChange change, ClaimsPrincipal user, Database db,
            ImageStore files, CancellationToken stop) =>
        {
            var (space, removed) = await db.AsUser(user.UserId(), async c =>
            {
                await c.Require(id, Role.Editor);
                await c.ExecuteAsync("""
                    update spaces set
                      name = case when @setName then @name else name end,
                      location = case when @setLocation then @location else location end
                    where id = @id
                    """, new
                {
                    id,
                    setName = change.Name.IsSet,
                    name = change.Name.IsSet ? Text.Required(change.Name.Value, "name") : null,
                    setLocation = change.Location.IsSet,
                    location = Text.Limited(change.Location.Value, "location")
                });
                Guid[] removed = change.ImageIds.IsSet
                    ? await ImageLinks.Set(c, ImageLinks.Parent.Space, id, change.ImageIds.Value) : [];
                return (await Get(c, id), removed);
            }, stop);
            files.Delete(removed);
            return space;
        });

        spaces.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, Database db, ImageStore files,
            CancellationToken stop) =>
        {
            var images = await db.AsUser(user.UserId(), async c =>
            {
                await c.Require(id, Role.Admin);
                var images = await c.QueryAsync<Guid>("""
                    select id from images
                    where space_id = @id or box_id in (select b.id from boxes b where b.space_id = @id)
                    """, new { id });
                await c.ExecuteAsync("delete from spaces where id = @id", new { id });
                return images;
            }, stop);
            files.Delete(images);
            return Results.NoContent();
        });

        // Its own action, so that an ordinary update can never change who owns a space
        spaces.MapPut("/{id:guid}/owner", (Guid id, NewOwner owner, ClaimsPrincipal user, Database db,
            CancellationToken stop) => db.AsUser(user.UserId(), async c =>
        {
            await c.Require(id, Role.Owner);
            bool done = await c.QuerySingleAsync<bool>("select app.transfer_space(@id, @userId)", new { id, owner.UserId });
            return done ? await Get(c, id) : throw Refusal.Invalid("The new owner must already be a member");
        }, stop));
    }

    private static async Task<SpaceView> Get(NpgsqlConnection db, Guid id) =>
        await db.QuerySingleOrDefaultAsync<SpaceView>($"{Select} where s.id = @id", new { id }) ?? throw Refusal.NotFound();
}
