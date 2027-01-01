using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static System.Net.HttpStatusCode;

namespace StorageManager.Api.Tests;

public class SpaceTests(ApiFixture api)
{
    [Theory]
    [InlineData("owner", OK)]
    [InlineData("admin", OK)]
    [InlineData("editor", OK)]
    [InlineData("viewer", OK)]
    [InlineData("outsider", NotFound)]
    [InlineData("nobody", Unauthorized)]
    public async Task Seeing_a_space_and_its_boxes(string who, HttpStatusCode expected)
    {
        var shared = await Shared.Create(api);
        var browser = shared.As[who];
        Assert.Equal(expected, await browser.Status($"/api/spaces/{shared.Space}"));
        Assert.Equal(expected, await browser.Status($"/api/spaces/{shared.Space}/boxes"));
        Assert.Equal(expected, await browser.Status($"/api/boxes/{shared.Box}"));
        if (who == "nobody") return;

        var list = (await browser.Get("/api/spaces")).EnumerateArray().ToArray();
        if (expected != OK)
        {
            Assert.Empty(list);
            return;
        }
        var space = Assert.Single(list);
        Assert.Equal(who, space.GetProperty("role").GetString());
        Assert.Equal("owner", space.GetProperty("owner").GetString());
        Assert.Equal(1, space.GetProperty("box_count").GetInt32());
        Assert.Equal(3, space.GetProperty("member_count").GetInt32());
    }

    [Theory]
    [InlineData("owner", OK)]
    [InlineData("admin", OK)]
    [InlineData("editor", OK)]
    [InlineData("viewer", Forbidden)]
    [InlineData("outsider", NotFound)]
    [InlineData("nobody", Unauthorized)]
    public async Task Changing_a_space_and_its_boxes(string who, HttpStatusCode expected)
    {
        var shared = await Shared.Create(api);
        var browser = shared.As[who];
        Assert.Equal(expected, (await browser.PatchAsJsonAsync($"/api/spaces/{shared.Space}", new { name = "New" })).StatusCode);
        Assert.Equal(expected, (await browser.PatchAsJsonAsync($"/api/boxes/{shared.Box}", new { name = "New" })).StatusCode);
        Assert.Equal(expected == OK ? Created : expected,
            (await browser.PostAsJsonAsync($"/api/spaces/{shared.Space}/boxes", new { name = "Second" })).StatusCode);
        Assert.Equal(expected == OK ? NoContent : expected, (await browser.DeleteAsync($"/api/boxes/{shared.Box}")).StatusCode);

        Assert.Equal(expected == OK ? "New" : "Garage",
            (await shared.Owner.Get($"/api/spaces/{shared.Space}")).GetProperty("name").GetString());
        var box = Assert.Single((await shared.Owner.Get($"/api/spaces/{shared.Space}/boxes")).EnumerateArray());
        Assert.Equal(expected == OK ? "Second" : "Tools", box.GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("owner", NoContent)]
    [InlineData("admin", NoContent)]
    [InlineData("editor", Forbidden)]
    [InlineData("viewer", Forbidden)]
    [InlineData("outsider", NotFound)]
    [InlineData("nobody", Unauthorized)]
    public async Task Deleting_a_space(string who, HttpStatusCode expected)
    {
        var shared = await Shared.Create(api);
        Assert.Equal(expected, (await shared.As[who].DeleteAsync($"/api/spaces/{shared.Space}")).StatusCode);
        Assert.Equal(expected == NoContent ? NotFound : OK, await shared.Owner.Status($"/api/spaces/{shared.Space}"));
        Assert.Equal(expected == NoContent ? NotFound : OK, await shared.Owner.Status($"/api/boxes/{shared.Box}"));
    }

    [Theory]
    [InlineData("owner", OK)]
    [InlineData("admin", Forbidden)]
    [InlineData("editor", Forbidden)]
    [InlineData("viewer", Forbidden)]
    [InlineData("outsider", NotFound)]
    [InlineData("nobody", Unauthorized)]
    public async Task Changing_who_owns_a_space(string who, HttpStatusCode expected)
    {
        var shared = await Shared.Create(api);
        string target = who is "owner" or "nobody" ? "editor" : who;
        var response = await shared.As[who].PutAsJsonAsync($"/api/spaces/{shared.Space}/owner", new { user_id = shared.Ids[target] });
        Assert.Equal(expected, response.StatusCode);

        string role = (await shared.Owner.Get($"/api/spaces/{shared.Space}")).GetProperty("role").GetString()!;
        Assert.Equal(expected == OK ? "admin" : "owner", role);
        if (expected == OK)
        {
            Assert.Equal("owner", (await shared.As["editor"].Get($"/api/spaces/{shared.Space}")).GetProperty("role").GetString());
        }
    }

    [Fact]
    public async Task A_space_can_only_be_handed_over_to_a_member()
    {
        var shared = await Shared.Create(api);
        foreach (var user in new[] { shared.Ids["outsider"], shared.Ids["owner"], Guid.NewGuid() })
        {
            Assert.Equal(BadRequest,
                (await shared.Owner.PutAsJsonAsync($"/api/spaces/{shared.Space}/owner", new { user_id = user })).StatusCode);
        }
        Assert.Equal("owner", (await shared.Owner.Get($"/api/spaces/{shared.Space}")).GetProperty("role").GetString());
    }

    [Fact]
    public async Task An_update_can_not_change_the_owner_or_move_a_box()
    {
        var shared = await Shared.Create(api);
        var other = await shared.As["admin"].Post("/api/spaces", new { name = "Attic" });
        var space = await shared.As["admin"].Patch($"/api/spaces/{shared.Space}",
            new { owner_id = shared.Ids["admin"], id = Guid.NewGuid() });
        Assert.Equal(shared.Ids["owner"], space.GetProperty("owner_id").GetGuid());
        var box = await shared.As["admin"].Patch($"/api/boxes/{shared.Box}", new { space_id = other.Id() });
        Assert.Equal(shared.Space, box.GetProperty("space_id").GetGuid());
    }

    [Fact]
    public async Task Fields_that_are_left_out_keep_their_value_and_null_clears()
    {
        var (browser, _, _) = await api.NewUser();
        var space = await browser.Post("/api/spaces", new { name = " Garage ", location = "Home" });
        var box = await browser.Post($"/api/spaces/{space.Id()}/boxes", new { name = "Tools", content = "Hammer", location = "Shelf" });
        Assert.Equal("Garage", space.GetProperty("name").GetString());

        box = await browser.Patch($"/api/boxes/{box.Id()}", new { location = (string?)null });
        Assert.Equal("Tools", box.GetProperty("name").GetString());
        Assert.Equal("Hammer", box.GetProperty("content").GetString());
        Assert.Equal(JsonValueKind.Null, box.GetProperty("location").ValueKind);
    }

    [Fact]
    public async Task Names_are_checked()
    {
        var (browser, _, _) = await api.NewUser();
        var space = await browser.Post("/api/spaces", new { name = "Garage" });
        foreach (string? name in new[] { null, "", "  ", new string('x', 201), "a\0b" })
        {
            Assert.Equal(BadRequest, (await browser.PostAsJsonAsync("/api/spaces", new { name })).StatusCode);
            Assert.Equal(BadRequest, (await browser.PatchAsJsonAsync($"/api/spaces/{space.Id()}", new { name })).StatusCode);
            Assert.Equal(BadRequest, (await browser.PostAsJsonAsync($"/api/spaces/{space.Id()}/boxes", new { name })).StatusCode);
        }
    }
}
