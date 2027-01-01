using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Facebook;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using StorageManager.Api.Data;
using StorageManager.Api.Tests;

[assembly: AssemblyFixture(typeof(ApiFixture))]

namespace StorageManager.Api.Tests;

/// <summary>
/// Runs the API against a new, empty database on a real Postgres. Set TEST_DATABASE to use
/// another server than the one in compose.yaml.
/// </summary>
public class ApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string PublicUrl = "https://storage.test";

    private readonly string name = $"test_{Guid.NewGuid():N}";
    private readonly string server = Environment.GetEnvironmentVariable("TEST_DATABASE")
        ?? "Host=localhost;Port=5433;Username=postgres;Password=local-owner";

    public string FilesPath { get; } = Directory.CreateTempSubdirectory("storage-manager-tests-").FullName;

    /// <summary>Connection as the owner of the database, which the API itself never uses.</summary>
    public string OwnerConnection =>
        new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;

    /// <summary>The API's own connection, limited by the access rules.</summary>
    public string AppConnection => new NpgsqlConnectionStringBuilder(OwnerConnection)
    {
        Username = "storage_manager_test",
        Password = "test"
    }.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        await OnServer($"create database {name}");
        await Migrator.RunAsync(OwnerConnection, AppConnection, NullLogger.Instance);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:App", AppConnection);
        builder.UseSetting("App:PublicUrl", PublicUrl);
        builder.UseSetting("App:KeysPath", Path.Combine(FilesPath, "keys"));
        builder.UseSetting("App:ImagesPath", Path.Combine(FilesPath, "images"));
        builder.UseSetting("Auth:Google:ClientId", "google-client");
        builder.UseSetting("Auth:Google:ClientSecret", "google-secret");
        builder.UseSetting("Auth:Facebook:AppId", "facebook-app");
        builder.UseSetting("Auth:Facebook:AppSecret", "facebook-secret");
        builder.ConfigureServices(services =>
        {
            services.Configure<GoogleOptions>("google", o => o.BackchannelHttpHandler = new FakeProviders());
            services.Configure<FacebookOptions>("facebook", o => o.BackchannelHttpHandler = new FakeProviders());
        });
    }

    /// <summary>A browser where the account has signed in through the real sign-in flow.</summary>
    public async Task<HttpClient> SignIn(Account account)
    {
        var browser = Browser();
        var response = await Return(browser, account, await Start(browser, account.Provider));
        Assert.Equal("/", response.Headers.Location?.ToString());
        return browser;
    }

    /// <summary>A new person with a Google account.</summary>
    public async Task<(HttpClient Browser, Guid Id, string Email)> NewUser(string name = "Someone")
    {
        string email = $"{Guid.NewGuid():N}@example.test";
        var browser = await SignIn(new Account("google", Guid.NewGuid().ToString("N"), email, name));
        var me = await browser.GetFromJsonAsync<JsonElement>("/api/me");
        return (browser, me.GetProperty("id").GetGuid(), email);
    }

    /// <summary>Goes to the sign-in and returns the provider's address that the API answers with.</summary>
    public static async Task<Uri> Start(HttpClient browser, string provider, string? returnUrl = null)
    {
        var response = await browser.GetAsync(
            $"/api/auth/{provider}" + (returnUrl is null ? "" : $"?returnUrl={Uri.EscapeDataString(returnUrl)}"));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response.Headers.Location!;
    }

    /// <summary>What the provider does when the person has signed in there: sends them back with a code.</summary>
    public static Task<HttpResponseMessage> Return(HttpClient browser, Account account, Uri provider)
    {
        string state = QueryHelpers.ParseQuery(provider.Query)["state"].ToString();
        return browser.GetAsync($"/api/auth/{account.Provider}/callback?code={FakeProviders.CodeFor(account)}" +
            $"&state={Uri.EscapeDataString(state)}");
    }

    /// <summary>A browser of its own, with its own cookies.</summary>
    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri(PublicUrl),
        AllowAutoRedirect = false
    });

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await OnServer($"drop database if exists {name} with (force)");
        Directory.Delete(FilesPath, recursive: true);
        GC.SuppressFinalize(this);
    }

    private async Task OnServer(string sql)
    {
        await using var db = NpgsqlDataSource.Create(server);
        await using var command = db.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}
