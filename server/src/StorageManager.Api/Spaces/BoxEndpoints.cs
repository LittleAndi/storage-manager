using System.Security.Claims;
using Dapper;
using Npgsql;
using StorageManager.Api.Auth;
using StorageManager.Api.Data;
using StorageManager.Api.Images;

namespace StorageManager.Api.Spaces;

public record BoxView
{
    public Guid Id { get; init; }
    public Guid SpaceId { get; init; }
    public string Name { get; init; } = "";
    public string? Location { get; init; }
    public string? Content { get; init; }
    /// <summary>The first one is the main image.</summary>
    public Guid[] ImageIds { get; init; } = [];
    public DateTime CreatedAt { get; init; }
    public DateTime ModifiedAt { get; init; }
}

public record NewBox(string? Name, string? Location, string? Content, Guid[]? ImageIds);
public record BoxChange(Optional<string?> Name, Optional<string?> Location, Optional<string?> Content,
    Optional<Guid[]?> ImageIds);

public static class BoxEndpoints
{
    private const int MaxContent = 20_000;

    private const string Select = """
        select b.id, b.space_id, b.name, b.location, b.content, b.created_at, b.modified_at,
          array(select i.id from images i where i.box_id = b.id order by i.position, i.created_at) as image_ids
        from boxes b
        """;

    public static void MapBoxes(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/spaces/{space:guid}/boxes", (Guid space, ClaimsPrincipal user, Database db,
            CancellationToken stop) => db.AsUser(user.UserId(), async c =>
        {
            await c.Require(space, Role.Viewer);
            return await c.QueryAsync<BoxView>($"{Select} where b.space_id = @space order by b.created_at, b.id", new { space });
        }, stop));

        app.MapPost("/api/spaces/{space:guid}/boxes", async (Guid space, NewBox box, ClaimsPrincipal user, Database db,
            CancellationToken stop) =>
        {
            var created = await db.AsUser(user.UserId(), async c =>
            {
                await c.Require(space, Role.Editor);
                var id = await c.QuerySingleAsync<Guid>("""
                    insert into boxes (name, space_id, location, content)
                    values (@name, @space, @location, @content) returning id
                    """, new
                {
                    name = Text.Required(box.Name, "name"),
                    space,
                    location = Text.Limited(box.Location, "location"),
                    content = Text.Limited(box.Content, "content", MaxContent)
                });
                await ImageLinks.Set(c, ImageLinks.Parent.Box, id, box.ImageIds);
                return await Get(c, id);
            }, stop);
            return Results.Created($"/api/boxes/{created.Id}", created);
        });

        var boxes = app.MapGroup("/api/boxes/{id:guid}");

        boxes.MapGet("/", (Guid id, ClaimsPrincipal user, Database db, CancellationToken stop) =>
            db.AsUser(user.UserId(), c => Get(c, id), stop));

        boxes.MapPatch("/", async (Guid id, BoxChange change, ClaimsPrincipal user, Database db, ImageStore files,
            CancellationToken stop) =>
        {
            var (box, removed) = await db.AsUser(user.UserId(), async c =>
            {
                await c.RequireForBox(id, Role.Editor);
                await c.ExecuteAsync("""
                    update boxes set
                      name = case when @setName then @name else name end,
                      location = case when @setLocation then @location else location end,
                      content = case when @setContent then @content else content end
                    where id = @id
                    """, new
                {
                    id,
                    setName = change.Name.IsSet,
                    name = change.Name.IsSet ? Text.Required(change.Name.Value, "name") : null,
                    setLocation = change.Location.IsSet,
                    location = Text.Limited(change.Location.Value, "location"),
                    setContent = change.Content.IsSet,
                    content = Text.Limited(change.Content.Value, "content", MaxContent)
                });
                Guid[] removed = change.ImageIds.IsSet
                    ? await ImageLinks.Set(c, ImageLinks.Parent.Box, id, change.ImageIds.Value) : [];
                return (await Get(c, id), removed);
            }, stop);
            files.Delete(removed);
            return box;
        });

        boxes.MapDelete("/", async (Guid id, ClaimsPrincipal user, Database db, ImageStore files, CancellationToken stop) =>
        {
            var images = await db.AsUser(user.UserId(), async c =>
            {
                await c.RequireForBox(id, Role.Editor);
                var images = await c.QueryAsync<Guid>("select id from images where box_id = @id", new { id });
                await c.ExecuteAsync("delete from boxes where id = @id", new { id });
                return images;
            }, stop);
            files.Delete(images);
            return Results.NoContent();
        });
    }

    private static async Task<BoxView> Get(NpgsqlConnection db, Guid id) =>
        await db.QuerySingleOrDefaultAsync<BoxView>($"{Select} where b.id = @id", new { id }) ?? throw Refusal.NotFound();
}
