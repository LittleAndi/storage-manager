using System.Net;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using StorageManager.Api.Data;
using StorageManager.Api.Images;
using StorageManager.Api.Import;

namespace StorageManager.Api.Tests;

/// <summary>The copy from Supabase and Azure, from a database with the same tables as the live one.</summary>
public sealed class ImportTests(ApiFixture api) : IAsyncLifetime
{
    private const string Key = "sv=1&sig=secret";

    private readonly Guid anna = Guid.NewGuid(), bo = Guid.NewGuid(), cia = Guid.NewGuid(), dan = Guid.NewGuid();
    private readonly Guid space = Guid.NewGuid(), box = Guid.NewGuid(), nameless = Guid.NewGuid();
    private readonly Guid first = Guid.NewGuid(), second = Guid.NewGuid(), missing = Guid.NewGuid(), broken = Guid.NewGuid(), unused = Guid.NewGuid();
    private readonly List<string> report = [];
    private readonly Azure azure = new();
    private string source = "", target = "", files = "";

    public async ValueTask InitializeAsync()
    {
        source = await NewDatabase();
        target = await NewDatabase();
        files = Path.Combine(api.FilesPath, $"import-{Guid.NewGuid():N}");
        await Migrator.RunAsync(target, api.AppConnection, NullLogger.Instance);

        await using var db = new NpgsqlConnection(source);
        // What Supabase has from the start
        await db.ExecuteAsync("""
            create schema auth;
            create table auth.users (id uuid primary key, email text, raw_user_meta_data jsonb,
              created_at timestamptz, last_sign_in_at timestamptz);
            create table auth.identities (id uuid primary key default gen_random_uuid(), provider text, provider_id text,
              user_id uuid references auth.users, identity_data jsonb, created_at timestamptz, last_sign_in_at timestamptz);
            create function auth.uid() returns uuid language sql as 'select null::uuid';
            do $$ begin create role authenticated nologin; exception when duplicate_object then null; end $$;
            """);
        using var tables = new StreamReader(typeof(ImportTests).Assembly.GetManifestResourceStream("supabase.sql")!);
        await db.ExecuteAsync(await tables.ReadToEndAsync());
        await db.ExecuteAsync("""
            insert into auth.users (id, email, raw_user_meta_data, created_at) values
              (@anna, 'anna@example.test', '{"full_name": "Anna", "avatar_url": "https://example.test/anna"}', '2025-01-02'),
              (@bo, 'bo@example.test', '{"name": "Bo"}', now()), (@cia, null, null, now()), (@dan, 'dan@example.test', '{}', now());
            insert into auth.identities (provider, provider_id, user_id, identity_data, created_at) values
              ('google', 'g-anna', @anna, '{"sub": "g-anna", "email": "Anna@example.test", "email_verified": true}', now()),
              ('facebook', 'f-anna', @anna, '{"sub": "f-anna", "email": "anna@example.test"}', now()),
              ('facebook', 'f-bo', @bo, '{"sub": "f-bo", "email": "bo@example.test", "email_verified": true}', now()),
              ('google', 'g-cia', @cia, '{"sub": "g-cia"}', now()),
              ('email', 'dan', @dan, '{"sub": "dan"}', now());
            insert into spaces (id, name, location, owner_id, image_id, created_at) values (@space, 'Garage', 'Home', @anna, @first, '2025-02-03');
            insert into space_members (space_id, user_id, role) values
              (@space, @anna, 'owner'), (@space, @bo, 'editor'), (@space, @cia, 'member'), (@space, @dan, 'owner');
            insert into boxes (id, name, space_id, content, image_id, image_ids) values
              (@box, 'Tools', @space, 'Hammer', @second, array[@missing, @first, @broken]), (@nameless, '', @space, null, null, null);
            insert into items (name, box_id, quantity) values ('Hammer', @box, null), ('Nails', @box, 200);
            """, new { anna, bo, cia, dan, space, box, nameless, first, second, missing, broken });

        azure.Add(first, Http.Photo());
        azure.Add(second, Http.Photo());
        azure.Add(broken, [1, 2, 3]);
        azure.Add(unused, Http.Photo());
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await using var db = new NpgsqlConnection(api.OwnerConnection);
        foreach (string database in new[] { source, target })
        {
            await db.ExecuteAsync($"drop database {new NpgsqlConnectionStringBuilder(database).Database} with (force)");
        }
    }

    private async Task<string> NewDatabase()
    {
        string name = $"test_{Guid.NewGuid():N}";
        await using var db = new NpgsqlConnection(api.OwnerConnection);
        await db.ExecuteAsync($"create database {name}");
        return new NpgsqlConnectionStringBuilder(api.OwnerConnection) { Database = name }.ConnectionString;
    }

    private Task Import(bool replace = false) => new Importer(source, target,
        new BlobImages(new HttpClient(azure), new Uri($"https://azure.test/images?{Key}")),
        new ImageStore(Options.Create(new AppOptions { ImagesPath = files }), NullLogger<ImageStore>.Instance),
        report.Add).Run(replace);

    [Fact]
    public async Task Everything_keeps_its_id_and_the_rest_is_explained()
    {
        await Import();
        await using var db = new NpgsqlConnection(target);

        Assert.Equal(anna, await db.QuerySingleAsync<Guid>("select user_id from identities where provider = 'google' and provider_user_id = 'g-anna'"));
        Assert.Equal(4, await db.QuerySingleAsync<int>("select count(*)::int from identities"));
        Assert.Equal(("Anna", "https://example.test/anna", true, 2025), await db.QuerySingleAsync<(string, string, bool, int)>(
            "select full_name, avatar_url, email_verified, extract(year from created_at)::int from users where id = @anna", new { anna }));
        // Facebook never vouches for an address
        Assert.Equal(("Bo", false), await db.QuerySingleAsync<(string, bool)>("select full_name, email_verified from users where id = @bo", new { bo }));

        Assert.Equal(("Garage", anna), await db.QuerySingleAsync<(string, Guid)>(
            "select name, owner_id from spaces where id = @space and created_at = '2025-02-03'", new { space }));
        Assert.Equal([(bo, "editor"), (cia, "viewer"), (dan, "admin")], (await db.QueryAsync<(Guid, string)>(
            "select user_id, role from space_members order by array_position(array[@bo, @cia, @dan], user_id)", new { bo, cia, dan })));
        Assert.Equal("Hammer", await db.QuerySingleAsync<string>("select content from boxes where id = @box", new { box }));
        Assert.Equal("(no name)", await db.QuerySingleAsync<string>("select name from boxes where id = @nameless", new { nameless }));
        Assert.Equal([1, 200], await db.QueryAsync<int>("select quantity from items order by quantity"));

        Assert.Equal(first, await db.QuerySingleAsync<Guid>("select id from images where space_id = @space", new { space }));
        var onBox = (await db.QueryAsync<Guid>("select id from images where box_id = @box order by position", new { box })).ToArray();
        Assert.Equal(2, onBox.Length);
        Assert.Equal(second, onBox[0]);
        Assert.NotEqual(first, onBox[1]);
        foreach (var id in onBox.Append(first))
        {
            Assert.True(File.Exists(Path.Combine(files, id.ToString()[..2], id.ToString(), "thumbnail.webp")));
        }

        string text = string.Join('\n', report);
        foreach (string expected in new[] { $"can't sign in: {dan}", $"{missing} on box {box} is missing", $"{broken} on box {box} can't be read",
            $"nothing uses: left out: {unused}", "1 images used in more than one place", "1 members who own the space" })
        {
            Assert.Contains(expected, text);
        }
        Assert.DoesNotContain("example.test", text);
    }

    [Fact]
    public async Task A_second_run_replaces_the_database_but_not_the_files()
    {
        await Import();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Import());

        await using var db = new NpgsqlConnection(target);
        await db.ExecuteAsync("insert into spaces (name, owner_id) values ('Only here', @anna)", new { anna });
        await using var supabase = new NpgsqlConnection(source);
        await supabase.ExecuteAsync("insert into boxes (name, space_id) values ('New', @space)", new { space });
        azure.Downloads.Clear();
        await Import(replace: true);

        Assert.Equal(["Garage"], await db.QueryAsync<string>("select name from spaces"));
        Assert.Equal(3, await db.QuerySingleAsync<int>("select count(*)::int from boxes"));
        // Only the one that could not be read is tried again
        Assert.Equal([broken.ToString()], azure.Downloads);
    }

    [Fact]
    public async Task Nothing_changes_and_no_key_is_shown_when_Azure_refuses()
    {
        await Import();
        azure.Refuses = true;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Import(replace: true));
        Assert.DoesNotContain("secret", error.ToString());
        await using var db = new NpgsqlConnection(target);
        Assert.Equal(1, await db.QuerySingleAsync<int>("select count(*)::int from spaces"));
    }

    /// <summary>Azure Blob Storage, with one image per page of the list.</summary>
    private sealed class Azure : HttpMessageHandler
    {
        private readonly List<(Guid Id, byte[] Photo)> images = [];
        public List<string> Downloads { get; } = [];
        public bool Refuses { get; set; }
        public void Add(Guid id, byte[] photo) => images.Add((id, photo));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            var uri = request.RequestUri!;
            if (Refuses || !uri.Query.EndsWith(Key, StringComparison.Ordinal)) return Answer(HttpStatusCode.Forbidden, new StringContent(""));
            if (uri.AbsolutePath == "/images")
            {
                string marker = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query)["marker"].ToString();
                int page = marker == "" ? 0 : int.Parse(marker, System.Globalization.CultureInfo.InvariantCulture);
                var id = images[page].Id;
                return Answer(HttpStatusCode.OK, new StringContent($"""
                    <?xml version="1.0" encoding="utf-8"?><EnumerationResults><Blobs>
                    <Blob><Name>{id}/{id}-original.webp</Name></Blob><Blob><Name>{id}/{id}-thumbnail.webp</Name></Blob>
                    </Blobs><NextMarker>{(page + 1 < images.Count ? page + 1 : "")}</NextMarker></EnumerationResults>
                    """));
            }
            string folder = uri.Segments[2].TrimEnd('/');
            Downloads.Add(folder);
            return Answer(HttpStatusCode.OK, new ByteArrayContent(images.Single(i => i.Id.ToString() == folder).Photo));
        }

        private static Task<HttpResponseMessage> Answer(HttpStatusCode status, HttpContent content) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = content });
    }
}
