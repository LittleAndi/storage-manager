using System.Net;
using System.Net.Http.Json;
using static System.Net.HttpStatusCode;

namespace StorageManager.Api.Tests;

public class MemberTests(ApiFixture api)
{
    private static async Task<Dictionary<Guid, string>> Roles(Shared shared) =>
        (await shared.Owner.Get($"/api/spaces/{shared.Space}/members")).EnumerateArray()
            .ToDictionary(p => p.GetProperty("user_id").GetGuid(), p => p.GetProperty("role").GetString()!);

    [Theory]
    [InlineData("owner", OK)]
    [InlineData("admin", OK)]
    [InlineData("editor", OK)]
    [InlineData("viewer", OK)]
    [InlineData("outsider", NotFound)]
    [InlineData("nobody", Unauthorized)]
    public async Task Seeing_the_members(string who, HttpStatusCode expected)
    {
        var shared = await Shared.Create(api);
        Assert.Equal(expected, await shared.As[who].Status($"/api/spaces/{shared.Space}/members"));
        if (expected != OK) return;
        var people = (await shared.As[who].Get($"/api/spaces/{shared.Space}/members")).EnumerateArray().ToArray();
        Assert.Equal(["owner", "admin", "editor", "viewer"], people.Select(p => p.GetProperty("role").GetString()));
        Assert.Equal("owner", people[0].GetProperty("display_name").GetString());
        // The list must not hand out email addresses
        Assert.DoesNotContain("@", people.Aggregate("", (all, p) => all + p.GetRawText()));
    }

    [Theory]
    [InlineData("owner", OK)]
    [InlineData("admin", OK)]
    [InlineData("editor", Forbidden)]
    [InlineData("viewer", Forbidden)]
    [InlineData("outsider", NotFound)]
    [InlineData("nobody", Unauthorized)]
    public async Task Changing_and_removing_others(string who, HttpStatusCode expected)
    {
        var shared = await Shared.Create(api);
        string target = who == "viewer" ? "editor" : "viewer";
        string path = $"/api/spaces/{shared.Space}/members/{shared.Ids[target]}";
        Assert.Equal(expected, (await shared.As[who].PatchAsJsonAsync(path, new { role = "admin" })).StatusCode);
        Assert.Equal(expected == OK ? "admin" : target, (await Roles(shared))[shared.Ids[target]]);
        Assert.Equal(expected == OK ? NoContent : expected, (await shared.As[who].DeleteAsync(path)).StatusCode);
        Assert.Equal(expected != OK, (await Roles(shared)).ContainsKey(shared.Ids[target]));
    }

    [Theory]
    [InlineData("owner", OK)]
    [InlineData("admin", Forbidden)]
    [InlineData("editor", Forbidden)]
    [InlineData("viewer", Forbidden)]
    [InlineData("outsider", NotFound)]
    [InlineData("nobody", Unauthorized)]
    public async Task Sharing_by_email(string who, HttpStatusCode expected)
    {
        var shared = await Shared.Create(api);
        var (friend, friendId, email) = await api.NewUser("friend");
        string path = $"/api/spaces/{shared.Space}/members";
        Assert.Equal(expected, (await shared.As[who].PostAsJsonAsync(path, new { email = email.ToUpperInvariant(), role = "viewer" })).StatusCode);
        Assert.Equal(expected == OK, (await Roles(shared)).ContainsKey(friendId));
        Assert.Equal(expected == OK ? OK : NotFound, await friend.Status($"/api/spaces/{shared.Space}"));

        // Only the owner may find out whether an address has an account
        var unknown = await shared.As[who].PostAsJsonAsync(path, new { email = "unknown@example.test", role = "viewer" });
        Assert.Equal(expected == OK ? UnprocessableEntity : expected, unknown.StatusCode);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("editor")]
    [InlineData("viewer")]
    public async Task Nobody_can_change_their_own_role(string who)
    {
        var shared = await Shared.Create(api);
        var response = await shared.As[who].PatchAsJsonAsync(
            $"/api/spaces/{shared.Space}/members/{shared.Ids[who]}", new { role = "admin" });
        Assert.Equal(Forbidden, response.StatusCode);
        Assert.Equal(who, (await Roles(shared))[shared.Ids[who]]);
    }

    [Fact]
    public async Task The_owner_role_can_not_be_given_and_the_owner_not_removed()
    {
        var shared = await Shared.Create(api);
        string members = $"/api/spaces/{shared.Space}/members";
        foreach (string? role in new[] { "owner", "Admin", "", null })
        {
            Assert.Equal(BadRequest, (await shared.Owner.PatchAsJsonAsync($"{members}/{shared.Ids["viewer"]}", new { role })).StatusCode);
            Assert.Equal(BadRequest, (await shared.Owner.PostAsJsonAsync(members, new { email = "a@example.test", role })).StatusCode);
        }
        Assert.Equal(NotFound, (await shared.As["admin"].PatchAsJsonAsync($"{members}/{shared.Ids["owner"]}", new { role = "viewer" })).StatusCode);
        Assert.Equal(NotFound, (await shared.As["admin"].DeleteAsync($"{members}/{shared.Ids["owner"]}")).StatusCode);
    }

    [Fact]
    public async Task Sharing_again_changes_the_role_and_not_with_yourself()
    {
        var (owner, _, ownEmail) = await api.NewUser();
        var (_, friendId, email) = await api.NewUser();
        var space = await owner.Post("/api/spaces", new { name = "Garage" });
        string members = $"/api/spaces/{space.Id()}/members";
        await owner.Post(members, new { email, role = "viewer" });
        var people = await owner.Post(members, new { email, role = "editor" });
        Assert.Equal("editor", people.EnumerateArray().Single(p => p.GetProperty("user_id").GetGuid() == friendId)
            .GetProperty("role").GetString());
        Assert.Equal(BadRequest, (await owner.PostAsJsonAsync(members, new { email = ownEmail, role = "viewer" })).StatusCode);
    }

    [Fact]
    public async Task An_invitation_goes_to_the_account_with_the_verified_address()
    {
        string email = $"{Guid.NewGuid():N}@example.test";
        var pretender = await api.SignIn(new Account("facebook", Guid.NewGuid().ToString("N"), email));
        var real = await api.SignIn(new Account("google", Guid.NewGuid().ToString("N"), email));
        var (owner, _, _) = await api.NewUser();
        var space = await owner.Post("/api/spaces", new { name = "Garage" });
        await owner.Post($"/api/spaces/{space.Id()}/members", new { email, role = "viewer" });
        Assert.Equal(OK, await real.Status($"/api/spaces/{space.Id()}"));
        Assert.Equal(NotFound, await pretender.Status($"/api/spaces/{space.Id()}"));
    }

    [Fact]
    public async Task An_account_that_shares_a_space_has_to_hand_it_over_before_it_is_deleted()
    {
        var shared = await Shared.Create(api);
        Assert.Equal(Conflict, (await shared.Owner.DeleteAsync("/api/me")).StatusCode);
        await shared.Owner.PutAsJsonAsync($"/api/spaces/{shared.Space}/owner", new { user_id = shared.Ids["editor"] });
        Assert.Equal(OK, (await shared.Owner.DeleteAsync("/api/me")).StatusCode);
        Assert.Equal(OK, await shared.As["editor"].Status($"/api/spaces/{shared.Space}"));
    }
}
