using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using StorageManager.Api.Data;

namespace StorageManager.Api.Tests;

/// <summary>The access rules in the database on their own, without the API's checks in front.</summary>
public class DatabaseTests(ApiFixture api) : IAsyncLifetime
{
    private Guid owner, admin, editor, viewer, outsider, space, box;

    private Database Db => api.Services.GetRequiredService<Database>();

    public async ValueTask InitializeAsync()
    {
        await using var db = new NpgsqlConnection(api.OwnerConnection);
        owner = await User("owner");
        admin = await User("admin");
        editor = await User("editor");
        viewer = await User("viewer");
        outsider = await User("outsider");
        space = await db.QuerySingleAsync<Guid>(
            "insert into spaces (name, owner_id) values ('Garage', @owner) returning id", new { owner });
        box = await db.QuerySingleAsync<Guid>(
            "insert into boxes (name, space_id) values ('Tools', @space) returning id", new { space });
        await db.ExecuteAsync("insert into items (name, box_id) values ('Hammer', @box)", new { box });
        foreach (var (user, role) in new[] { (admin, "admin"), (editor, "editor"), (viewer, "viewer") })
        {
            await db.ExecuteAsync("insert into space_members (space_id, user_id, role) values (@space, @user, @role)",
                new { space, user, role });
        }

        async Task<Guid> User(string name) => await db.QuerySingleAsync<Guid>(
            "insert into users (email, email_verified, full_name) values (@email, true, @name) returning id",
            new { email = $"{name}-{Guid.NewGuid():N}@example.test", name });
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Task<int> Run(Guid user, string sql) =>
        Db.AsUser(user, db => db.ExecuteAsync(sql, new { space, box, user, owner, admin, editor, viewer, outsider }));

    private async Task Refused(Guid user, string sql)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() => Run(user, sql));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task Without_a_user_no_rows_are_visible()
    {
        foreach (string table in new[] { "users", "identities", "spaces", "space_members", "boxes", "items", "images" })
        {
            Assert.Equal(0, await Db.AsSystem(db => db.QuerySingleAsync<int>($"select count(*)::int from {table}")));
        }
    }

    [Fact]
    public async Task The_user_does_not_follow_a_pooled_connection()
    {
        await Db.AsUser(owner, db => db.QueryAsync("select 1"));
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(0, await Db.AsSystem(db => db.QuerySingleAsync<int>("select count(*)::int from spaces")));
        }
    }

    [Fact]
    public async Task Members_see_the_space_and_others_do_not()
    {
        foreach (var user in new[] { owner, admin, editor, viewer })
        {
            Assert.Equal(1, await Count(user, "spaces where id = @space"));
            Assert.Equal(1, await Count(user, "boxes where space_id = @space"));
            Assert.Equal(1, await Count(user, "items where box_id = @box"));
            Assert.Equal(3, await Count(user, "space_members where space_id = @space"));
            Assert.Equal(4, await Count(user, "app.space_people(@space)"));
        }
        foreach (string from in new[] { "spaces", "boxes", "items", "space_members", "app.space_people(@space)" })
        {
            Assert.Equal(0, await Count(outsider, from));
        }

        Task<int> Count(Guid user, string from) => Db.AsUser(user, db =>
            db.QuerySingleAsync<int>($"select count(*)::int from {from}", new { space, box }));
    }

    [Fact]
    public async Task Viewers_can_not_change_anything()
    {
        foreach (var user in new[] { viewer, outsider })
        {
            Assert.Equal(0, await Run(user, "update spaces set name = 'x' where id = @space"));
            Assert.Equal(0, await Run(user, "delete from spaces where id = @space"));
            Assert.Equal(0, await Run(user, "update boxes set name = 'x' where id = @box"));
            Assert.Equal(0, await Run(user, "delete from boxes where id = @box"));
            Assert.Equal(0, await Run(user, "update items set name = 'x' where box_id = @box"));
            Assert.Equal(0, await Run(user, "delete from space_members where space_id = @space"));
            await Refused(user, "insert into boxes (name, space_id) values ('x', @space)");
            await Refused(user, "insert into items (name, box_id) values ('x', @box)");
        }
    }

    [Fact]
    public async Task Nobody_can_raise_their_own_role()
    {
        foreach (var user in new[] { viewer, editor, admin })
        {
            Assert.Equal(0, await Run(user, "update space_members set role = 'admin' where user_id = @user"));
            await Refused(user, "insert into space_members (space_id, user_id, role) values (@space, @user, 'admin')");
        }
        Assert.Equal(0, await Run(editor, "update space_members set role = 'viewer' where space_id = @space"));
        Assert.Equal(1, await Run(admin, "update space_members set role = 'viewer' where user_id = @editor"));
    }

    [Fact]
    public async Task Ownership_can_not_be_taken_with_an_update()
    {
        foreach (var user in new[] { owner, admin, editor })
        {
            await Refused(user, "update spaces set owner_id = @user where id = @space");
        }
        await Assert.ThrowsAsync<PostgresException>(() => Db.AsSystem(db =>
            db.ExecuteAsync("update spaces set owner_id = @outsider", new { outsider })));
        foreach (var user in new[] { admin, editor, viewer, outsider })
        {
            await Refused(user, "select app.transfer_space(@space, @user)");
            await Refused(user, "select app.share_space(@space, 'a@example.test', 'admin')");
        }
        await Refused(admin, "insert into spaces (name, owner_id) values ('x', @owner)");
    }

    [Fact]
    public async Task A_box_can_not_be_moved_to_another_space() =>
        await Refused(owner, "update boxes set space_id = gen_random_uuid() where id = @box");

    [Fact]
    public async Task Migrations_can_run_again_and_the_api_is_not_the_owner()
    {
        await Migrator.RunAsync(api.OwnerConnection, api.AppConnection, NullLogger.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Migrator.RunAsync(api.OwnerConnection, api.OwnerConnection, NullLogger.Instance));
    }
}
