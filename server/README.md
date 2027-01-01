# Home lab API

ASP.NET Core API that replaces Supabase and the Azure Functions in `api/` when Storage Manager
moves to the home lab. The live app does not use it yet. The plan is in the "Home lab" milestones.

## Run it locally

Needs the .NET 10 SDK and Docker, and a shell in `server/`.

```bash
docker compose up -d                          # Postgres 17 on port 5433
dotnet run --project src/StorageManager.Api   # http://localhost:5080
```

`appsettings.Local.json` in `src/StorageManager.Api/` is ignored by git. Put your own settings there.

## Tests

```bash
dotnet test
```

The tests use the Postgres from `compose.yaml` and create a database of their own, which they remove
afterwards. Set `TEST_DATABASE` to a connection string to use another server.

## Settings

| Environment variable | Purpose |
| --- | --- |
| `App__PublicUrl` | The address people open. Sign-in return addresses are built from it. |
| `App__KeysPath` | Folder for the keys that encrypt the session cookie. Must survive a deploy. |
| `App__ImagesPath` | Folder for images |
| `ConnectionStrings__App` | Database connection for the running API |

`/healthz` answers when the API runs, and `/readyz` when it also reaches the database.

## Security

- Every endpoint requires sign-in unless it opts out with `AllowAnonymous`.
- Changing requests from another origin are refused, also from other apps on the same domain.
