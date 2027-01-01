using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;

namespace StorageManager.Api.Tests;

public class SignInTests(ApiFixture api)
{
    private static string New() => Guid.NewGuid().ToString("N");

    private static async Task<JsonElement> Me(HttpClient browser) =>
        await browser.GetFromJsonAsync<JsonElement>("/api/me");

    [Theory]
    [InlineData("google")]
    [InlineData("facebook")]
    public async Task Signing_in_twice_gives_the_same_user(string provider)
    {
        var account = new Account(provider, New(), $"{New()}@example.test", "Anna");
        var first = await Me(await api.SignIn(account));
        // Changing the address or name at the provider must not make a new user
        var second = await Me(await api.SignIn(account with { Email = $"{New()}@example.test", Name = "Anna B" }));

        Assert.Equal(first.GetProperty("id").GetGuid(), second.GetProperty("id").GetGuid());
        Assert.Equal("Anna B", second.GetProperty("full_name").GetString());
        Assert.Equal($"https://{provider}.test/picture", second.GetProperty("avatar_url").GetString());
        Assert.Equal(provider, Assert.Single(second.GetProperty("providers").EnumerateArray()).GetString());
    }

    [Theory]
    [InlineData("google", "facebook")]
    [InlineData("facebook", "google")]
    public async Task The_same_email_at_another_provider_is_another_user(string one, string other)
    {
        string email = $"{New()}@example.test";
        var first = await Me(await api.SignIn(new Account(one, New(), email)));
        var second = await Me(await api.SignIn(new Account(other, New(), email)));
        Assert.NotEqual(first.GetProperty("id").GetGuid(), second.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Facebook_without_an_email_works()
    {
        var me = await Me(await api.SignIn(new Account("facebook", New(), null, "Bo")));
        Assert.Equal(JsonValueKind.Null, me.GetProperty("email").ValueKind);
    }

    [Fact]
    public async Task The_provider_gets_our_public_return_address()
    {
        var google = QueryHelpers.ParseQuery((await ApiFixture.Start(api.Browser(), "google")).Query);
        Assert.Equal($"{ApiFixture.PublicUrl}/api/auth/google/callback", google["redirect_uri"]);
        Assert.NotEmpty(google["code_challenge"].ToString());
    }

    [Theory]
    [InlineData("/spaces/1/boxes/2?a=b", "/spaces/1/boxes/2?a=b")]
    [InlineData("https://other.test/", "/")]
    [InlineData("//other.test/", "/")]
    [InlineData("/\\other.test/", "/")]
    [InlineData("/\t/other.test/", "/")]
    [InlineData("/api/auth/logout", "/")]
    [InlineData("", "/")]
    public async Task Goes_back_to_a_page_in_the_app_only(string returnUrl, string expected)
    {
        var browser = api.Browser();
        var account = new Account("google", New());
        var response = await ApiFixture.Return(browser, account, await ApiFixture.Start(browser, "google", returnUrl));
        Assert.Equal(expected, response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task An_answer_meant_for_another_browser_is_refused()
    {
        var provider = await ApiFixture.Start(api.Browser(), "google");
        var victim = api.Browser();
        var response = await ApiFixture.Return(victim, new Account("google", New()), provider);
        Assert.Equal("/auth?error=failed", response.Headers.Location?.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await victim.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task Cancelling_goes_back_to_the_sign_in_page()
    {
        var browser = api.Browser();
        string state = QueryHelpers.ParseQuery((await ApiFixture.Start(browser, "facebook")).Query)["state"].ToString();
        var response = await browser.GetAsync(
            $"/api/auth/facebook/callback?error=access_denied&state={Uri.EscapeDataString(state)}");
        Assert.Equal("/auth?error=cancelled", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task The_cookie_is_protected_and_signing_out_removes_it()
    {
        var browser = api.Browser();
        var account = new Account("google", New());
        var response = await ApiFixture.Return(browser, account, await ApiFixture.Start(browser, "google"));
        string cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("__Host-session="));
        foreach (string part in new[] { "secure", "httponly", "samesite=lax", "path=/", "expires=" })
        {
            Assert.Contains(part, cookie, StringComparison.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);

        await Me(browser);
        (await browser.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task The_session_survives_a_restart()
    {
        var browser = api.Browser();
        var account = new Account("google", New());
        var response = await ApiFixture.Return(browser, account, await ApiFixture.Start(browser, "google"));
        string cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-session=")).Split(';')[0];

        await using var restarted = api.WithWebHostBuilder(_ => { });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.OK, (await restarted.CreateClient().SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Both_providers_can_be_linked_to_one_user()
    {
        var facebook = new Account("facebook", New());
        var browser = await api.SignIn(new Account("google", New()));
        var id = (await Me(browser)).GetProperty("id").GetGuid();

        Assert.Equal("/profile?link=linked", await Link(browser, facebook));
        Assert.Equal(2, (await Me(browser)).GetProperty("providers").GetArrayLength());
        Assert.Equal(id, (await Me(await api.SignIn(facebook))).GetProperty("id").GetGuid());

        // A second Facebook account, and one that belongs to someone else
        Assert.Equal("/profile?link=other_account", await Link(browser, new Account("facebook", New())));
        var other = await api.SignIn(new Account("google", New()));
        Assert.Equal("/profile?link=taken", await Link(other, facebook));
    }

    [Fact]
    public async Task Linking_needs_the_same_person_to_still_be_signed_in()
    {
        var browser = await api.SignIn(new Account("google", New()));
        var account = new Account("facebook", New());
        var provider = await StartLink(browser, account.Provider);
        await browser.PostAsync("/api/auth/logout", null);
        var response = await ApiFixture.Return(browser, account, provider);
        Assert.Equal("/profile?link=failed", response.Headers.Location?.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.Browser().PostAsync("/api/auth/google/link", null)).StatusCode);
    }

    private static async Task<string?> Link(HttpClient browser, Account account) =>
        (await ApiFixture.Return(browser, account, await StartLink(browser, account.Provider))).Headers.Location?.ToString();

    private static async Task<Uri> StartLink(HttpClient browser, string provider)
    {
        var response = await browser.PostAsync($"/api/auth/{provider}/link", null);
        return new Uri((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString()!);
    }

    [Fact]
    public async Task Only_providers_that_are_set_up_exist()
    {
        await using var googleOnly = api.WithWebHostBuilder(b => b.UseSetting("Auth:Facebook:AppId", ""));
        var browser = googleOnly.CreateClient();
        Assert.Equal("google", Assert.Single((await browser.GetFromJsonAsync<string[]>("/api/auth/providers"))!));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/api/auth/facebook")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/api/auth/session")).StatusCode);
    }

    [Fact]
    public async Task Deleting_the_account_signs_it_out_everywhere()
    {
        var account = new Account("google", New());
        var phone = await api.SignIn(account);
        var computer = await api.SignIn(account);
        var id = (await Me(phone)).GetProperty("id").GetGuid();

        (await phone.DeleteAsync("/api/me")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await computer.GetAsync("/api/me")).StatusCode);
        Assert.NotEqual(id, (await Me(await api.SignIn(account))).GetProperty("id").GetGuid());
    }
}
