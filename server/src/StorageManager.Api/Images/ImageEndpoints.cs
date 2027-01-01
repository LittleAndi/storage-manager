using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Http.Metadata;
using StorageManager.Api.Auth;
using StorageManager.Api.Data;

namespace StorageManager.Api.Images;

public static class ImageEndpoints
{
    public const int MaxUpload = 30 * 1024 * 1024;
    // Uploads that aren't in a space or box yet. Keeps one account from filling the disk.
    private const int MaxLoose = 50;

    public static void MapImages(this IEndpointRouteBuilder app)
    {
        var images = app.MapGroup("/api/images");

        // The id is made here, so an upload can never replace another image
        images.MapPost("/", async (IFormFile file, ClaimsPrincipal user, Database db, ImageStore files,
            CancellationToken stop) =>
        {
            if (file.Length == 0) throw Refusal.Invalid("The file is empty");
            if (file.Length > MaxUpload) throw new Refusal(StatusCodes.Status413PayloadTooLarge, "The file is too large");
            int loose = await db.AsUser(user.UserId(), c => c.QuerySingleAsync<int>(
                "select count(*)::int from images where space_id is null and box_id is null"), stop);
            if (loose >= MaxLoose)
            {
                throw new Refusal(StatusCodes.Status429TooManyRequests, "Too many photos that aren't saved on a space or box");
            }

            var id = Guid.NewGuid();
            byte[] upload = new byte[file.Length];
            await using (var stream = file.OpenReadStream()) await stream.ReadExactlyAsync(upload, stop);
            await files.Save(id, upload, stop);
            try
            {
                await db.AsUser(user.UserId(), c => c.ExecuteAsync(
                    "insert into images (id, uploaded_by) values (@id, @user)", new { id, user = user.UserId() }), stop);
            }
            catch
            {
                files.Delete([id]);
                throw;
            }
            return Results.Created($"/api/images/{id}/{ImageStore.Original}", new { id });
        })
        // Other sites are refused by SameOriginMiddleware
        .DisableAntiforgery()
        .WithMetadata(new RequestSizeLimit(MaxUpload + 64 * 1024));

        images.MapGet("/{id:guid}/{variant}", async (Guid id, string variant, ClaimsPrincipal user, Database db,
            ImageStore files, HttpResponse response, CancellationToken stop) =>
        {
            if (variant is not (ImageStore.Original or ImageStore.Thumbnail)) throw Refusal.NotFound();
            await RequireVisible(id, user, db, stop);
            var file = new FileInfo(files.PathTo(id, variant));
            if (!file.Exists) throw Refusal.NotFound();
            // An image never changes. "private" keeps it out of shared caches such as Cloudflare's.
            response.Headers.CacheControl = "private, max-age=31536000, immutable";
            response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(file.FullName, "image/webp");
        });

        // For an upload that was regretted before saving. Images in a space or box are removed
        // by changing the space or box, which needs the right to edit it.
        images.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, Database db, ImageStore files,
            CancellationToken stop) =>
        {
            await RequireVisible(id, user, db, stop);
            int deleted = await db.AsUser(user.UserId(), c =>
                c.ExecuteAsync("delete from images where id = @id", new { id }), stop);
            if (deleted == 0) throw Refusal.Forbidden();
            files.Delete([id]);
            return Results.NoContent();
        });
    }

    private static async Task RequireVisible(Guid id, ClaimsPrincipal user, Database db, CancellationToken stop)
    {
        bool visible = await db.AsUser(user.UserId(), c =>
            c.QuerySingleAsync<bool>("select exists (select 1 from images where id = @id)", new { id }), stop);
        if (!visible) throw Refusal.NotFound();
    }

    private sealed record RequestSizeLimit(long? MaxRequestBodySize) : IRequestSizeLimitMetadata;
}
