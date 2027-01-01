using System.Data;
using System.Security.Cryptography;
using Dapper;
using Npgsql;
using StorageManager.Api.Images;

namespace StorageManager.Api.Import;

/// <summary>
/// Copies everything from Supabase and Azure, with the same ids, since printed labels contain the
/// ids of spaces and boxes. Only reads from them. Everything is written in one transaction at the
/// end, so a run that fails leaves the database as it was. Images that were already copied are kept,
/// which makes a second run quick.
/// </summary>
public class Importer(string source, string target, BlobImages blobs, ImageStore store, Action<string> report)
{
    private sealed record User(Guid Id, string? Email, bool EmailVerified, string? FullName, string? AvatarUrl,
        DateTime CreatedAt, DateTime? LastSignInAt);
    private sealed record Identity(string Provider, string ProviderUserId, Guid UserId, DateTime CreatedAt, DateTime? LastSignInAt);
    // With properties, because Dapper can't give a list to a constructor
    private sealed record Space
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = "";
        public string? Location { get; init; }
        public Guid OwnerId { get; init; }
        public Guid? ImageId { get; init; }
        public Guid[]? ImageIds { get; init; }
        public DateTime CreatedAt { get; init; }
        public DateTime ModifiedAt { get; init; }
    }
    private sealed record Member(Guid Id, Guid SpaceId, Guid UserId, string? Role, DateTime CreatedAt, DateTime ModifiedAt);
    private sealed record Box
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = "";
        public Guid SpaceId { get; init; }
        public string? Location { get; init; }
        public string? Content { get; init; }
        public Guid? ImageId { get; init; }
        public Guid[]? ImageIds { get; init; }
        public DateTime CreatedAt { get; init; }
        public DateTime ModifiedAt { get; init; }
    }
    private sealed record Item(Guid Id, string Name, Guid BoxId, string? Description, int Quantity, DateTime CreatedAt, DateTime ModifiedAt);
    /// <summary>An image on a space or a box. CopyOf is the id it has in Azure.</summary>
    private sealed record Image(Guid Id, Guid CopyOf, Guid UploadedBy, Guid? SpaceId, Guid? BoxId, int Position, DateTime CreatedAt);

    private const string NoName = "(no name)";

    /// <param name="replace">Delete what is in the database first. Without it, only an empty one is filled.</param>
    public async Task Run(bool replace)
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        await using var db = new NpgsqlConnection(target);
        await db.OpenAsync();
        // Before anything slow
        if (!replace && await db.ExecuteScalarAsync<bool>("select exists (select 1 from users) or exists (select 1 from spaces)"))
        {
            throw new InvalidOperationException("The database is not empty. Run with --replace to delete everything in it first.");
        }

        List<User> users;
        List<Identity> identities;
        List<Space> spaces;
        List<Member> members;
        List<Box> boxes;
        List<Item> items;
        int otherIdentities;
        await using (var supabase = new NpgsqlConnection(source))
        {
            await supabase.OpenAsync();
            // Everything as it was at one moment, and no way to change anything
            await using var reading = await supabase.BeginTransactionAsync(IsolationLevel.RepeatableRead);
            await supabase.ExecuteAsync("set transaction read only");
            users = await Read<User>("""
                select id, nullif(email, '') as email,
                  exists (select 1 from auth.identities i where i.user_id = u.id and i.provider = 'google'
                    and i.identity_data->>'email_verified' = 'true'
                    and lower(i.identity_data->>'email') = lower(u.email)) as email_verified,
                  coalesce(raw_user_meta_data->>'full_name', raw_user_meta_data->>'name') as full_name,
                  coalesce(raw_user_meta_data->>'avatar_url', raw_user_meta_data->>'picture') as avatar_url,
                  coalesce(created_at, now()) as created_at, last_sign_in_at
                from auth.users u
                """);
            identities = await Read<Identity>("""
                select provider, identity_data->>'sub' as provider_user_id, user_id,
                  coalesce(created_at, now()) as created_at, last_sign_in_at
                from auth.identities
                where provider in ('google', 'facebook') and identity_data->>'sub' <> ''
                """);
            otherIdentities = await supabase.ExecuteScalarAsync<int>("select count(*)::int from auth.identities") - identities.Count;
            spaces = await Read<Space>($"select id, name, location, owner_id, image_id, image_ids, {Times} from public.spaces");
            members = await Read<Member>($"select id, space_id, user_id, role, {Times} from public.space_members");
            boxes = await Read<Box>($"select id, name, space_id, location, content, image_id, image_ids, {Times} from public.boxes");
            items = await Read<Item>($"select id, name, box_id, description, coalesce(quantity, 1) as quantity, {Times} from public.items");

            async Task<List<T>> Read<T>(string sql) => (await supabase.QueryAsync<T>(sql)).AsList();
        }

        var notes = new List<string>();
        void Note(int count, string text) { if (count > 0) notes.Add($"{count} {text}"); }

        Note(otherIdentities, "sign-ins with something else than Google or Facebook: left out");
        var withSignIn = identities.Select(i => i.UserId).ToHashSet();
        string[] stranded = [.. users.Where(u => !withSignIn.Contains(u.Id)).Select(u => u.Id.ToString())];
        Note(stranded.Length, $"users without a Google or Facebook ID, who can't sign in: {string.Join(", ", stranded)}");

        // In the new database the owner of a space is not also a member of it
        var owners = spaces.ToDictionary(s => s.Id, s => s.OwnerId);
        var newMembers = members.Where(m => owners[m.SpaceId] != m.UserId).Select(m => m with { Role = Role(m.Role) }).ToList();
        int ownerRows = members.Count - newMembers.Count;
        Note(ownerRows, "members who own the space: left out, they stay owners");
        Note(newMembers.Count(m => !members.Exists(old => old.Id == m.Id && old.Role == m.Role)),
            "members with a role that the new app doesn't have: owner became admin, others viewer");
        Note(spaces.Count(s => s.Name == "") + boxes.Count(b => b.Name == "") + items.Count(i => i.Name == ""),
            $"spaces, boxes or items without a name: named {NoName}");

        // Same order as in the app: the single image first, then the list
        var used = new HashSet<Guid>();
        var images = new List<Image>();
        foreach (var s in spaces) AddImages(s.ImageId, s.ImageIds, s.Id, s.OwnerId, s.Id, null, s.CreatedAt);
        foreach (var b in boxes) AddImages(b.ImageId, b.ImageIds, b.Id, owners[b.SpaceId], null, b.Id, b.CreatedAt);
        int wanted = images.Count;
        Note(images.Count(i => i.Id != i.CopyOf), "images used in more than one place: copied, so that each place has its own");

        void AddImages(Guid? single, Guid[]? list, Guid on, Guid owner, Guid? space, Guid? box, DateTime created)
        {
            IEnumerable<Guid> ids = single is { } first && list?.Contains(first) != true ? [first, .. list ?? []] : list ?? [];
            int position = 0;
            foreach (var id in ids.Distinct())
            {
                images.Add(new Image(used.Add(id) ? id : IdOfCopy(id, on), id, owner, space, box, position++, created));
            }
        }

        var files = await blobs.List();
        int done = 0;
        foreach (var image in images.ToArray())
        {
            if (!await CopyFile(image)) images.Remove(image);
            if (++done % 25 == 0) report($"{done} of {wanted} images");
        }
        var unused = files.Keys.Except(used).ToArray();
        Note(unused.Length, $"images in Azure that nothing uses: left out: {string.Join(", ", unused)}");

        async Task<bool> CopyFile(Image image)
        {
            if (File.Exists(store.PathTo(image.Id, ImageStore.Original))) return true;
            string where = image.SpaceId is { } space ? $"space {space}" : $"box {image.BoxId}";
            if (!files.TryGetValue(image.CopyOf, out string? name))
            {
                notes.Add($"Image {image.CopyOf} on {where} is missing in Azure: left out");
                return false;
            }
            try
            {
                await store.Save(image.Id, await blobs.Read(name), CancellationToken.None);
                return true;
            }
            catch (Refusal)
            {
                notes.Add($"Image {image.CopyOf} on {where} can't be read as a photo: left out");
                return false;
            }
        }

        await using var writing = await db.BeginTransactionAsync();
        await db.ExecuteAsync("truncate users, identities, spaces, space_members, boxes, items, images");
        await db.ExecuteAsync("""
            insert into users (id, email, email_verified, full_name, avatar_url, created_at, last_sign_in_at)
            values (@Id, @Email, @EmailVerified, @FullName, @AvatarUrl, @CreatedAt, @LastSignInAt)
            """, users);
        await db.ExecuteAsync("""
            insert into identities (provider, provider_user_id, user_id, created_at, last_sign_in_at)
            values (@Provider, @ProviderUserId, @UserId, @CreatedAt, @LastSignInAt)
            """, identities);
        await db.ExecuteAsync($"""
            insert into spaces (id, name, location, owner_id, created_at, modified_at)
            values (@Id, coalesce(nullif(@Name, ''), '{NoName}'), @Location, @OwnerId, @CreatedAt, @ModifiedAt)
            """, spaces.Select(s => new { s.Id, s.Name, s.Location, s.OwnerId, s.CreatedAt, s.ModifiedAt }));
        await db.ExecuteAsync("""
            insert into space_members (id, space_id, user_id, role, created_at, modified_at)
            values (@Id, @SpaceId, @UserId, @Role, @CreatedAt, @ModifiedAt)
            """, newMembers);
        await db.ExecuteAsync($"""
            insert into boxes (id, name, space_id, location, content, created_at, modified_at)
            values (@Id, coalesce(nullif(@Name, ''), '{NoName}'), @SpaceId, @Location, @Content, @CreatedAt, @ModifiedAt)
            """, boxes.Select(b => new { b.Id, b.Name, b.SpaceId, b.Location, b.Content, b.CreatedAt, b.ModifiedAt }));
        await db.ExecuteAsync($"""
            insert into items (id, name, box_id, description, quantity, created_at, modified_at)
            values (@Id, coalesce(nullif(@Name, ''), '{NoName}'), @BoxId, @Description, @Quantity, @CreatedAt, @ModifiedAt)
            """, items);
        await db.ExecuteAsync("""
            insert into images (id, uploaded_by, space_id, box_id, position, created_at)
            values (@Id, @UploadedBy, @SpaceId, @BoxId, @Position, @CreatedAt)
            """, images);

        report($"{"",-15}{"Before",8}{"Here",8}");
        bool equal = true;
        foreach (var (table, before, left) in new[]
        {
            ("users", users.Count, 0),
            ("identities", identities.Count + otherIdentities, otherIdentities),
            ("spaces", spaces.Count, 0),
            ("space_members", members.Count, ownerRows),
            ("boxes", boxes.Count, 0),
            ("items", items.Count, 0),
            ("images", wanted, wanted - images.Count)
        })
        {
            int here = await db.ExecuteScalarAsync<int>($"select count(*)::int from {table}");
            report($"{table,-15}{before,8}{here,8}");
            equal &= before - left == here;
        }
        if (!equal) throw new InvalidOperationException("The numbers don't add up. Nothing was saved.");
        await writing.CommitAsync();

        report(notes.Count == 0 ? "Everything was copied." : "Everything was copied, except for this:");
        foreach (string note in notes) report($"- {note}");
    }

    private const string Times =
        "coalesce(created_at, now()) as created_at, coalesce(modified_at, created_at, now()) as modified_at";

    // Anyone with a member row can see the space in the old app, and unknown roles can do no more
    private static string Role(string? old) => old switch
    {
        "admin" or "editor" or "viewer" => old,
        "owner" => "admin",
        _ => "viewer"
    };

    /// <summary>The same id in every run, so that a copy is not made again.</summary>
    private static Guid IdOfCopy(Guid image, Guid on) =>
        new(SHA256.HashData([.. image.ToByteArray(), .. on.ToByteArray()]).AsSpan(0, 16));
}
