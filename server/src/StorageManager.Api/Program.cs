using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Npgsql;
using StorageManager.Api;
using StorageManager.Api.Auth;
using StorageManager.Api.Data;
using StorageManager.Api.Images;
using StorageManager.Api.Import;
using StorageManager.Api.Spaces;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true);

if (args is ["migrate", ..])
{
    using var logs = LoggerFactory.Create(l => l.AddConfiguration(builder.Configuration.GetSection("Logging")).AddConsole());
    await Migrator.RunAsync(Connection("Migrations"), Connection("App"), logs.CreateLogger("Migrator"));
    return 0;
}

// Copies everything from Supabase and Azure, see deploy/import.sh. Goes away after the move.
if (args is ["import", ..])
{
    using var logs = LoggerFactory.Create(l => l.AddConsole().SetMinimumLevel(LogLevel.Warning));
    using var http = new HttpClient();
    var images = new ImageStore(Options.Create(new AppOptions { ImagesPath = Setting("App:ImagesPath") }), logs.CreateLogger<ImageStore>());
    await new Importer(Setting("Import:Supabase"), Connection("Migrations"),
        new BlobImages(http, new Uri(Setting("Import:Images"))), images, Console.WriteLine).Run(args.Contains("--replace"));
    return 0;
}

DefaultTypeMap.MatchNamesWithUnderscores = true;
builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);

builder.Services.AddOptions<AppOptions>()
    .BindConfiguration(AppOptions.Section)
    .Validate(o => o.PublicUrl is { IsAbsoluteUri: true }, "App:PublicUrl must be a full address")
    .Validate(o => o.KeysPath.Length > 0, "App:KeysPath is required")
    .Validate(o => o.ImagesPath.Length > 0, "App:ImagesPath is required")
    .ValidateOnStart();

builder.Services.ConfigureHttpJsonOptions(json =>
    json.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<RefusalHandler>();

builder.Services.AddNpgsqlDataSource(Connection("App"));
builder.Services.AddSingleton<Database>();
builder.Services.AddSingleton<ImageStore>();
builder.Services.AddSingleton<ImageCleanup>();
builder.Services.AddHostedService(services => services.GetRequiredService<ImageCleanup>());

builder.Services.AddDataProtection().SetApplicationName("storage-manager");
builder.Services.AddOptions<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>()
    .Configure<IOptions<AppOptions>, ILoggerFactory>((keys, app, logs) => keys.XmlRepository =
        new Microsoft.AspNetCore.DataProtection.Repositories.FileSystemXmlRepository(
            Directory.CreateDirectory(app.Value.KeysPath), logs));

builder.Services.AddUserSession();
builder.Services.AddProviders(builder.Configuration);
// Everything requires a signed-in user unless the endpoint says otherwise
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseMiddleware<PublicUrlMiddleware>();
app.UseMiddleware<SameOriginMiddleware>();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/healthz", () => Results.Text("ok")).AllowAnonymous();
app.MapGet("/readyz", async (NpgsqlDataSource db, ILogger<Program> log, CancellationToken stop) =>
{
    try
    {
        await using var command = db.CreateCommand("select 1");
        await command.ExecuteScalarAsync(stop);
        return Results.Text("ok");
    }
    catch (NpgsqlException ex)
    {
        log.LogWarning(ex, "The database does not answer");
        return Results.Text("database unavailable", statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).AllowAnonymous();

app.MapAuth();
app.MapSpaces();
app.MapBoxes();
app.MapMembers();
app.MapImages();

await app.RunAsync();
return 0;

string Setting(string name) => builder.Configuration[name] ?? throw new InvalidOperationException($"{name} is required");

string Connection(string name) => builder.Configuration.GetConnectionString(name)
    ?? throw new InvalidOperationException($"ConnectionStrings:{name} is required");

public partial class Program;
