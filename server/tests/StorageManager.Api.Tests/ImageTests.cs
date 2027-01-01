using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using NetVips;
using StorageManager.Api.Images;
using static System.Net.HttpStatusCode;

namespace StorageManager.Api.Tests;

public class ImageTests(ApiFixture api)
{
    private ImageStore Files => api.Services.GetRequiredService<ImageStore>();

    private bool HasFiles(Guid id) => File.Exists(Files.PathTo(id, ImageStore.Original));

    [Theory]
    [InlineData("owner", OK, OK)]
    [InlineData("admin", OK, OK)]
    [InlineData("editor", OK, OK)]
    [InlineData("viewer", OK, Forbidden)]
    [InlineData("outsider", NotFound, NotFound)]
    [InlineData("nobody", Unauthorized, Unauthorized)]
    public async Task Images_follow_the_access_to_the_space(string who, HttpStatusCode see, HttpStatusCode change)
    {
        var shared = await Shared.Create(api);
        var browser = shared.As[who];
        var onSpace = await shared.Owner.UploadPhoto();
        var onBox = await shared.Owner.UploadPhoto();
        await shared.Owner.Patch($"/api/spaces/{shared.Space}", new { image_ids = new[] { onSpace } });
        await shared.Owner.Patch($"/api/boxes/{shared.Box}", new { image_ids = new[] { onBox } });

        foreach (var image in new[] { onSpace, onBox })
        {
            Assert.Equal(see, await browser.Status($"/api/images/{image}/thumbnail"));
            Assert.Equal(see, await browser.Status($"/api/images/{image}/original"));
            Assert.Equal(change == OK ? NoContent : change, (await browser.DeleteAsync($"/api/images/{image}")).StatusCode);
            Assert.Equal(change != OK, HasFiles(image));
        }
        if (who == "nobody") return;
        var own = await browser.UploadPhoto();
        Assert.Equal(change, (await browser.PatchAsJsonAsync($"/api/boxes/{shared.Box}", new { image_ids = new[] { own } })).StatusCode);
    }

    [Fact]
    public async Task A_photo_that_is_not_used_yet_is_private()
    {
        var shared = await Shared.Create(api);
        var image = await shared.As["editor"].UploadPhoto();
        Assert.Equal(OK, await shared.As["editor"].Status($"/api/images/{image}/thumbnail"));
        foreach (string who in new[] { "owner", "admin", "viewer", "outsider" })
        {
            Assert.Equal(NotFound, await shared.As[who].Status($"/api/images/{image}/thumbnail"));
            Assert.Equal(NotFound, (await shared.As[who].DeleteAsync($"/api/images/{image}")).StatusCode);
        }
        // Nobody else can put it in their own space to see it
        var stolen = await shared.Owner.PatchAsJsonAsync($"/api/spaces/{shared.Space}", new { name = "Stolen", image_ids = new[] { image } });
        Assert.Equal(BadRequest, stolen.StatusCode);
        Assert.Equal("Garage", (await shared.Owner.Get($"/api/spaces/{shared.Space}")).GetProperty("name").GetString());
    }

    [Fact]
    public async Task An_image_in_use_can_not_be_taken_to_another_space()
    {
        var shared = await Shared.Create(api);
        var image = await shared.Owner.UploadPhoto();
        await shared.Owner.Patch($"/api/spaces/{shared.Space}", new { image_ids = new[] { image } });
        foreach (string who in new[] { "viewer", "editor" })
        {
            Assert.Equal(BadRequest, (await shared.As[who].PostAsJsonAsync("/api/spaces",
                new { name = "Mine", image_ids = new[] { image } })).StatusCode);
            Assert.Single((await shared.As[who].Get("/api/spaces")).EnumerateArray());
        }
    }

    [Fact]
    public async Task Order_is_kept_and_removed_images_are_deleted()
    {
        var (browser, _, _) = await api.NewUser();
        Guid[] images = [await browser.UploadPhoto(), await browser.UploadPhoto(), await browser.UploadPhoto()];
        var space = await browser.Post("/api/spaces", new { name = "Garage", image_ids = images });
        Assert.Equal(images, space.ImageIds());

        Guid[] changed = [images[2], images[0]];
        Assert.Equal(changed, (await browser.Patch($"/api/spaces/{space.Id()}", new { image_ids = changed })).ImageIds());
        Assert.False(HasFiles(images[1]));
        Assert.Equal(changed, (await browser.Patch($"/api/spaces/{space.Id()}", new { name = "Attic" })).ImageIds());

        var box = await browser.Post($"/api/spaces/{space.Id()}/boxes", new { name = "Box", image_ids = new[] { await browser.UploadPhoto() } });
        await browser.DeleteAsync($"/api/spaces/{space.Id()}");
        Assert.All(images.Append(box.ImageIds()[0]), image => Assert.False(HasFiles(image)));
    }

    [Fact]
    public async Task A_photo_is_turned_shrunk_and_cleaned()
    {
        // Sideways, as phones save them, with a note about where it was taken
        using var upright = Image.Black(1200, 800, bands: 3).Copy(interpretation: Enums.Interpretation.Srgb)
            .Mutate(m =>
            {
                m.Set(GValue.GIntType, "orientation", 6);
                m.Set(GValue.GStrType, "exif-ifd3-GPSLatitude", "59/1 20/1 0/1 (59, 20, 0, Rational, 3 components, 24 bytes)");
            });
        byte[] photo = upright.JpegsaveBuffer();
        using (var check = Image.NewFromBuffer(photo)) Assert.Contains("exif-data", check.GetFields());

        var (browser, _, _) = await api.NewUser();
        var id = (await (await browser.Upload(photo)).Read()).Id();
        var response = await browser.GetAsync($"/api/images/{id}/original");
        Assert.Equal("image/webp", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.Private);

        using var original = Image.NewFromBuffer(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal((800, 1200), (original.Width, original.Height));
        Assert.DoesNotContain(original.GetFields(), f => f.StartsWith("exif", StringComparison.Ordinal));
        using var thumbnail = Image.NewFromBuffer(await browser.GetByteArrayAsync($"/api/images/{id}/thumbnail"));
        Assert.Equal((480, 360), (thumbnail.Width, thumbnail.Height));
    }

    [Theory]
    [InlineData(4032, 3024, 4032, 3024)]
    [InlineData(8064, 6048, 4096, 3072)]
    [InlineData(40, 30, 40, 30)]
    public async Task Only_photos_larger_than_an_ordinary_one_are_shrunk(int width, int height, int savedWidth, int savedHeight)
    {
        var id = Guid.NewGuid();
        await Files.Save(id, Http.Photo(width, height), CancellationToken.None);
        using var saved = Image.NewFromFile(Files.PathTo(id, ImageStore.Original));
        Assert.Equal((savedWidth, savedHeight), (saved.Width, saved.Height));
        Files.Delete([id]);
    }

    [Fact]
    public async Task Files_that_are_not_photos_are_refused()
    {
        var (browser, _, _) = await api.NewUser();
        byte[] svg = "<svg xmlns='http://www.w3.org/2000/svg' width='9' height='9'><rect width='9' height='9'/></svg>"u8.ToArray();
        byte[] half = Http.Photo()[..2000];
        foreach (byte[] file in new[] { "hello"u8.ToArray(), svg, half, [] })
        {
            Assert.Equal(BadRequest, (await browser.Upload(file)).StatusCode);
        }
        Assert.Equal(BadRequest, (await browser.Upload(Http.Photo(12_000, 10_000))).StatusCode);
        Assert.Equal(RequestEntityTooLarge, (await browser.Upload(new byte[ImageEndpoints.MaxUpload + 1])).StatusCode);
        Assert.Equal(NotFound, await browser.Status($"/api/images/{Guid.NewGuid()}/original"));
        Assert.Equal(NotFound, await browser.Status("/api/images/..%2F..%2Fkeys/original"));
        var image = await browser.UploadPhoto();
        Assert.Equal(NotFound, await browser.Status($"/api/images/{image}/..%2Foriginal"));
    }

    [Fact]
    public async Task Cleanup_removes_what_nothing_uses()
    {
        var (browser, _, _) = await api.NewUser();
        var used = await browser.UploadPhoto();
        var loose = await browser.UploadPhoto();
        await browser.Post("/api/spaces", new { name = "Garage", image_ids = new[] { used } });
        var leftover = Guid.NewGuid();
        await Files.Save(leftover, Http.Photo(), CancellationToken.None);

        await using (var db = new Npgsql.NpgsqlConnection(api.OwnerConnection))
        {
            await db.OpenAsync();
            await using var age = new Npgsql.NpgsqlCommand(
                "update images set created_at = now() - interval '2 days' where id = any ($1)", db)
            { Parameters = { new() { Value = new[] { used, loose } } } };
            await age.ExecuteNonQueryAsync();
        }
        string cutOff = Path.GetDirectoryName(Files.PathTo(Guid.NewGuid(), "original"))! + ".tmp";
        Directory.CreateDirectory(cutOff);
        Directory.SetLastWriteTimeUtc(cutOff, DateTime.UtcNow.AddDays(-2));
        foreach (var id in new[] { used, leftover })
        {
            Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(Files.PathTo(id, "original"))!, DateTime.UtcNow.AddDays(-2));
        }

        await api.Services.GetRequiredService<ImageCleanup>().Run(TimeSpan.FromHours(24), CancellationToken.None);
        Assert.True(HasFiles(used));
        Assert.False(HasFiles(loose));
        Assert.False(HasFiles(leftover));
        Assert.False(Directory.Exists(cutOff));
        Assert.Equal(OK, await browser.Status($"/api/images/{used}/original"));
    }

    [Fact]
    public async Task Cleanup_stops_when_most_files_are_unknown()
    {
        Guid[] unknown = [.. Enumerable.Range(0, 25).Select(_ => Guid.NewGuid())];
        byte[] photo = Http.Photo(50, 50);
        foreach (var id in unknown)
        {
            await Files.Save(id, photo, CancellationToken.None);
            Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(Files.PathTo(id, "original"))!, DateTime.UtcNow.AddDays(-2));
        }
        await api.Services.GetRequiredService<ImageCleanup>().Run(TimeSpan.FromHours(24), CancellationToken.None);
        Assert.All(unknown, id => Assert.True(HasFiles(id)));
        Files.Delete(unknown);
    }
}
