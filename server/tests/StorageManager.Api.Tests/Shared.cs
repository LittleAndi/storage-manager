using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using NetVips;

namespace StorageManager.Api.Tests;

/// <summary>A space with one person in each role, and one who has no access.</summary>
public class Shared
{
    public static readonly string[] Everyone = ["owner", "admin", "editor", "viewer", "outsider", "nobody"];

    public required Dictionary<string, HttpClient> As { get; init; }
    public required Dictionary<string, Guid> Ids { get; init; }
    public required Guid Space { get; init; }
    public required Guid Box { get; init; }
    public HttpClient Owner => As["owner"];

    public static async Task<Shared> Create(ApiFixture api)
    {
        Dictionary<string, HttpClient> browsers = new() { ["nobody"] = api.Browser() };
        Dictionary<string, Guid> ids = [];
        Dictionary<string, string> emails = [];
        foreach (string name in Everyone.Where(n => n != "nobody"))
        {
            (browsers[name], ids[name], emails[name]) = await api.NewUser(name);
        }
        var owner = browsers["owner"];
        var space = await owner.Post("/api/spaces", new { name = "Garage" });
        var box = await owner.Post($"/api/spaces/{space.Id()}/boxes", new { name = "Tools" });
        foreach (string role in new[] { "admin", "editor", "viewer" })
        {
            await owner.Post($"/api/spaces/{space.Id()}/members", new { email = emails[role], role });
        }
        return new Shared { As = browsers, Ids = ids, Space = space.Id(), Box = box.Id() };
    }
}

public static class Http
{
    public static Guid Id(this JsonElement element) => element.GetProperty("id").GetGuid();

    public static Guid[] ImageIds(this JsonElement element) =>
        [.. element.GetProperty("image_ids").EnumerateArray().Select(i => i.GetGuid())];

    public static async Task<JsonElement> Get(this HttpClient browser, string path) =>
        await browser.GetFromJsonAsync<JsonElement>(path);

    public static async Task<HttpStatusCode> Status(this HttpClient browser, string path) =>
        (await browser.GetAsync(path)).StatusCode;

    public static async Task<JsonElement> Post(this HttpClient browser, string path, object body) =>
        await Read(await browser.PostAsJsonAsync(path, body));

    public static async Task<JsonElement> Patch(this HttpClient browser, string path, object body) =>
        await Read(await browser.PatchAsJsonAsync(path, body));

    public static async Task<JsonElement> Read(this HttpResponseMessage response)
    {
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    public static Task<HttpResponseMessage> Upload(this HttpClient browser, byte[] file, string name = "photo.jpg")
    {
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        return browser.PostAsync("/api/images", new MultipartFormDataContent { { content, "file", name } });
    }

    public static async Task<Guid> UploadPhoto(this HttpClient browser) =>
        (await (await browser.Upload(Photo())).Read()).Id();

    public static byte[] Photo(int width = 800, int height = 600)
    {
        using var image = Image.Black(width, height, bands: 3).Copy(interpretation: Enums.Interpretation.Srgb);
        return image.JpegsaveBuffer();
    }
}
