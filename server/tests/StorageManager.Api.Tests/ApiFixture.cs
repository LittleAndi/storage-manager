using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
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
